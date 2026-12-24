using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyReminderCoordinatorTests
{
    [TestMethod]
    public async Task StartingFromTheLiveReminderUsesTheAppliedSlotAndRejectsSupersededClicks()
    {
        var clock = new ManualFocusTimeProvider();
        var records = new MemoryFocusWorkspaceStore();
        var focus = new FocusWorkspaceController(new FocusCountdown(clock), records, clock);
        await focus.InitializeAsync();
        await focus.AddTaskAsync("练习口语");
        var task = focus.State.Tasks.Single();
        var study = Open(focus, clock);
        var missed = new StudyBlock("early", "早读", 450, 25);
        var current = new StudyBlock("now", "英语口语", 480, 25, TaskId: task.Id);
        study.ReplaceDraft(study.Current with { Windows = [new(450, 505)], Blocks = [missed, current] });
        Assert.IsNull(study.GetDueReminder(), "待确认的草稿不能触发提醒。");
        study.Adopt();
        Assert.AreEqual(current, study.Next, "桌宠和工作台应优先推荐当前的时段。");
        Assert.AreEqual(1, study.Recommendation.MissedStudyCount);
        var beforeEdit = study.GetDueReminder();
        Assert.IsNotNull(beforeEdit);
        Assert.AreEqual(current, beforeEdit.Block);
        Assert.IsNull(focus.Active);

        var revised = current with { Title = "英语跟读" };
        study.ReplaceDraft(study.Current with { Blocks = [missed, revised] });
        Assert.IsNull(study.GetDueReminder());
        Assert.IsFalse(study.RespondToReminder(beforeEdit, StudyReminderChoice.Start));
        study.Adopt();
        Assert.IsFalse(study.RespondToReminder(beforeEdit, StudyReminderChoice.Start));
        Assert.IsNull(focus.Active);
        var due = study.GetDueReminder();
        Assert.IsNotNull(due);
        Assert.AreEqual(revised, due.Block);
        Assert.IsTrue(study.RespondToReminder(due, StudyReminderChoice.Start));
        Assert.AreEqual(revised.Id, focus.Active?.PlanBlockId);
        Assert.AreEqual(task.Id, focus.Active?.TaskId);
        Assert.IsTrue(study.Current.Blocks.Single(b => b.Id == revised.Id).HasStarted);
        Assert.IsFalse(study.Current.Blocks.Single(b => b.Id == missed.Id).HasStarted);
        Assert.IsNull(study.GetDueReminder());
        Assert.IsFalse(study.RespondToReminder(due, StudyReminderChoice.Start));
        Assert.AreEqual(0, records.ReadHistory().Total);
        await study.RecoverPendingStartsAsync();
    }

    [TestMethod]
    public async Task SnoozeIsRestoredAfterRestartWithoutChangingTheAdoptedPlanOrBookingTime()
    {
        var directory = Directory.CreateTempSubdirectory("DesktopOrganizer-ReminderRestart-");
        try
        {
            var clock = new ManualFocusTimeProvider();
            var records = new MemoryFocusWorkspaceStore();
            var focus = new FocusWorkspaceController(new FocusCountdown(clock), records, clock);
            await focus.InitializeAsync();
            var study = Open(focus, clock, directory.FullName);
            var block = new StudyBlock("study", "听力练习", 480, 3);
            study.ReplaceDraft(study.Current with { Windows = [new(480, 483)], Blocks = [block] });
            study.Adopt();
            long revision = study.Current.Revision;
            var due = study.GetDueReminder();
            Assert.IsNotNull(due);
            Assert.IsTrue(study.RespondToReminder(due, StudyReminderChoice.Snooze));

            var restartedFocus = new FocusWorkspaceController(new FocusCountdown(clock), records, clock);
            await restartedFocus.InitializeAsync();
            var restarted = Open(restartedFocus, clock, directory.FullName);
            clock.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
            Assert.IsNull(restarted.GetDueReminder());
            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.AreEqual(due, restarted.GetDueReminder(), "答应稍后再提醒的短时段可以跨过原定结束时间。");
            Assert.IsTrue(restarted.RespondToReminder(due, StudyReminderChoice.Dismiss));
            Assert.IsNull(Open(restartedFocus, clock, directory.FullName).GetDueReminder());
            Assert.AreEqual(revision, restarted.Current.Revision);
            Assert.AreEqual(block, restarted.Current.Blocks.Single());
            Assert.AreEqual(FocusCountdownState.Idle, restartedFocus.Countdown.State);
            Assert.AreEqual(0, records.ReadHistory().Total);
        }
        finally { directory.Delete(recursive: true); }
    }

    [TestMethod]
    public async Task DisablingRemindersAndRunningOrPausingFreeFocusSuppressTheOpenAction()
    {
        var clock = new ManualFocusTimeProvider();
        var focus = new FocusWorkspaceController(new FocusCountdown(clock), new MemoryFocusWorkspaceStore(), clock);
        await focus.InitializeAsync();
        var study = Open(focus, clock);
        study.ReplaceDraft(study.Current with { Windows = [new(480, 500)], Blocks = [new("b", "背单词", 480, 20)] });
        study.Adopt();
        var due = study.GetDueReminder();
        Assert.IsNotNull(due);
        study.SetRemindersEnabled(false);
        Assert.IsFalse(study.RemindersEnabled);
        Assert.IsNull(study.GetDueReminder());
        Assert.IsFalse(study.RespondToReminder(due, StudyReminderChoice.Start));
        study.SetRemindersEnabled(true);
        Assert.AreEqual(due, study.GetDueReminder());

        Assert.IsTrue(focus.Start(25, false));
        Assert.IsNull(study.GetDueReminder());
        focus.PauseOrResume();
        Assert.IsNull(study.GetDueReminder());
        Assert.IsFalse(study.RespondToReminder(due, StudyReminderChoice.Start));
        Assert.IsNull(focus.Active?.PlanBlockId);
        focus.Reset();
        await focus.FlushAsync();
        Assert.AreEqual(due, study.GetDueReminder());
    }

    private static StudyDayCoordinator Open(FocusWorkspaceController focus, ManualFocusTimeProvider clock, string? directory = null)
    {
        var settings = new StudyAssistantSettings(null);
        return new StudyDayCoordinator(focus, new DailyStudyPlanStore(directory), new StudyAssistantClient(settings, clock: clock),
            settings, clock, new StudyReminderChoiceStore(directory));
    }
}
