using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyDayCoordinatorTests
{
    [TestMethod]
    public async Task AShortenedRoundUsesTheMinutesLeftAtClickTimeAndKeepsTheOriginalPlan()
    {
        var clock = new ManualFocusTimeProvider();
        var records = new MemoryFocusWorkspaceStore();
        var focus = await OpenFocus(records, clock);
        await focus.AddTaskAsync("听力");
        var task = focus.State.Tasks.Single();
        await focus.UpdateTaskPlanningAsync(task.Id, 1, null, 25);
        var study = Day(focus, new DailyStudyPlanStore(null), clock);
        var current = new StudyBlock("listen", "听写", 480, 25, TaskId: task.Id);
        study.ReplaceDraft(study.Current with { Windows = [new(480, 505)], Blocks = [current] });
        study.Adopt();
        clock.Advance(TimeSpan.FromMinutes(5));
        var shown = study.Recommendation;
        Assert.AreEqual(20, shown.Minutes);
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.IsTrue(study.StartRecommended(shown));
        Assert.IsFalse(study.StartRecommended(shown));
        Assert.AreEqual(TimeSpan.FromMinutes(18), focus.Countdown.Duration);
        Assert.AreEqual(18, focus.Active?.PlannedMinutes);
        Assert.AreEqual(current.Minutes, study.Current.Blocks.Single().Minutes);
        await study.RecoverPendingStartsAsync();
        await study.BuildOfflineAsync([new(600, 630)]);
        Assert.AreEqual(7, study.Draft!.Blocks.Single(b => !b.HasStarted).Minutes);
        study.Discard();
        clock.Advance(TimeSpan.FromMinutes(18));
        focus.Refresh();
        await focus.FlushAsync();
        var row = records.ReadHistory().Rows.Single();
        Assert.AreEqual(current.Id, row.PlanBlockId);
        Assert.AreEqual(18, row.PlannedMinutes);
        Assert.AreEqual(TimeSpan.FromMinutes(18).Ticks, row.FocusedTicks);
    }

    [TestMethod]
    public async Task EarlyStartRequiresAnExplicitChoiceAndAStillUpcomingRecommendation()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        var study = Day(focus, new DailyStudyPlanStore(null), clock);
        var first = new StudyBlock("reading", "阅读", 485, 5);
        var second = new StudyBlock("review", "复习", 495, 15);
        study.ReplaceDraft(study.Current with { Windows = [new(485, 510)], Blocks = [first, second] });
        study.Adopt();
        var shown = study.Recommendation;
        Assert.IsFalse(shown.IsCurrent);
        Assert.IsFalse(study.StartRecommended(shown));
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.IsTrue(study.Recommendation.IsCurrent);
        Assert.IsFalse(study.StartRecommended(shown, allowEarlyStart: true));
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.IsFalse(study.StartRecommended(shown, allowEarlyStart: true));
        Assert.IsNull(focus.Active);
        Assert.IsTrue(study.StartRecommended(study.Recommendation, allowEarlyStart: true));
        Assert.AreEqual(second.Id, focus.Active?.PlanBlockId);
        Assert.AreEqual(TimeSpan.FromMinutes(second.Minutes), focus.Countdown.Duration);
        await study.RecoverPendingStartsAsync();
    }

    [TestMethod]
    public async Task RecommendationsExcludeIneligibleWorkAndStaleStartsCannotLaunchAnotherSlot()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        await focus.AddTaskAsync("已完成待办");
        var completedTask = focus.State.Tasks.Single();
        await focus.SetTaskCompletedAsync(completedTask.Id, true);
        var plans = new DailyStudyPlanStore(null);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var missed = new StudyBlock("read", "阅读", 450, 10);
        var current = new StudyBlock("current", "听力", 480, 10);
        var next = new StudyBlock("future", "休息", 495, 5, IsBreak: true);
        plans.Save(new(today, 0, [new(400, 510)], [
            next, current, missed, new("deleted", "已删除待办", 430, 5, TaskId: "deleted"),
            new("done", completedTask.Title, 435, 5, TaskId: completedTask.Id),
            new("short-rest", "旧休息", 440, 5, IsBreak: true),
            new StudyBlock("started", "已开始过", 465, 5) { HasStarted = true }
        ], []), 0);
        var study = Day(focus, plans, clock);
        var shown = study.Recommendation;
        Assert.AreEqual(current, shown.Block);
        Assert.AreEqual(1, shown.MissedStudyCount);
        var changed = current with { Title = "新内容" };
        study.ReplaceDraft(study.Current with { Blocks = [changed, next, missed, study.Current.Blocks.Single(b => b.HasStarted)] });
        Assert.IsFalse(study.StartRecommended(shown));
        study.Adopt();
        Assert.IsFalse(study.StartRecommended(shown));
        shown = study.Recommendation;
        clock.Advance(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(1));
        Assert.AreEqual(0, study.Recommendation.Minutes);
        Assert.IsFalse(study.StartRecommended(shown));
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.AreEqual(next, study.Next);
        Assert.IsFalse(study.Recommendation.IsCurrent);
        Assert.AreEqual(2, study.Recommendation.MissedStudyCount);
        Assert.IsFalse(study.StartRecommended(shown));
        Assert.IsTrue(study.StartBlock(missed.Id), "仍可在时间轴手动选择过去的项目补学。");
        Assert.AreEqual(TimeSpan.FromMinutes(missed.Minutes), focus.Countdown.Duration);
        await study.RecoverPendingStartsAsync();
        focus.Reset();
        clock.Advance(TimeSpan.FromDays(1));
        Assert.IsFalse(study.StartRecommended(shown));
        Assert.IsNull(study.Next);
    }

    [TestMethod]
    public async Task StartingPlanBindsTheExplicitTaskOnceAndOnlyBooksActualFocusedTime()
    {
        var clock = new ManualFocusTimeProvider();
        var records = new MemoryFocusWorkspaceStore();
        var focus = await OpenFocus(records, clock);
        await focus.AddTaskAsync("当前默认任务");
        await focus.AddTaskAsync("计算物理");
        var selected = focus.State.Tasks.First();
        var planned = focus.State.Tasks.Last();
        await focus.SelectTaskAsync(selected.Id);
        var study = Day(focus, new DailyStudyPlanStore(null), clock);
        study.ReplaceDraft(study.Current with
        {
            Windows = [new(480, 540)],
            Blocks = [new("solve", "完成第二题", 480, 25, TaskId: planned.Id), new("rest", "休息", 505, 5, true)]
        });
        study.Adopt();
        Assert.AreEqual(0, records.ReadHistory().Total);
        Assert.IsTrue(study.StartBlock("solve"));
        Assert.IsFalse(study.StartBlock("solve"));
        Assert.AreEqual(planned.Id, focus.Active?.TaskId);
        Assert.AreEqual(selected.Id, focus.State.SelectedTaskId);
        clock.Advance(TimeSpan.FromSeconds(20));
        focus.PauseOrResume();
        clock.Advance(TimeSpan.FromMinutes(3));
        focus.PauseOrResume();
        clock.Advance(TimeSpan.FromSeconds(15));
        focus.Reset();
        Assert.IsTrue(study.StartBlock("rest"));
        clock.Advance(TimeSpan.FromMinutes(5));
        focus.Refresh();
        await focus.FlushAsync();
        var record = records.ReadHistory().Rows.Single();
        Assert.AreEqual("solve", record.PlanBlockId);
        Assert.AreEqual("完成第二题", record.PlanBlockTitle);
        Assert.AreEqual(planned.Title, record.TaskTitle);
        Assert.AreEqual(25, record.PlannedMinutes);
        Assert.AreEqual(TimeSpan.FromSeconds(35).Ticks, record.FocusedTicks);
        Assert.AreEqual(FocusSessionOutcome.EarlyEnded, record.Outcome);
        Assert.IsFalse(focus.State.Tasks.Single(task => task.Id == planned.Id).IsCompleted);
        Assert.IsNull(study.Next);
    }

    [TestMethod]
    public async Task RestartRestoresTheInterruptedRoundAndLocksItsOriginalPlanSegment()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("DesktopOrganizer-PlanRestart-");
        try
        {
            var clock = new ManualFocusTimeProvider();
            var records = new MemoryFocusWorkspaceStore();
            var focus = await OpenFocus(records, clock);
            var study = Day(focus, new DailyStudyPlanStore(root.FullName), clock);
            study.ReplaceDraft(study.Current with
            {
                Windows = [new(480, 540)], Blocks = [new("first", "物理", 480, 45)]
            });
            study.Adopt();
            Assert.IsTrue(study.StartBlock("first"));
            clock.Advance(TimeSpan.FromSeconds(35));
            focus.Refresh();
            await focus.FlushAsync();
            Assert.AreEqual("first", records.Load().Checkpoint.Active?.PlanBlockId);

            // Only the persisted checkpoint and plan are available to the replacement process.
            var recoveredFocus = await OpenFocus(records, clock);
            await recoveredFocus.FlushAsync();
            var reopened = Day(recoveredFocus, new DailyStudyPlanStore(root.FullName), clock);
            var recordedBlock = reopened.Current.Blocks.Single();
            Assert.IsTrue(recordedBlock.HasStarted);
            Assert.IsFalse(reopened.StartBlock("first"));
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                reopened.ReplaceDraft(reopened.Current with { Blocks = [recordedBlock with { Minutes = 30 }] }));
            await reopened.BuildOfflineAsync([new(1200, 1230)]);
            reopened.Adopt();
            Assert.AreEqual(recordedBlock, reopened.Current.Blocks.Single());
            var history = records.ReadHistory().Rows.Single();
            Assert.AreEqual("first", history.PlanBlockId);
            Assert.AreEqual("物理", history.PlanBlockTitle);
            Assert.AreEqual(TimeSpan.FromSeconds(35).Ticks, history.FocusedTicks);
            Assert.AreEqual(FocusSessionOutcome.Interrupted, history.Outcome);
        }
        finally { root.Delete(recursive: true); }
    }

    [TestMethod]
    public async Task AdoptedPlanRetainsItsDraftAndOfflineReplanningUsesActualStudyTime()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        await focus.AddTaskAsync("数学");
        await focus.AddTaskAsync("英语");
        var math = focus.State.Tasks[0];
        var english = focus.State.Tasks[1];
        await focus.UpdateTaskPlanningAsync(math.Id, 2, null, 40);
        await focus.UpdateTaskPlanningAsync(english.Id, 0, null, 25);
        var study = Day(focus, new DailyStudyPlanStore(null), clock);
        await study.GenerateAsync("08:00–09:00，先做英语", CancellationToken.None);
        Assert.AreEqual(english.Id, study.Draft!.Blocks[0].TaskId);
        study.Adopt();
        var first = study.Current.Blocks[0];
        var manual = study.Current with { Unscheduled = ["晚些做数学"] };
        study.ReplaceDraft(manual);
        Assert.IsFalse(study.StartBlock(first.Id));
        Assert.AreSame(manual, study.Draft);
        Assert.IsNull(focus.Active);
        study.Discard();
        Assert.IsTrue(study.StartBlock(first.Id));
        clock.Advance(TimeSpan.FromMinutes(5));
        focus.Reset();
        await focus.FlushAsync();
        await study.RecoverPendingStartsAsync();
        await study.GenerateAsync("07:00–07:30，09:00–09:25，先做英语", CancellationToken.None);
        var newWork = study.Draft!.Blocks.Where(b => !b.HasStarted && !b.IsBreak).ToArray();
        Assert.AreEqual(english.Id, newWork[0].TaskId);
        Assert.AreEqual(20, newWork[0].Minutes);
        Assert.IsTrue(newWork.All(b => b.StartMinute >= 540));
    }

    [TestMethod]
    public async Task CorruptDayRemainsUntouchedAndFreeFocusStillCounts()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("DesktopOrganizer-PlanCorrupt-");
        try
        {
            var clock = new ManualFocusTimeProvider();
            var records = new MemoryFocusWorkspaceStore();
            var focus = await OpenFocus(records, clock);
            string path = Path.Combine(root.FullName, "2026-10-20.json");
            File.WriteAllText(path, "[invalid]");
            var study = Day(focus, new DailyStudyPlanStore(root.FullName), clock);
            Assert.IsNotNull(study.Error);
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => study.BuildOfflineAsync([new(600, 620)]));
            Assert.IsTrue(focus.Start(25, false));
            clock.Advance(TimeSpan.FromMinutes(1));
            focus.Reset();
            await focus.FlushAsync();
            var free = records.ReadHistory().Rows.Single();
            Assert.IsNull(free.PlanBlockId);
            Assert.AreEqual(TimeSpan.FromMinutes(1).Ticks, free.FocusedTicks);
            Assert.AreEqual("[invalid]", File.ReadAllText(path));
            clock.Advance(TimeSpan.FromDays(1));
            study.RefreshDay();
            Assert.IsNull(study.Error);
            Assert.AreEqual(new DateOnly(2026, 10, 21), study.Current.Date);
        }
        finally { root.Delete(recursive: true); }
    }

    [TestMethod]
    public async Task LateModelResponseCannotReplaceAManualDraftOrAPlanThatWasAlreadyAdopted()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        await focus.AddTaskAsync("英语");
        string taskId = focus.State.Tasks.Single().Id;
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "isolated-fake-key");
        var handler = new DelayedReply();
        using var http = new HttpClient(handler);
        var study = new StudyDayCoordinator(focus, new DailyStudyPlanStore(null),
            new StudyAssistantClient(settings, http, clock), settings, clock);
        var request = study.GenerateAsync("19:00-20:00 安排英语", CancellationToken.None);
        await handler.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var manual = study.Current with
        {
            Windows = [new(1140, 1200)], Blocks = [new("manual", "手动改的题目", 1140, 15, TaskId: taskId)]
        };
        study.ReplaceDraft(manual);
        var raw = JsonSerializer.Serialize(new
        {
            windows = new[] { new { startMinute = 1140, endMinute = 1200 } },
            blocks = new[] { new { title = "英语", startMinute = 1140, minutes = 25, isBreak = false, taskId } },
            unscheduled = Array.Empty<string>()
        });
        handler.Result.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(new
            {
                choices = new[] { new { message = new { content = raw }, finish_reason = "stop" } }
            }), Encoding.UTF8, "application/json")
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => request);
        Assert.AreEqual("manual", study.Draft!.Blocks.Single().Id);
        study.Adopt();
        Assert.ThrowsExactly<InvalidOperationException>(() => study.ReplaceDraft(manual));
        Assert.AreEqual("手动改的题目", study.Current.Blocks.Single().Title);
    }

    [TestMethod]
    public async Task ShortReplyContinuesOnlyTheCurrentPlanningQuestionAndShowsTheSuggestedTimeBeforeAdoption()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-key");
        const string goal = "吃完晚饭想练英语听力";
        const string question = "你大概几点吃完晚饭？";
        const string assumption = "先留半小时练听力，结束时间可调整。";
        using var replies = new PlanningReplies(
            JsonSerializer.Serialize(new { question }),
            JsonSerializer.Serialize(new { windows = new[] { new { startMinute = 1260, endMinute = 1290 } },
                blocks = new[] { new { title = "精听并复述一段英语", startMinute = 1260, minutes = 25, isBreak = false } },
                unscheduled = Array.Empty<string>(), assumption }),
            JsonSerializer.Serialize(new { question }));
        using var http = new HttpClient(replies);
        var study = new StudyDayCoordinator(focus, new DailyStudyPlanStore(null),
            new StudyAssistantClient(settings, http, clock), settings, clock);
        var asked = await Assert.ThrowsAsync<InvalidOperationException>(() => study.GenerateAsync(goal, default));
        Assert.AreEqual(question, asked.Message);
        Assert.IsNull(study.Draft);
        await study.GenerateAsync("九点", default);
        var prior = replies.Contexts[1].GetProperty("clarification");
        Assert.AreEqual(goal, prior.GetProperty("request").GetString());
        Assert.AreEqual(question, prior.GetProperty("question").GetString());
        Assert.AreEqual("九点", replies.Contexts[1].GetProperty("request").GetString());
        Assert.IsTrue(study.DescribeChanges().Any(line => line.Contains(assumption)));
        Assert.IsEmpty(study.Current.Blocks);
        study.Adopt();
        Assert.AreEqual("精听并复述一段英语", study.Current.Blocks.Single().Title);
        Assert.IsNull(focus.Active);
        await Assert.ThrowsAsync<InvalidOperationException>(() => study.GenerateAsync("我还有个新的学习目标", default));
        Assert.IsTrue(!replies.Contexts[2].TryGetProperty("clarification", out var memo) || memo.ValueKind == JsonValueKind.Null);
    }

    [TestMethod]
    public async Task AnImplicitScheduleQuestionUsesRealContextWithoutCreatingADraft()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = await OpenFocus(new MemoryFocusWorkspaceStore(), clock);
        var plans = new DailyStudyPlanStore(null);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        const string blockId = "private-evening-listening-id";
        var saved = plans.Save(new(today, 0, [new(1140, 1260)], [new(blockId, "听力练习", 1140, 25)], []), 0);
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-key");
        using var replies = new ContextReplies();
        using var http = new HttpClient(replies);
        var study = new StudyDayCoordinator(focus, plans, new StudyAssistantClient(settings, http, clock), settings, clock);
        var answer = await study.ConverseAsync([("user", "吃完饭之后有什么来着？")], false, _ => { }, default, PetPersonality.Default);
        Assert.AreEqual("19:00 练习听力。", answer.Text);
        Assert.AreEqual(2, replies.Inputs.Count);
        Assert.IsFalse(replies.Inputs[0].Contains(blockId, StringComparison.Ordinal));
        StringAssert.Contains(replies.Inputs[1], blockId);
        Assert.IsNull(study.Draft);
        Assert.AreEqual(saved.Revision, plans.Load(today).Revision);
    }

    [TestMethod]
    public async Task ReplacingAnUnsavedDraftReportsAnOmittedSessionAndIgnoresMovedOnes()
    {
        var clock = new ManualFocusTimeProvider();
        var study = Day(await OpenFocus(new MemoryFocusWorkspaceStore(), clock), new DailyStudyPlanStore(null), clock);
        var listen = new StudyBlock("listen", "听力", 1140, 20);
        var read = new StudyBlock("read", "阅读", 1180, 20);
        var initial = study.Current with { Windows = [new(1140, 1260)], Blocks = [listen, read] };
        study.ReplaceDraft(initial);
        study.ReplaceDraft(initial with { Blocks = [read with { StartMinute = 1140 }] });
        CollectionAssert.AreEqual(new[] { "19:00 听力" }, study.LastDraftOmissions.ToArray());
        study.Adopt();
        Assert.IsEmpty(study.LastDraftOmissions);
    }

    private sealed class ContextReplies : HttpMessageHandler
    {
        public List<string> Inputs { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Inputs.Add(await request.Content!.ReadAsStringAsync(ct));
            string choice = Inputs.Count == 1
                ? """{"delta":{"tool_calls":[{"index":0,"type":"function","function":{"name":"request_study_context","arguments":"{}"}}]},"finish_reason":"tool_calls"}"""
                : """{"delta":{"content":"19:00 练习听力。"},"finish_reason":"stop"}""";
            return new(HttpStatusCode.OK) { Content = new StringContent(
                $"data: {{\"choices\":[{choice}]}}\n\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream") };
        }
    }

    private sealed class PlanningReplies(params string[] responses) : HttpMessageHandler
    {
        public List<JsonElement> Contexts { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            using var envelope = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(token));
            using var context = JsonDocument.Parse(envelope.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            string response = responses[Contexts.Count];
            Contexts.Add(context.RootElement.Clone());
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new
            { choices = new[] { new { message = new { content = response }, finish_reason = "stop" } } }), Encoding.UTF8, "application/json") };
        }
    }

    private sealed class DelayedReply : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<HttpResponseMessage> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Entered.TrySetResult();
            return Result.Task.WaitAsync(ct);
        }
    }

    private static async Task<FocusWorkspaceController> OpenFocus(MemoryFocusWorkspaceStore store, ManualFocusTimeProvider clock)
    {
        var controller = new FocusWorkspaceController(new FocusCountdown(clock), store, clock);
        await controller.InitializeAsync();
        return controller;
    }

    private static StudyDayCoordinator Day(FocusWorkspaceController focus, DailyStudyPlanStore plans, ManualFocusTimeProvider clock)
    {
        var settings = new StudyAssistantSettings(null);
        return new StudyDayCoordinator(focus, plans, new StudyAssistantClient(settings, clock: clock), settings, clock);
    }
}
