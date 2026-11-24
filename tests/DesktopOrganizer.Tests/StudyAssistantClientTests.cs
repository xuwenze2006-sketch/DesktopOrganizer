using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyAssistantClientTests
{
    private static readonly DateOnly Date = new(2026, 11, 24);
    private static readonly FocusTaskItem TaskItem = new("t1", "计算物理", false, DateTimeOffset.UnixEpoch);

    [TestMethod]
    [DataRow("今晚有空", "从几点")]
    [DataRow("今晚有 90 分钟", "想学什么")]
    public async Task Propose_AsksForMissingInputsWithoutSendingARequest(string input, string prompt)
    {
        var client = MakeClient((_, _) => throw new AssertFailedException("不完整输入不应请求 API。"));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.ProposeAsync(input, DailyStudyPlan.Empty(Date), [], [], default));
        StringAssert.Contains(error.Message, prompt);
    }

    [TestMethod]
    public async Task Propose_ChecksWindowsTaskReferencesAndImmutableBlocks()
    {
        var done = new StudyBlock("done", "英语", 480, 25, TaskId: "deleted-task") { HasStarted = true };
        var current = new DailyStudyPlan(Date, 4, [new(480, 505)], [done], []);
        var payload = new
        {
            windows = new[] { new { startMinute = 1140, endMinute = 1200 } },
            blocks = new[] { new { title = "计算物理", startMinute = 1140, minutes = 45, isBreak = false, taskId = "t1" } },
            unscheduled = Array.Empty<string>()
        };
        string? sent = null;
        var client = MakeClient(async (message, ct) =>
        {
            Assert.AreEqual("Bearer", message.Headers.Authorization?.Scheme);
            Assert.AreEqual("api.deepseek.com", message.RequestUri?.Host);
            sent = await message.Content!.ReadAsStringAsync(ct);
            return Completion(JsonSerializer.Serialize(payload));
        });
        var plan = await client.ProposeAsync("19:00-20:00 先做物理", current, [TaskItem], [done], default);
        Assert.AreEqual(4L, plan.Revision);
        Assert.AreEqual(done, plan.Blocks[0]);
        Assert.AreEqual("t1", plan.Blocks[1].TaskId);
        Assert.IsFalse(plan.Blocks[1].HasStarted);
        StringAssert.Contains(sent!, "json_object");
        Assert.IsFalse(sent!.Contains("fixture-api-key", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task Propose_MixedBusyAndFreeTimesLeavesInterpretationToTheModel()
    {
        var client = MakeClient(async (message, ct) =>
        {
            using var envelope = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            using var context = JsonDocument.Parse(envelope.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            Assert.AreEqual(JsonValueKind.Null, context.RootElement.GetProperty("parsedWindows").ValueKind);
            return Completion("""{"windows":[{"startMinute":1200,"endMinute":1260}],"blocks":[{"title":"计算物理","startMinute":1200,"minutes":40,"isBreak":false,"taskId":"t1"}],"unscheduled":[]}""");
        });
        var draft = await client.ProposeAsync("19:00–20:00 上课没空，20:00–21:00 有空",
            DailyStudyPlan.Empty(Date), [TaskItem], [], default);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1200, 1260) }, draft.Windows);
    }

    [TestMethod]
    [DataRow("""{"windows":[{"startMinute":1140,"endMinute":1200}],"blocks":[{"id":"held","title":"冒用","startMinute":1140,"minutes":25,"isBreak":false}],"unscheduled":[]}""")]
    [DataRow("""{"windows":[{"startMinute":1140,"endMinute":1200}],"blocks":[{"title":"未知","taskId":"other","startMinute":1140,"minutes":25,"isBreak":false}],"unscheduled":[]}""")]
    [DataRow("""{"windows":[{"startMinute":1140,"endMinute":1200}],"blocks":[{"title":"冒用状态","hasStarted":true,"startMinute":1140,"minutes":25,"isBreak":false}],"unscheduled":[]}""")]
    [DataRow("""{"windows":[{"startMinute":1100,"endMinute":1200}],"blocks":[],"unscheduled":[]}""")]
    [DataRow("""{"windows":[{"startMinute":1140,"endMinute":1200}],"blocks":[{"title":"越界","startMinute":1140,"minutes":100,"isBreak":false}],"unscheduled":[]}""")]
    public async Task Propose_RejectsUntrustedDrafts(string json)
    {
        var held = new StudyBlock("held", "已启动", 480, 25) { HasStarted = true };
        var current = new DailyStudyPlan(Date, 0, [new(480, 505)], [held], []);
        var client = MakeClient((_, _) => Task.FromResult(Completion(json)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.ProposeAsync("19:00-20:00", current, [TaskItem], [held], default));
        Assert.AreEqual(held, current.Blocks.Single());
    }

    [TestMethod]
    public async Task Chat_StreamsOnlyVisibleContentAndRequiresCleanTermination()
    {
        const string stream = """
            : keep alive

            data: {"choices":[{"delta":{"reasoning_content":"hidden"}}]}

            data: {"choices":[{"delta":{"content":"好"}}]}

            data: {"choices":[{"delta":{"content":"呀"},"finish_reason":"stop"}]}

            data: [DONE]
            """;
        var calls = new List<string>();
        var client = MakeClient((_, _) => Task.FromResult(Response(stream, "text/event-stream")));
        Assert.AreEqual("好呀", await client.ChatAsync([("user", "你好")], "", calls.Add, default));
        CollectionAssert.AreEqual(new[] { "好", "呀" }, calls);
        var broken = MakeClient((_, _) => Task.FromResult(Response(stream.Split("data: [DONE]")[0], "text/event-stream")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.ChatAsync([("user", "你好")], "", _ => { }, default));
    }

    [TestMethod]
    public async Task ProviderFailure_HidesResponseAndCancellationStopsTransport()
    {
        var denied = MakeClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
            { Content = new StringContent("fixture-api-key") }));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => denied.TestConnectionAsync(default));
        Assert.IsFalse(error.Message.Contains("fixture-api-key", StringComparison.Ordinal));
        using var cancel = new CancellationTokenSource();
        var waiting = MakeClient(async (_, ct) =>
        {
            cancel.Cancel();
            await Task.Delay(Timeout.Infinite, ct);
            return Completion("never");
        });
        await Assert.ThrowsAsync<OperationCanceledException>(() => waiting.TestConnectionAsync(cancel.Token));
    }

    private static StudyAssistantClient MakeClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
    {
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-api-key");
        return new(settings, new HttpClient(new RecordingHandler(reply)), new TestClock());
    }

    private sealed class TestClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 24, 1, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => reply(request, ct);
    }

    private static HttpResponseMessage Completion(string content) => Response(JsonSerializer.Serialize(new
        { choices = new[] { new { message = new { content }, finish_reason = "stop" } } }), "application/json");

    private static HttpResponseMessage Response(string body, string mediaType) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
}
