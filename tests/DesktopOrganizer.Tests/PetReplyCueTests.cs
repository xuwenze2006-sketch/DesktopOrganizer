using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetReplyCueTests
{
    private static readonly DailyStudyPlan Empty = DailyStudyPlan.Empty(new(2026, 11, 24));

    [TestMethod]
    [DataRow("listen", "listen")]
    [DataRow("encourage", "encourage")]
    [DataRow("celebrate", "celebrate")]
    [DataRow("think", "think")]
    [DataRow("start_timer", null)]
    public async Task ChatReturnsVisibleTextAndOptionalGestureInOneCall(string candidate, string? expected)
    {
        int requests = 0;
        const string text = "终于理清这一步了。";
        var client = StudyAssistantClientTests.MakeClient(async (message, ct) =>
        {
            requests++;
            using var payload = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            var gesture = payload.RootElement.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("function"))
                .Single(function => function.GetProperty("name").GetString() == "reply_with_gesture");
            var cues = gesture.GetProperty("parameters").GetProperty("properties").GetProperty("cue").GetProperty("enum");
            CollectionAssert.AreEquivalent(new[] { "listen", "encourage", "celebrate", "think" }, cues.EnumerateArray()
                .Select(value => value.GetString()).ToArray());
            return StudyAssistantClientTests.ToolStream("reply_with_gesture", JsonSerializer.Serialize(new { text, cue = candidate }));
        });

        var reply = await client.ConverseAsync([("user", "前面那步我终于弄懂了")], Empty, [], [],
            _ => Assert.Fail("不能把工具参数显示为聊天正文。"), default, includePlanningContext: false);
        Assert.AreEqual(text, reply.Text);
        Assert.AreEqual(expected, reply.Cue);
        Assert.IsNull(reply.Draft);
        Assert.IsFalse(reply.NeedsStudyContext);
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public async Task DraftAndClarificationCarryOptionalGestureWithoutChangingThePlan()
    {
        var planner = StudyAssistantClientTests.MakeClient((_, _) => Task.FromResult(StudyAssistantClientTests.ToolStream(
            "draft_today_plan", """{"windows":[{"startMinute":1140,"endMinute":1200}],"segments":[{"title":"阅读","windowIndex":0,"minutes":25,"isBreak":false}],"unscheduled":[],"cue":"encourage"}""")));
        var reply = await planner.ConverseAsync([("user", "今晚七点到八点读书")], Empty, [], [], _ => Assert.Fail(), default);
        Assert.AreEqual("阅读", reply.Draft!.Blocks.Single().Title);
        Assert.AreEqual("encourage", reply.Cue);
        Assert.IsEmpty(Empty.Blocks);

        var asking = StudyAssistantClientTests.MakeClient((_, _) => Task.FromResult(StudyAssistantClientTests.ToolStream(
            "draft_today_plan", """{"question":"晚饭后有多久？","cue":"think"}""")));
        var question = await Assert.ThrowsAsync<StudyPlanQuestionException>(() => asking.ConverseAsync(
            [("user", "晚饭后想学习")], Empty, [], [], _ => Assert.Fail(), default));
        Assert.AreEqual("晚饭后有多久？", question.Message);
        Assert.AreEqual("think", question.Cue);
    }
}
