using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DailyStudyPlanTests
{
    private static readonly DateOnly Today = new(2026, 11, 24);
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 14, 5, 0, TimeSpan.FromHours(8));

    [TestMethod]
    public void Draft_OrdersByPriorityThenDeadline_SplitsAcrossWindows_AndListsRemainingWork()
    {
        var normal = TaskItem("英语", 20);
        var later = TaskItem("作业", 30, 2, Today.AddDays(1));
        var urgent = TaskItem("物理", 40, 2, Today);
        var done = TaskItem("已完成", 5, 2, Today) with { IsCompleted = true };
        var plan = DailyStudyPlanner.Build(Today, 4, [new(600, 635), new(900, 925)],
            [normal, later, urgent, done], 25, 5, []);

        CollectionAssert.AreEqual(new[] { "物理", "休息", "物理", "物理", "休息", "作业" },
            plan.Blocks.Select(block => block.Title).ToArray());
        CollectionAssert.AreEqual(new[] { 25, 5, 5, 10, 5, 10 },
            plan.Blocks.Select(block => block.Minutes).ToArray());
        CollectionAssert.AreEqual(new[] { "作业（剩余 20 分钟）", "英语" }, plan.Unscheduled);
        Assert.AreEqual(4L, plan.Revision);
        Assert.IsTrue(plan.Blocks.Where(block => !block.IsBreak).All(block => block.TaskId == block.Title));
    }

    [TestMethod]
    public void Draft_ExplicitTaskWinsWithoutEditingSavedPriority()
    {
        var urgent = TaskItem("作业", 30, 2, Today);
        var selected = TaskItem("英语", 30);
        var plan = DailyStudyPlanner.Build(Today, 0, [new(600, 630)], [urgent, selected], 45, 5, [],
            prioritizedTaskIds: new HashSet<string> { selected.Id });
        Assert.AreEqual(selected.Id, plan.Blocks.Single().TaskId);
        CollectionAssert.AreEqual(new[] { urgent.Title }, plan.Unscheduled);
        Assert.AreEqual(0, selected.Priority);
    }

    [TestMethod]
    public void Replan_PreservesRecordedBlockExactlyWithoutAllocatingItsTimeAgain()
    {
        var locked = new StudyBlock("first", "物理", 600, 25, TaskId: "物理") { HasStarted = true };
        var draft = DailyStudyPlanner.Build(Today, 1, [new(1140, 1170)],
            [TaskItem("物理", 40), TaskItem("英语", 10)], 25, 5, [locked],
            history: [Record("round", locked.Id, 25 * 60)]);
        Assert.AreEqual(locked, draft.Blocks[0]);
        CollectionAssert.AreEqual(new[] { new StudyWindow(600, 625), new StudyWindow(1140, 1170) }, draft.Windows);
        CollectionAssert.AreEqual(new[] { 25, 15, 5, 10 }, draft.Blocks.Select(block => block.Minutes).ToArray());
        Assert.AreEqual(0, draft.Unscheduled.Length);
    }

    [TestMethod]
    public void Replan_ClipsOnlyNewBlocksToNow_AndLeavesPastLockedBlocksUnchanged()
    {
        var done = new StudyBlock("done", "旧任务", 500, 25) { HasStarted = true };
        var windows = new StudyWindow[] { new(490, 550), new(600, 660) };
        var tasks = new[] { TaskItem("英语", 120) };
        var plan = DailyStudyPlanner.Build(Today, 2, windows, tasks, 25, 5, [done], earliestMinute: 645);
        Assert.AreEqual(done, plan.Blocks[0]);
        var next = plan.Blocks[1];
        Assert.AreEqual(645, next.StartMinute);
        Assert.AreEqual(15, next.Minutes);
        Assert.HasCount(2, plan.Blocks);
        CollectionAssert.AreEqual(new[] { "英语（剩余 105 分钟）" }, plan.Unscheduled);

        var noTime = DailyStudyPlanner.Build(Today, 2, windows, tasks, 25, 5, [done], earliestMinute: 1440);
        CollectionAssert.AreEqual(new[] { done }, noTime.Blocks);
        CollectionAssert.AreEqual(new[] { "英语" }, noTime.Unscheduled);
    }

    [TestMethod]
    public void Replan_UsesActualSecondsAcrossSettledBlocksAndOnlyReservesAnActiveBlocksBudget()
    {
        var first = new StudyBlock("first", "物理", 500, 25, TaskId: "物理") { HasStarted = true };
        var second = first with { Id = "second", StartMinute = 550 };
        var unmatched = first with { Id = "without-history", StartMinute = 600 };
        var active = first with { Id = "running", StartMinute = 650 };
        var early = Record("one", first.Id, 90);
        var interrupted = Record("two", second.Id, 30) with { Outcome = FocusSessionOutcome.Interrupted };
        var history = new[]
        {
            early, interrupted, early, Record("free", null, 600),
            Record("different-plan", "other", 300),
            Record("yesterday", first.Id, 300) with { StartedLocalDate = Today.AddDays(-1) }
        };
        var plan = DailyStudyPlanner.Build(Today, 2, [new(900, 960)], [TaskItem("物理", 40)],
            25, 5, [first, second, unmatched, active], earliestMinute: 700,
            history: history, activeBlockId: active.Id);
        var remaining = plan.Blocks.Single(block => !block.HasStarted);
        Assert.AreEqual(13, remaining.Minutes); // 40 estimated - 2 actual - 25 in progress.
        Assert.IsEmpty(plan.Unscheduled);
    }

    [TestMethod]
    public void Replan_IncludesRestAfterLockedFocus_AndSkipsReservedMinutes()
    {
        var first = new StudyBlock("first", "复习", 600, 25) { HasStarted = true };
        var draft = DailyStudyPlanner.Build(Today, 0, [new(600, 645)], [TaskItem("英语", 15)],
            25, 5, [first]);
        Assert.AreEqual(first, draft.Blocks[0]);
        Assert.IsTrue(draft.Blocks[1].IsBreak);
        Assert.AreEqual(625, draft.Blocks[1].StartMinute);
        Assert.AreEqual(630, draft.Blocks[2].StartMinute);
    }

    [TestMethod]
    public void Validate_RejectsOverlapOverflowUnknownRangeAndDuplicateIds()
    {
        var plan = Example();
        var block = plan.Blocks.Single();
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Blocks = [block, block with { Id = "other" }] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Blocks = [block, block with { StartMinute = 630 }] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Blocks = [block with { StartMinute = int.MaxValue }] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Windows = [new(0, 600)] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Windows = [new(590, 625), new(610, 700)] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Blocks = [block with { Minutes = 181 }] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with { Blocks = [block with { StartPending = true }] }));
        Assert.ThrowsExactly<InvalidDataException>(() => DailyStudyPlanner.Validate(plan with
            { Blocks = [block with { StartPending = true, HasStarted = true, IsBreak = true }] }));
        DailyStudyPlanner.Validate(plan with { Blocks = [block with { HasStarted = true, StartPending = true }] });
    }

    [TestMethod]
    [DataRow("现在有90分钟", 845, 935)]
    [DataRow("今晚有 90 分钟，先复习英语", 1140, 1230)]
    [DataRow("现在有一个半小时", 845, 935)]
    [DataRow("我只有半小时", 845, 875)]
    [DataRow("现在有90分钟，先做物理", 845, 935)]
    [DataRow("今晚只有90分钟", 1140, 1230)]
    [DataRow("今天有两小时三十分钟", 845, 995)]
    [DataRow("23:10—24:00", 1390, 1440)]
    [DataRow("晚上八点到九点半", 1200, 1290)]
    [DataRow("从现在到今晚十点，学英语", 845, 1320)]
    [DataRow("现在到晚上9点半，学英语", 845, 1290)]
    [DataRow("接下来到21：15", 845, 1275)]
    [DataRow("19:00-20:00，学英语", 1140, 1200)]
    public void Availability_ParsesExplicitRangeOrSuggestedStart(string input, int start, int end)
    {
        Assert.IsTrue(StudyAvailability.TryParse(input, Now, out var windows));
        CollectionAssert.AreEqual(new[] { new StudyWindow(start, end) }, windows);
    }

    [TestMethod]
    public void Availability_RecognizesMultiplePeriodsAndInheritsTheEndpointPeriod()
    {
        Assert.IsTrue(StudyAvailability.TryParse("下午三点到四点、晚上八点到九点半。", Now, out var windows));
        CollectionAssert.AreEqual(new[] { new StudyWindow(900, 960), new StudyWindow(1200, 1290) }, windows);
        Assert.IsTrue(StudyAvailability.TryParse("今晚有90分钟", Now.AddHours(6), out windows));
        Assert.AreEqual(1205, windows.Single().StartMinute);
    }

    [TestMethod]
    [DataRow("晚上有空")]
    [DataRow("23:10 到 24:20")]
    [DataRow("19:00-20:00，19:30-22:00")]
    [DataRow("晚上十一点到凌晨一点")]
    [DataRow("今晚有六小时")]
    [DataRow("19:00–20:00 上课没空，20:00–21:00 有空")]
    [DataRow("19:00-20:00 要去实验室，20:00-21:00 可用")]
    [DataRow("今晚从19:00-21:00提前半小时结束")]
    [DataRow("把19:00-20:00的安排重排到21:00-22:00")]
    [DataRow("上午只有半小时")]
    [DataRow("下午有半小时")]
    [DataRow("我下午只有半小时，先做物理")]
    [DataRow("下周19:00-20:00有空")]
    [DataRow("19:00-20:00，另外还有半小时")]
    [DataRow("现在到晚上，学英语")]
    [DataRow("接下来到晚上")]
    [DataRow("从现在到14:00，学英语")]
    [DataRow("从现在到今晚九点，中间有会，学英语")]
    public void Availability_RejectsUnspecifiedOrImpossibleTime(string text)
    {
        Assert.IsFalse(StudyAvailability.TryParse(text, Now, out var windows));
        Assert.AreEqual(0, windows.Length);
    }

    [TestMethod]
    public void MemoryStore_CopiesBoundariesAndRejectsOldDraftAfterFirstSave()
    {
        var store = new DailyStudyPlanStore(null);
        var draft = Example();
        var saved = store.Save(draft, 0);
        draft.Windows[0] = new(0, 1);
        saved.Blocks[0] = saved.Blocks[0] with { Title = "已编辑" };
        var current = store.Load(Today);
        Assert.AreEqual(1L, current.Revision);
        Assert.AreEqual(600, current.Windows[0].StartMinute);
        Assert.AreEqual("学习", current.Blocks[0].Title);
        Assert.ThrowsExactly<InvalidDataException>(() => store.Save(Example(), 0));
        Assert.AreEqual(0L, store.Load(Today.AddDays(1)).Revision);
    }

    [TestMethod]
    public void DiskStore_RejectsStaleAndSameRevisionExternalChanges_ProtectsDamagedDay()
    {
        DirectoryInfo root = Directory.CreateTempSubdirectory("DesktopOrganizer-StudyPlan-");
        try
        {
            var first = new DailyStudyPlanStore(root.FullName);
            var second = new DailyStudyPlanStore(root.FullName);
            Assert.AreEqual(0L, first.Load(Today).Revision);
            Assert.AreEqual(0, root.GetFiles().Length);
            var one = first.Save(Example(), 0);
            var stale = second.Load(Today);
            var two = first.Save(one with { Unscheduled = ["待安排"] }, 1);
            Assert.ThrowsExactly<InvalidDataException>(() => second.Save(stale, 1));
            string file = root.GetFiles("*.json").Single().FullName;
            File.AppendAllText(file, " ");
            Assert.ThrowsExactly<InvalidDataException>(() => first.Save(two, 2));
            Assert.AreEqual("待安排", second.Load(Today).Unscheduled.Single());

            byte[] backup = File.ReadAllBytes(file + ".bak");
            File.WriteAllText(file, "[broken]");
            Assert.ThrowsExactly<InvalidDataException>(() => first.Load(Today));
            Assert.ThrowsExactly<InvalidDataException>(() => first.Save(two, 2));
            Assert.AreEqual("[broken]", File.ReadAllText(file));
            CollectionAssert.AreEqual(backup, File.ReadAllBytes(file + ".bak"));
            File.Delete(file);
            Assert.ThrowsExactly<InvalidDataException>(() => first.Save(Example(), 0));
            Assert.AreEqual(1L, first.Save(Example() with { Date = Today.AddDays(1) }, 0).Revision);
        }
        finally { root.Delete(recursive: true); }
    }

    private static DailyStudyPlan Example() => new(Today, 0,
        [new(600, 660)], [new("id", "学习", 600, 25)], []);

    private static FocusTaskItem TaskItem(string title, int minutes, int priority = 0, DateOnly? due = null) =>
        new(title, title, false, Now.ToUniversalTime()) { EstimatedMinutes = minutes, Priority = priority, DueDate = due };

    private static FocusSessionRecord Record(string id, string? blockId, int seconds) =>
        new FocusSessionRecord(id, "物理", "物理", Now.ToUniversalTime(), Today, Now.Offset,
            Now.AddSeconds(seconds).ToUniversalTime(), 25, TimeSpan.FromSeconds(seconds).Ticks, FocusSessionOutcome.EarlyEnded)
        { PlanBlockId = blockId, PlanBlockTitle = blockId is null ? null : "物理" };
}
