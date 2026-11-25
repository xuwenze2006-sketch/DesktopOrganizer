namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAgendaSnapshotTests
{
    private static readonly DateTimeOffset Morning = new(2026, 11, 25, 8, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateOnly Today = DateOnly.FromDateTime(Morning.DateTime);
    private static readonly StudyBlock Reading = new("read", "阅读", 480, 20);
    private static readonly StudyBlock Rest = new("break", "散步", 500, 5, IsBreak: true);
    private static readonly StudyBlock Listening = new("listen", "听力", 505, 25);
    private static readonly StudyBlock Writing = new("write", "写作", 540, 20);

    private static DailyStudyPlan Applied(params StudyBlock[] blocks) => new(Today, 1, [new(0, 1440)], blocks, []);

    [TestMethod]
    public void UnappliedOrPreviousDayPlanLeavesTodayEmpty()
    {
        var applied = Applied(Reading);
        foreach (var plan in new[] { applied with { Revision = 0 }, applied with { Date = Today.AddDays(-1) }, Applied() })
        {
            var snapshot = DesktopAgendaSnapshot.Build(plan, Morning);
            Assert.AreEqual(Today, snapshot.Date);
            Assert.IsEmpty(snapshot.Rows);
            Assert.IsEmpty(snapshot.AllRows);
            Assert.IsNull(snapshot.Note);
        }
    }

    [TestMethod]
    public void CurrentTimeSlotAndUpcomingItemsUseLocalTimeAndIncludePlannedBreaks()
    {
        var plan = Applied(Writing, Listening, Rest, Reading);
        var start = DesktopAgendaSnapshot.Build(plan, Morning);
        CollectionAssert.AreEqual(new[] { "阅读", "散步", "听力", "写作" }, start.AllRows.Select(row => row.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "阅读", "散步", "听力" }, start.Rows.Select(row => row.Title).ToArray());
        Assert.AreEqual(new DesktopAgendaRow("08:00–08:20", "阅读", "当前时段", true), start.Rows[0]);
        Assert.AreEqual("休息", start.Rows[1].Status);
        var atBreak = DesktopAgendaSnapshot.Build(plan, Morning.AddMinutes(20));
        Assert.AreEqual(new DesktopAgendaRow("08:20–08:25", "散步", "休息时段", true), atBreak.Rows[0]);
        Assert.HasCount(1, atBreak.Rows.Where(row => row.IsCurrent).ToArray());
        var inGap = DesktopAgendaSnapshot.Build(plan, Morning.AddMinutes(52));
        Assert.AreEqual("已过时段", inGap.AllRows[0].Status);
        Assert.AreEqual(inGap.AllRows[3], inGap.Rows.Single());
        Assert.AreEqual(new DesktopAgendaRow("09:00–09:20", "写作", "待开始", false), inGap.Rows.Single());
    }

    [TestMethod]
    public void OngoingOrPausedPlanRoundTakesPrecedenceOverTheWallClock()
    {
        var active = new FocusActiveSession("session", null, null, Morning, Today, Morning.Offset, 20, 0, Morning)
            { PlanBlockId = Reading.Id };
        var plan = Applied(Reading with { HasStarted = true }, Rest, Listening, Writing);
        var now = Morning.AddMinutes(28);
        var paused = DesktopAgendaSnapshot.Build(plan, now, active, FocusCountdownState.Paused);
        Assert.AreEqual(new DesktopAgendaRow("08:00–08:20", "阅读", "已暂停", true), paused.Rows[0]);
        Assert.AreEqual("听力", paused.Rows[1].Title);
        Assert.IsFalse(paused.Rows[1].IsCurrent);
        var running = DesktopAgendaSnapshot.Build(plan, now, active, FocusCountdownState.Running);
        Assert.AreEqual("专注中", running.Rows[0].Status);
        var previousDay = DesktopAgendaSnapshot.Build(plan, now, active with { StartedLocalDate = Today.AddDays(-1) }, FocusCountdownState.Running);
        Assert.AreEqual("听力", previousDay.Rows[0].Title);
    }

    [TestMethod]
    public void AfterLastSlotTheRecapKeepsUnstartedAndUnconfirmedStatesDistinct()
    {
        var plan = Applied(Reading, Rest with { HasStarted = true }, Listening with { HasStarted = true, StartPending = true }, Writing);
        var ended = DesktopAgendaSnapshot.Build(plan, Morning.AddHours(2));
        CollectionAssert.AreEqual(new[] { "已开始", "启动待确认", "已过时段" }, ended.Rows.Select(row => row.Status).ToArray());
        Assert.IsFalse(ended.Rows.Any(row => row.IsCurrent));
        Assert.IsNotNull(ended.Note);
    }
}
