using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyCompressionToolTests
{
    private static readonly DailyStudyPlan Evening = new(new(2026, 11, 24), 2, [new(1140, 1260)],
        [new("read", "阅读", 1140, 50), new("listen", "听力", 1200, 50)], ["背词"]);

    [TestMethod]
    public async Task AnIndirectRequestUsesTheModelsDeadlineAndTheProgramsOriginalTasks()
    {
        var client = StudyAssistantClientTests.MakeClient(async (request, ct) =>
        {
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.IsTrue(json.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters")
                .GetProperty("properties").TryGetProperty("timeChange", out _));
            var call = new { index = 0, type = "function", function = new
                { name = "draft_today_plan", arguments = """{"timeChange":{"endMinute":1200}}""" } };
            var chunk = JsonSerializer.Serialize(new { choices = new[] { new
                { delta = new { tool_calls = new[] { call } }, finish_reason = "tool_calls" } } });
            return new(HttpStatusCode.OK) { Content = new StringContent($"data: {chunk}\n\ndata: [DONE]\n", Encoding.UTF8, "text/event-stream") };
        }, hour: 19);
        var reply = await client.ConverseAsync([("user", "原来的两科都留着，八点得出门接人，帮我把前面这点工夫用好")],
            Evening, [], [], _ => Assert.Fail(), default, isDraft: true);
        var plan = reply.Draft!;
        CollectionAssert.AreEqual(new[] { "read", "listen" }, plan.Blocks.Select(b => b.Id).ToArray());
        Assert.IsTrue(plan.Blocks.All(b => b.StartMinute >= 1140 && b.StartMinute + b.Minutes <= 1200));
        StringAssert.Contains(reply.Text, plan.Blocks.Sum(b => b.Minutes).ToString());
        StringAssert.Contains(reply.Text, "待安排");
    }

    [TestMethod]
    [DataRow("""{"timeChange":{"endMinute":1230},"question":"行吗？"}""")]
    [DataRow("""{"timeChange":{"endMinute":1230},"unscheduled":[]}""")]
    [DataRow("""{"timeChange":{"endMinute":1230,"remainingMinutes":60}}""")]
    [DataRow("""{"timeChange":{"busyStartMinute":1230}}""")]
    [DataRow("""{"timeChange":{"reduceMinutes":-1}}""")]
    [DataRow("""{"timeChange":{"endMinute":1441}}""")]
    public async Task InvalidOrMixedContractsCannotReplaceTheExistingPlan(string payload)
    {
        var client = Reply(payload);
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync("我有事，帮我挤一挤", Evening, [], [], default));
        Assert.AreEqual(50, Evening.Blocks[0].Minutes);
    }

    [TestMethod]
    public async Task ARelativeChangeNeedsTodaysBaseAndCannotOverrideAnExplicitBudget()
    {
        var client = Reply("""{"timeChange":{"reduceMinutes":30}}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync("现在只有半小时", Evening, [], [], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync("少半小时", DailyStudyPlan.Empty(Evening.Date), [], [], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync("少半小时", Evening with { Date = Evening.Date.AddDays(-1) }, [], [], default));
    }

    [TestMethod]
    [DataRow("今晚只能到八点半，先做听力")]
    [DataRow("先做听力，今晚只能到八点半")]
    [DataRow("今晚八点半要出门，听力优先")]
    public async Task ReorderingWithANewDeadlineValidatesBothInstructions(string request)
    {
        const string valid = """{"windows":[{"startMinute":1140,"endMinute":1230}],"segments":[{"title":"听力","minutes":40,"windowIndex":0,"isBreak":false},{"title":"阅读","minutes":40,"windowIndex":0,"isBreak":false}],"unscheduled":["背词"]}""";
        var accepted = await Reply(valid).ProposeAsync(request, Evening, [], [], default);
        Assert.AreEqual("听力", accepted.Blocks[0].Title);
        Assert.AreEqual(1230, accepted.Windows.Single().EndMinute);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reply(valid.Replace("1230", "1260")).ProposeAsync(request, Evening, [], [], default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reply("""{"timeChange":{"endMinute":1230}}""").ProposeAsync(request, Evening, [], [], default));
    }

    [TestMethod]
    [DataRow("今晚只能到八点半，先做听力")]
    [DataRow("半个钟头后要去接人，让我先练英语")]
    public async Task ShorterFullProposalDefersOmittedWorkAndKeepsAnExistingBacklog(string request)
    {
        const string json = """{"windows":[{"startMinute":1140,"endMinute":1230}],"segments":[{"id":"listen","title":"精听练习","minutes":20,"windowIndex":0,"isBreak":false}],"unscheduled":[]}""";
        var result = await Reply(json).ProposeAsync(request, Evening, [], [], default);
        CollectionAssert.AreEquivalent(new[] { "阅读", "背词" }, result.Unscheduled);

        var removed = await Reply(json).ProposeAsync("今晚只能到八点半，先做听力，再把阅读删掉", Evening, [], [], default);
        CollectionAssert.AreEqual(new[] { "背词" }, removed.Unscheduled);
    }

    [TestMethod]
    public async Task WorkMovedFromTheBacklogIntoTheShorterPlanIsListedOnce()
    {
        const string json = """{"windows":[{"startMinute":1140,"endMinute":1230}],"segments":[{"title":"背词","minutes":20,"windowIndex":0,"isBreak":false}],"unscheduled":["背词"]}""";
        var result = await Reply(json).ProposeAsync("今晚只能到八点半，先做背词", Evening, [], [], default);
        CollectionAssert.AreEquivalent(new[] { "阅读", "听力" }, result.Unscheduled);
    }

    private static StudyAssistantClient Reply(string json) => StudyAssistantClientTests.MakeClient(
        (_, _) => Task.FromResult(StudyAssistantClientTests.Completion(json)), hour: 19);
}
