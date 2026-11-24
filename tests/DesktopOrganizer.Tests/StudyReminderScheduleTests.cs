using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyReminderScheduleTests
{
    private static readonly DateTimeOffset Midnight = new(2026, 11, 24, 0, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateOnly Today = DateOnly.FromDateTime(Midnight.DateTime);

    private static DailyStudyPlan Plan(params StudyBlock[] blocks) =>
        new(Today, 1, [new(0, 1440)], blocks, []);

    [TestMethod]
    public void OnlyTheCurrentLocalTimeSlotIsDueIncludingItsStartButExcludingItsEnd()
    {
        var schedule = new StudyReminderSchedule();
        var study = new StudyBlock("study", "复习英语", 1, 25);
        var rest = new StudyBlock("rest", "休息", 26, 5, true);
        var plan = Plan(study, rest);

        Assert.IsNull(schedule.GetDue(plan, [], Midnight.AddSeconds(59), true));
        var shown = schedule.GetDue(plan, [], Midnight.AddMinutes(1), true);
        Assert.IsNotNull(shown);
        Assert.AreEqual(Today, shown.Date);
        Assert.AreEqual(study, shown.Block);
        Assert.AreEqual(shown, schedule.GetDue(plan, [], Midnight.AddMinutes(26).AddTicks(-1), true));
        Assert.AreEqual(rest, schedule.GetDue(plan, [], Midnight.AddMinutes(26), true)?.Block);
        Assert.IsNull(schedule.GetDue(plan, [], Midnight.AddMinutes(31), true));
        Assert.IsNull(schedule.GetDue(plan, [], Midnight.AddDays(1).AddMinutes(1), true));
        Assert.IsFalse(plan.Blocks.Any(b => b.HasStarted));
    }

    [TestMethod]
    public void RequiresAnAppliedPlanAvailableTimerAndUnstartedEligibleTask()
    {
        var schedule = new StudyReminderSchedule();
        var task = new FocusTaskItem("english", "英语", false, Midnight);
        var block = new StudyBlock("study", "听力练习", 0, 25, TaskId: task.Id);
        var plan = Plan(block);
        var now = Midnight.AddMinutes(10);

        Assert.IsNull(schedule.GetDue(plan with { Revision = 0 }, [task], now, true));
        Assert.IsNull(schedule.GetDue(plan, [task], now, false));
        Assert.IsNull(schedule.GetDue(plan, [], now, true));
        Assert.IsNull(schedule.GetDue(plan, [task with { IsCompleted = true }], now, true));
        Assert.IsNull(schedule.GetDue(Plan(block with { HasStarted = true }), [task], now, true));
        Assert.AreEqual(block, schedule.GetDue(plan, [task], now, true)?.Block);
    }

    [TestMethod]
    public void SnoozeSilencesFiveMinutesThenReturnsTheRequestedSegmentAcrossAnAdjacentSlot()
    {
        var schedule = new StudyReminderSchedule();
        var first = new StudyBlock("read", "英语阅读", 0, 10);
        var second = new StudyBlock("write", "写作", 10, 25);
        var plan = Plan(first, second);
        var now = Midnight.AddMinutes(9).AddSeconds(30);
        var shown = schedule.GetDue(plan, [], now, true);
        Assert.IsNotNull(shown);
        schedule.Snooze(shown, now);

        Assert.IsNull(schedule.GetDue(plan, [], now.AddMinutes(5).AddTicks(-1), true));
        Assert.AreEqual(shown, schedule.GetDue(plan, [], now.AddMinutes(5), true));
        Assert.AreEqual(shown, schedule.GetDue(plan, [], now.AddMinutes(9), true));
        Assert.AreEqual(second, schedule.GetDue(plan, [], now.AddMinutes(10), true)?.Block);
        Assert.IsFalse(plan.Blocks.Any(b => b.HasStarted));
    }

    [TestMethod]
    public void AChangedOrStartedSegmentCannotReappearFromSnooze()
    {
        var schedule = new StudyReminderSchedule();
        var block = new StudyBlock("study", "英语听力", 0, 25);
        var plan = Plan(block);
        var due = schedule.GetDue(plan, [], Midnight, true);
        Assert.IsNotNull(due);
        schedule.Snooze(due, Midnight);

        var later = block with { StartMinute = 60 };
        var revised = plan with { Revision = 2, Blocks = [later] };
        Assert.IsNull(schedule.GetDue(revised, [], Midnight.AddMinutes(5), true));
        var updated = schedule.GetDue(revised, [], Midnight.AddHours(1), true);
        Assert.IsNotNull(updated);
        Assert.AreEqual(later, updated.Block);
        schedule.Snooze(updated, Midnight.AddHours(1));
        Assert.IsNull(schedule.GetDue(revised with { Blocks = [later with { HasStarted = true }] },
            [], Midnight.AddMinutes(65), true));
    }

    [TestMethod]
    public void DismissingOnlySilencesThatScheduledSegmentOnThatDate()
    {
        var schedule = new StudyReminderSchedule();
        var block = new StudyBlock("study", "复习英语", 0, 25);
        var plan = Plan(block);
        var shown = schedule.GetDue(plan, [], Midnight, true);
        Assert.IsNotNull(shown);
        schedule.Dismiss(shown);
        Assert.IsNull(schedule.GetDue(plan with { Revision = 2 }, [], Midnight.AddMinutes(5), true));

        var retimed = block with { StartMinute = 5 };
        Assert.AreEqual(retimed, schedule.GetDue(plan with { Revision = 3, Blocks = [retimed] },
            [], Midnight.AddMinutes(5), true)?.Block);
        var tomorrow = plan with { Date = Today.AddDays(1) };
        Assert.AreEqual(block, schedule.GetDue(tomorrow, [], Midnight.AddDays(1), true)?.Block);
    }

    [TestMethod]
    public void RestoringTodaysChoicesHonorsSnoozeAndDismissalForUnchangedBlocksOnly()
    {
        var schedule = new StudyReminderSchedule();
        var first = new StudyBlock("first", "复习", 0, 25);
        var second = new StudyBlock("second", "练习", 25, 25);
        var plan = Plan(first, second);
        var firstPrompt = schedule.GetDue(plan, [], Midnight, true);
        Assert.IsNotNull(firstPrompt);
        schedule.Dismiss(firstPrompt);
        var later = Midnight.AddMinutes(25);
        var secondPrompt = schedule.GetDue(plan, [], later, true);
        Assert.IsNotNull(secondPrompt);
        schedule.Snooze(secondPrompt, later);

        string json = JsonSerializer.Serialize(schedule.Snapshot());
        var choices = JsonSerializer.Deserialize<StudyReminderDecisions>(json);
        Assert.IsNotNull(choices);
        var reopened = new StudyReminderSchedule(choices);
        Assert.IsNull(reopened.GetDue(plan, [], later.AddMinutes(4), true));
        Assert.AreEqual(secondPrompt, reopened.GetDue(plan, [], later.AddMinutes(5), true));
        Assert.IsNull(new StudyReminderSchedule(choices).GetDue(Plan(first), [], Midnight, true));

        var revised = second with { Title = "听力" };
        Assert.AreEqual(revised, new StudyReminderSchedule(choices).GetDue(
            plan with { Revision = 2, Blocks = [first, revised] }, [], later.AddMinutes(1), true)?.Block);
        var tomorrow = plan with { Date = Today.AddDays(1) };
        Assert.AreEqual(first, new StudyReminderSchedule(choices).GetDue(tomorrow, [], Midnight.AddDays(1), true)?.Block);
    }

    [TestMethod]
    public void SnoozeAtMidnightDoesNotCarryYesterdayIntoTodaysPlan()
    {
        var schedule = new StudyReminderSchedule();
        var late = new StudyBlock("last", "回顾", 1430, 10);
        var shown = schedule.GetDue(Plan(late), [], Midnight.AddMinutes(1439), true);
        Assert.IsNotNull(shown);
        schedule.Snooze(shown, Midnight.AddMinutes(1439));

        var next = new StudyBlock("next", "整理笔记", 0, 10);
        var tomorrow = Plan(next) with { Date = Today.AddDays(1) };
        Assert.AreEqual(next, schedule.GetDue(tomorrow, [], Midnight.AddDays(1).AddMinutes(4), true)?.Block);
    }
}
