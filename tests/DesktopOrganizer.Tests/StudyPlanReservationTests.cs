using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyPlanReservationTests
{
    private static readonly DateOnly Day = new(2026, 10, 20);

    [TestMethod]
    public async Task RecoveryDistinguishesInterruptedStartsFromUnusedReservationsAndOldLocks()
    {
        var records = new MemoryFocusWorkspaceStore();
        var clock = new ManualFocusTimeProvider();
        var utc = clock.GetUtcNow();
        records.SaveCheckpoint(new()
        {
            Revision = 1,
            Active = new FocusActiveSession("session", null, null, utc, Day, TimeSpan.FromHours(8),
                10, 0, utc) { PlanBlockId = "started", PlanBlockTitle = "已启动" }
        });
        var plans = new DailyStudyPlanStore(null);
        var actual = new StudyBlock("started", "已启动", 480, 10) { HasStarted = true, StartPending = true };
        var unused = new StudyBlock("unused", "仅预留", 495, 10) { HasStarted = true, StartPending = true };
        var legacy = new StudyBlock("legacy", "旧计划", 510, 10) { HasStarted = true };
        plans.Save(new(Day, 0, [new(480, 550)], [actual, unused, legacy], []), 0);
        var study = await Open(records, plans, clock);
        study.ReplaceDraft(study.Current with { Unscheduled = ["保留手改"] });
        await study.RecoverPendingStartsAsync();
        CollectionAssert.AreEqual(new[] { actual with { StartPending = false },
            unused with { StartPending = false, HasStarted = false }, legacy }, study.Current.Blocks);
        CollectionAssert.AreEqual(study.Current.Blocks, study.Draft!.Blocks);
        CollectionAssert.AreEqual(new[] { "保留手改" }, study.Draft.Unscheduled);
        var recovered = plans.Load(Day);
        Assert.AreEqual(recovered.Revision, study.Draft.Revision);
        await study.RecoverPendingStartsAsync();
        Assert.AreEqual(recovered.Revision, plans.Load(Day).Revision);
        study.Adopt();
        Assert.AreEqual("unused", study.Next?.Id);
    }

    [TestMethod]
    public async Task StartingWithADraftLeavesBothTheDraftAndReservationUntouched()
    {
        var plans = new DailyStudyPlanStore(null);
        plans.Save(new(Day, 0, [new(480, 540)], [new("one", "英语", 480, 10)], []), 0);
        var study = await Open(new MemoryFocusWorkspaceStore(), plans, new ManualFocusTimeProvider());
        study.ReplaceDraft(study.Current with { Unscheduled = ["手动添加"] });
        var draft = study.Draft;
        Assert.IsFalse(study.StartBlock("one"));
        Assert.AreSame(draft, study.Draft);
        Assert.IsFalse(plans.Load(Day).Blocks.Single().HasStarted);
    }

    [TestMethod]
    public async Task AFailedCheckpointCannotConfirmStartOrUnlockAnActiveRound()
    {
        var records = new FailingCheckpoint();
        var plans = new DailyStudyPlanStore(null);
        var clock = new ManualFocusTimeProvider();
        plans.Save(new(Day, 0, [new(480, 540)], [new("one", "英语", 480, 10)], []), 0);
        var study = await Open(records, plans, clock);
        Assert.IsTrue(study.StartBlock("one"));
        await study.RecoverPendingStartsAsync();
        Assert.IsTrue(plans.Load(Day).Blocks.Single().StartPending);
        Assert.IsFalse(study.StartBlock("one"));
        var restarted = await Open(records, plans, clock);
        await restarted.RecoverPendingStartsAsync();
        Assert.IsFalse(plans.Load(Day).Blocks.Single().HasStarted);
    }

    private static async Task<StudyDayCoordinator> Open(IFocusWorkspaceStore records, DailyStudyPlanStore plans,
        ManualFocusTimeProvider clock)
    {
        var focus = new FocusWorkspaceController(new FocusCountdown(clock), records, clock);
        await focus.InitializeAsync();
        var settings = new StudyAssistantSettings(null);
        return new(focus, plans, new StudyAssistantClient(settings, clock: clock), settings, clock);
    }

    private sealed class FailingCheckpoint : IFocusWorkspaceStore
    {
        public FocusWorkspaceLoadResult Load() => new(FocusWorkspaceState.CreateDefault(), FocusCheckpoint.Empty, false, null);
        public void SaveState(FocusWorkspaceState next) { }
        public void SaveCheckpoint(FocusCheckpoint next) => throw new IOException("测试写入失败");
        public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records) { }
        public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50)
            => new([], 0);
    }
}
