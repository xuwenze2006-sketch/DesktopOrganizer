using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyPlanCompressionTests
{
    private static readonly DateOnly Date = new(2026, 11, 26);

    [TestMethod]
    public void EarlierFinishKeepsStudyOrderTaskIdsAndABreak()
    {
        var original = new DailyStudyPlan(Date, 4, [new(1140, 1260)],
            [new("a", "听力", 1140, 50, TaskId: "english"), new("b", "休息", 1190, 5, IsBreak: true),
             new("c", "阅读", 1195, 60, TaskId: "reading")], ["整理笔记"]) { Assumption = "今晚先排到九点" };
        var revised = StudyPlanCompression.Apply(original, new(EndMinute: 1230), 1140, []);
        CollectionAssert.AreEqual(new[] { "a", "b", "c" }, revised.Blocks.Select(b => b.Id).ToArray());
        CollectionAssert.AreEqual(new[] { "english", "reading" }, revised.Blocks.Where(b => !b.IsBreak).Select(b => b.TaskId).ToArray());
        Assert.IsTrue(revised.Blocks[0].Minutes < 50 && revised.Blocks[2].Minutes < 60);
        Assert.IsTrue(revised.Blocks[1].Minutes > 0);
        Assert.AreEqual(90, revised.Blocks.Sum(b => b.Minutes));
        CollectionAssert.AreEqual(new[] { new StudyWindow(1140, 1230) }, revised.Windows);
        CollectionAssert.AreEqual(original.Unscheduled, revised.Unscheduled);
        Assert.AreEqual(Date, revised.Date);
        Assert.AreEqual(4L, revised.Revision);
        Assert.IsNull(revised.Assumption);
        Assert.AreEqual(60, original.Blocks[2].Minutes);
    }

    [TestMethod]
    public void RemainingAndReductionTrimExistingWindowsWithoutFillingTheGap()
    {
        var basis = new DailyStudyPlan(Date, 0, [new(1140, 1190), new(1230, 1260)],
            [new("listen", "听力", 1160, 15), new("read", "阅读", 1230, 20)], []);
        var onlyLeft = StudyPlanCompression.Apply(basis, new(RemainingMinutes: 30), 1170, []);
        var shorter = StudyPlanCompression.Apply(basis, new(ReduceMinutes: 5), 1170, []);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1170, 1190), new(1230, 1240) }, onlyLeft.Windows);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1170, 1190), new(1230, 1255) }, shorter.Windows);
        CollectionAssert.AreEqual(new[] { "listen", "read" }, onlyLeft.Blocks.Select(b => b.Id).ToArray());
        Assert.AreEqual(1170, onlyLeft.Blocks[0].StartMinute);
        Assert.AreEqual(1230, onlyLeft.Blocks[1].StartMinute);
        CollectionAssert.AreEqual(new[] { 15, 10 }, onlyLeft.Blocks.Select(b => b.Minutes).ToArray());
    }

    [TestMethod]
    public void BusyIntervalPreservesUnaffectedStartsAndCannotContainAnyNewBlock()
    {
        var basis = new DailyStudyPlan(Date, 0, [new(1140, 1260)],
            [new("a", "听力", 1145, 10), new("b", "阅读", 1180, 20), new("c", "复盘", 1240, 10)], []);
        var revised = StudyPlanCompression.Apply(basis, new(BusyStartMinute: 1160, BusyEndMinute: 1210), 1140, []);
        Assert.AreEqual(basis.Blocks[0], revised.Blocks[0]);
        Assert.AreEqual(basis.Blocks[2], revised.Blocks[2]);
        Assert.AreEqual(1210, revised.Blocks[1].StartMinute);
        Assert.AreEqual(20, revised.Blocks[1].Minutes);
    }

    [TestMethod]
    public void ActiveRoundConsumesRemainingBudgetAndMissedWorkIsDeferred()
    {
        var active = new StudyBlock("a", "正在阅读", 1150, 40, TaskId: "book") { HasStarted = true };
        var basis = new DailyStudyPlan(Date, 3, [new(1110, 1260)], [new("m", "错过的听力", 1110, 10),
            active, new("n", "复盘", 1200, 20)], ["复习公式"]);
        var revised = StudyPlanCompression.Apply(basis, new(RemainingMinutes: 30), 1170, [active]);
        Assert.AreSame(active, revised.Blocks[0]);
        Assert.AreEqual(1190, revised.Blocks[1].StartMinute);
        Assert.AreEqual(10, revised.Blocks[1].Minutes);
        CollectionAssert.AreEqual(new[] { "复习公式", "错过的听力" }, revised.Unscheduled);
        var noTime = StudyPlanCompression.Apply(basis, new(RemainingMinutes: 0), 1170, [active]);
        CollectionAssert.AreEqual(new[] { active }, noTime.Blocks);
        CollectionAssert.AreEqual(new[] { "复习公式", "错过的听力", "复盘" }, noTime.Unscheduled);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1150, 1190) }, noTime.Windows);
    }

    [TestMethod]
    public void OnlyOneMinuteRetainsTheFirstLearningTaskBeforeBreaksAndDefersTheRest()
    {
        var basis = new DailyStudyPlan(Date, 0, [new(1140, 1260)],
            [new("b", "休息", 1140, 5, IsBreak: true), new("a", "听力", 1145, 25), new("c", "阅读", 1200, 25)], []);
        var revised = StudyPlanCompression.Apply(basis, new(RemainingMinutes: 1), 1140, []);
        Assert.AreEqual("a", revised.Blocks.Single().Id);
        Assert.AreEqual(1, revised.Blocks.Single().Minutes);
        CollectionAssert.AreEqual(new[] { "阅读" }, revised.Unscheduled);
    }

    [TestMethod]
    public void InvalidConstraintsAndMissingLocksCannotGenerateDrafts()
    {
        var active = new StudyBlock("locked", "听力", 1140, 10) { HasStarted = true };
        var basis = new DailyStudyPlan(Date, 0, [new(1140, 1260)], [active], []);
        foreach (var bad in new StudyTimeChange[] { new(), new(EndMinute: 1600), new(RemainingMinutes: -1),
            new(ReduceMinutes: 0), new(EndMinute: 1200, ReduceMinutes: 10), new(BusyStartMinute: 1200),
            new(BusyStartMinute: 1200, BusyEndMinute: 1199) })
            Assert.ThrowsExactly<InvalidDataException>(() => StudyPlanCompression.Apply(basis, bad, 1140, [active]));
        Assert.ThrowsExactly<InvalidDataException>(() => StudyPlanCompression.Apply(basis, new(RemainingMinutes: 30), 1140, []));
    }
}
