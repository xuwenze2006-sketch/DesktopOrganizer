namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyAvailabilityChangeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 19, 30, 0, TimeSpan.FromHours(8));
    private static readonly DailyStudyPlan Basis = new(new(2026, 11, 26), 1, [new(1140, 1260)],
        [new("read", "阅读", 1140, 50)], []);

    [TestMethod]
    [DataRow("今晚只能到八点半", 1230)]
    [DataRow("我晚上只能学到八点半了。", 1230)]
    [DataRow("今天只能学到晚上九点", 1260)]
    [DataRow("现在只有半小时", 1200)]
    [DataRow("接下来只有 45 分钟。", 1215)]
    public void ExplicitEndOrContinuousAvailabilityIsAClockDeadline(string input, int end)
    {
        Assert.IsTrue(StudyAvailability.TryParseChange(input, Now, Basis, out var change));
        Assert.AreEqual(new StudyTimeChange(EndMinute: end), change);
    }

    [TestMethod]
    [DataRow("今天临时少半小时", 30, true)]
    [DataRow("临时少了四十五分钟！", 45, true)]
    [DataRow("今天一共只剩30分钟", 30, false)]
    [DataRow("只剩半小时了", 30, false)]
    public void ReductionAndRemainingBudgetHaveDifferentMeanings(string input, int minutes, bool reduction)
    {
        Assert.IsTrue(StudyAvailability.TryParseChange(input, Now, Basis, out var change));
        Assert.AreEqual(reduction ? new StudyTimeChange(ReduceMinutes: minutes) :
            new StudyTimeChange(RemainingMinutes: minutes), change);
    }

    [TestMethod]
    [DataRow("19:30到20:00没空", 1170, 1200)]
    [DataRow("我临时有事，接下来半小时没空", 1170, 1200)]
    [DataRow("今天从晚上八点一刻到九点要开会。", 1215, 1260)]
    public void ACompleteBusyIntervalIsRemoved(string input, int start, int end)
    {
        Assert.IsTrue(StudyAvailability.TryParseChange(input, Now, Basis, out var change));
        Assert.AreEqual(new StudyTimeChange(BusyStartMinute: start, BusyEndMinute: end), change);
    }

    [TestMethod]
    [DataRow("听力只剩十分钟")]
    [DataRow("十分钟")]
    [DataRow("19:30到20:00没空吗？")]
    [DataRow("今天临时少半小时，不过先做英语")]
    [DataRow("今晚只能学到八点半，先做英语")]
    [DataRow("不是今晚只能到八点半")]
    [DataRow("明晚只能到九点")]
    [DataRow("要是今晚只能到八点半呢")]
    [DataRow("从19:00到明早8点没空")]
    [DataRow("八点到九点没空")]
    [DataRow("今晚只能到25:00")]
    public void LeavesQuestionsOtherDaysAndTaskEditsToTheConversation(string input)
    {
        Assert.IsFalse(StudyAvailability.TryParseChange(input, Now, Basis, out _));
    }

    [TestMethod]
    public void RequiresAnExistingScheduleForTodayAndCannotExtendIntoTomorrow()
    {
        Assert.IsFalse(StudyAvailability.TryParseChange("今天少半小时", Now, DailyStudyPlan.Empty(Basis.Date), out _));
        Assert.IsFalse(StudyAvailability.TryParseChange("今天少半小时", Now, Basis with { Date = Basis.Date.AddDays(-1) }, out _));
        Assert.IsFalse(StudyAvailability.TryParseChange("接下来只有半小时", Now.AddHours(4.25), Basis, out _));
    }
}
