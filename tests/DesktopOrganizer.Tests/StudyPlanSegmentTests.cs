using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyPlanSegmentTests
{
    private static readonly DateOnly Date = new(2026, 11, 24);

    [TestMethod]
    public async Task TwoHourPlanCanChangeOrderAndLeaveTheLastTenMinutesForReview()
    {
        var window = new StudyWindow(1140, 1260);
        var first = new object[]
        {
            new { title = "听力", minutes = 50, isBreak = false, windowIndex = 0 },
            new { title = "阅读", minutes = 60, isBreak = false, windowIndex = 0 },
            new { title = "复盘", minutes = 10, isBreak = false, windowIndex = 0 }
        };
        int calls = 0;
        var client = StudyAssistantClientTests.MakeClient((_, _) =>
        {
            calls++;
            return Task.FromResult(StudyAssistantClientTests.Completion(JsonSerializer.Serialize(new
            {
                windows = new[] { new { startMinute = window.StartMinute, endMinute = window.EndMinute } },
                segments = calls == 1 ? first : new object[]
                {
                    new { title = "阅读", minutes = 90, flexible = true, isBreak = false, windowIndex = 0 },
                    new { title = "休息", minutes = 5, isBreak = true, windowIndex = 0 },
                    new { title = "听力", minutes = 45, flexible = true, isBreak = false, windowIndex = 0 },
                    new { title = "复盘", minutes = 10, endAtWindowEnd = true, isBreak = false, windowIndex = 0 }
                },
                unscheduled = Array.Empty<string>()
            })));
        });

        var original = await client.ProposeAsync("19:00–21:00 学英语", DailyStudyPlan.Empty(Date), [], [], default);
        var revised = await client.ProposeAsync("先阅读再听力，留最后十分钟复盘", original, [], [], default);

        Assert.AreEqual(2, calls);
        CollectionAssert.AreEqual(new[] { "听力", "阅读", "复盘" }, original.Blocks.Select(b => b.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "阅读", "休息", "听力", "复盘" }, revised.Blocks.Select(b => b.Title).ToArray());
        CollectionAssert.AreEqual(new[] { 70, 5, 35, 10 }, revised.Blocks.Select(b => b.Minutes).ToArray());
        CollectionAssert.AreEqual(new[] { 1140, 1210, 1215, 1250 }, revised.Blocks.Select(b => b.StartMinute).ToArray());
    }

    [TestMethod]
    public async Task SegmentsRespectTheClockLockedBlocksAdjacentWindowsAndExplicitStarts()
    {
        const string json = """
            {"windows":[{"startMinute":1100,"endMinute":1200},{"startMinute":1200,"endMinute":1230}],
             "segments":[{"title":"阅读","minutes":15,"windowIndex":0,"isBreak":false},
                         {"title":"听力","minutes":35,"windowIndex":0,"isBreak":false,"flexible":true},
                         {"title":"默写","minutes":12,"windowIndex":1,"isBreak":false,"atMinute":1210}],
             "unscheduled":[]}
            """;
        var held = new StudyBlock("held", "进行中", 1160, 15) { HasStarted = true };
        var basis = new DailyStudyPlan(Date, 1, [new(1100, 1200)], [held], []);
        var client = StudyAssistantClientTests.MakeClient((_, _) => Task.FromResult(StudyAssistantClientTests.Completion(json)), hour: 19);
        var plan = await client.ProposeAsync("按刚才说的排", basis, [], [held], default);

        CollectionAssert.AreEqual(new[] { 1140, 1160, 1175, 1210 }, plan.Blocks.Select(b => b.StartMinute).ToArray());
        Assert.AreEqual(held, plan.Blocks[1]);
        Assert.AreEqual(25, plan.Blocks[2].Minutes);
    }

    [TestMethod]
    [DataRow("""[{"title":"太长","minutes":11,"isBreak":false,"windowIndex":0}]""")]
    [DataRow("""[{"title":"必须学","minutes":10,"isBreak":false,"windowIndex":0},{"title":"不能丢","minutes":1,"isBreak":false,"windowIndex":0,"flexible":true}]""")]
    [DataRow("""[{"title":"过期","minutes":5,"isBreak":false,"windowIndex":0,"atMinute":1139}]""")]
    [DataRow("""[{"title":"越界","minutes":5,"isBreak":false,"windowIndex":1}]""")]
    [DataRow("""[{"title":"结尾","minutes":4,"isBreak":false,"windowIndex":0,"endAtWindowEnd":true},{"title":"稍后","minutes":4,"isBreak":false,"windowIndex":0}]""")]
    [DataRow("""[{"title":"锚点矛盾","minutes":4,"isBreak":false,"windowIndex":0,"atMinute":1141,"endAtWindowEnd":true}]""")]
    public async Task ImpossibleSegmentsDoNotMoveFixedTimesDropItemsOrExtendWindows(string segments)
    {
        string json = $$"""{"windows":[{"startMinute":1130,"endMinute":1150}],"segments":{{segments}},"unscheduled":[]}""";
        int calls = 0;
        var client = StudyAssistantClientTests.MakeClient((_, _) =>
        {
            calls++;
            return Task.FromResult(StudyAssistantClientTests.Completion(json));
        }, hour: 19);
        var initial = DailyStudyPlan.Empty(Date);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync("能排得下吗", initial, [], [], default));
        Assert.AreEqual(1, calls);
        Assert.IsEmpty(initial.Blocks);
    }
}
