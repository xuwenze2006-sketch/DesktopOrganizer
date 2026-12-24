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
    [DataRow("学英语", "今天有多少时间")]
    public async Task Propose_PresentsTheModelsQuestionWhenAnEssentialDetailIsMissing(string input, string prompt)
    {
        var client = MakeClient((_, _) => Task.FromResult(Completion(JsonSerializer.Serialize(new { question = prompt }))));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.ProposeAsync(input, DailyStudyPlan.Empty(Date), [], [], default));
        Assert.AreEqual(prompt, error.Message);
    }

    [TestMethod]
    public async Task Propose_FromNowToEveningUsesTheModelsWindowSubtasksAndEditableAssumption()
    {
        const string input = "现在到晚上，学英语";
        const string assumption = "先按今晚 20:45 结束安排，可以调整。";
        var client = MakeClient(async (message, ct) =>
        {
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            using var context = JsonDocument.Parse(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            var data = context.RootElement;
            Assert.AreEqual(input, data.GetProperty("request").GetString());
            Assert.AreEqual("19:00", data.GetProperty("localTime").GetString());
            Assert.AreEqual(JsonValueKind.Null, data.GetProperty("parsedWindows").ValueKind);
            return Completion(JsonSerializer.Serialize(new
            {
                windows = new[] { new { startMinute = 1140, endMinute = 1245 } },
                blocks = new[] { new { title = "英语听力跟读", startMinute = 1140, minutes = 25, isBreak = false },
                    new { title = "休息", startMinute = 1165, minutes = 5, isBreak = true },
                    new { title = "英语阅读和摘词", startMinute = 1170, minutes = 25, isBreak = false } },
                unscheduled = Array.Empty<string>(), assumption
            }));
        }, hour: 19);
        var draft = await client.ProposeAsync(input, DailyStudyPlan.Empty(Date), [], [], default);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1140, 1245) }, draft.Windows);
        CollectionAssert.AreEqual(new[] { "英语听力跟读", "英语阅读和摘词" }, draft.Blocks.Where(b => !b.IsBreak).Select(b => b.Title).ToArray());
        Assert.IsTrue(draft.Blocks.All(b => b.TaskId is null));
        Assert.AreEqual(assumption, draft.Assumption);
    }

    [TestMethod]
    public async Task Propose_LeavesUnparsedNaturalLanguageForTheModelToClarify()
    {
        const string question = "晚饭大概几点结束？我可以从那时开始排听力。";
        var client = MakeClient(async (message, ct) =>
        {
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            using var context = JsonDocument.Parse(body.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!);
            Assert.AreEqual(JsonValueKind.Null, context.RootElement.GetProperty("parsedWindows").ValueKind);
            return Completion(JsonSerializer.Serialize(new { question }));
        });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => client.ProposeAsync(
            "吃完晚饭才有空，之前要上课，想练听力", DailyStudyPlan.Empty(Date), [], [], default));
        Assert.AreEqual(question, error.Message);
    }

    [TestMethod]
    public async Task Propose_RejectsMalformedClarificationsAndTimeAssumptions()
    {
        foreach (var text in new[] { "  ", "一句话\n另一行", new string('问', 241) })
        {
            var clarification = MakeClient((_, _) => Task.FromResult(Completion(JsonSerializer.Serialize(new { question = text }))));
            var error = await Assert.ThrowsAsync<InvalidOperationException>(() => clarification.ProposeAsync(
                "19:00–20:00", DailyStudyPlan.Empty(Date), [TaskItem], [], default));
            StringAssert.Contains(error.Message, "追问格式");
            var proposal = MakeClient((_, _) => Task.FromResult(Completion(JsonSerializer.Serialize(new
            {
                windows = new[] { new { startMinute = 1140, endMinute = 1200 } },
                blocks = Array.Empty<object>(), unscheduled = new[] { TaskItem.Title }, assumption = text
            }))));
            await Assert.ThrowsAsync<InvalidOperationException>(() => proposal.ProposeAsync(
                "19:00–20:00", DailyStudyPlan.Empty(Date), [TaskItem], [], default));
        }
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
    public async Task ChatUsesTheSelectedVoiceAndKeepsCustomBackgroundInTheChatPayloadOnly()
    {
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-api-key");
        var chosen = new PetPersonality(PetTemperament.Playful, "住在旧书店里，喜欢收集奇怪的书签。");
        settings.SavePersonality(chosen);
        int requests = 0;
        var client = new StudyAssistantClient(settings, new HttpClient(new RecordingHandler(async (message, ct) =>
        {
            requests++;
            using var payload = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            var messages = payload.RootElement.GetProperty("messages");
            var system = messages[0].GetProperty("content").GetString()!;
            Assert.IsFalse(system.Contains(chosen.Description, StringComparison.Ordinal));
            var data = messages[1].GetProperty("content").GetString()!;
            if (payload.RootElement.GetProperty("stream").GetBoolean())
            {
                StringAssert.Contains(system, chosen.ChatStyle);
                using var context = JsonDocument.Parse(data);
                Assert.AreEqual(chosen.Description, context.RootElement.GetProperty("characterBackground").GetString());
                return Response("data: {\"choices\":[{\"delta\":{\"content\":\"好呀\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", "text/event-stream");
            }
            using var planning = JsonDocument.Parse(data);
            Assert.IsFalse(planning.RootElement.TryGetProperty("characterBackground", out _));
            return Completion("""{"question":"今天学什么？"}""");
        })), new TestClock(18));
        Assert.AreEqual("好呀", (await client.ConverseAsync([("user", "讲个书签的故事")], DailyStudyPlan.Empty(Date),
            [], [], _ => { }, default, includePlanningContext: false)).Text);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.ProposeAsync("今晚有空", DailyStudyPlan.Empty(Date), [], [], default));
        Assert.AreEqual(2, requests);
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
        Assert.AreEqual("好呀", (await client.ConverseAsync([("user", "你好")], DailyStudyPlan.Empty(Date),
            [], [], calls.Add, default, includePlanningContext: false)).Text);
        CollectionAssert.AreEqual(new[] { "好", "呀" }, calls);
        var broken = MakeClient((_, _) => Task.FromResult(Response(stream.Split("data: [DONE]")[0], "text/event-stream")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.ConverseAsync([("user", "你好")],
            DailyStudyPlan.Empty(Date), [], [], _ => { }, default, includePlanningContext: false));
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

    [TestMethod]
    public async Task PetConversation_OrdinaryChatStreamsWithoutDisclosingThePlanTasksOrPreferences()
    {
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-api-key");
        settings.AddPreference("private-preference");
        int requests = 0;
        var client = new StudyAssistantClient(settings, new HttpClient(new RecordingHandler(async (message, ct) =>
        {
            requests++;
            string payload = await message.Content!.ReadAsStringAsync(ct);
            using var body = JsonDocument.Parse(payload);
            Assert.AreEqual("request_study_context", OfferedTool(body));
            foreach (string secret in new[] { "private-block", "private-task", "private-preference", "private-question" })
                Assert.IsFalse(payload.Contains(secret, StringComparison.Ordinal));
            return Response("data: {\"choices\":[{\"delta\":{\"content\":\"好呀\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n", "text/event-stream");
        })), new TestClock(19));
        var block = new StudyBlock("b", "private-block", 600, 25);
        var current = new DailyStudyPlan(Date, 1, [new(600, 625)], [block], []);
        var deltas = new List<string>();
        var answer = await client.ConverseAsync([("user", "今天先不排计划，聊聊吧")], current,
            [TaskItem with { Title = "private-task" }], [block], deltas.Add, default,
            clarification: new("private-question", "private-question"), isDraft: true, includePlanningContext: false, appliedPlan: current);
        Assert.AreEqual(new PetAssistantReply("好呀"), answer);
        CollectionAssert.AreEqual(new[] { "好呀" }, deltas);
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public async Task PetConversation_RequestsRealContextForImplicitPlanningOrAReadOnlyQuestion()
    {
        foreach (string request in new[] { "今晚只剩90分钟，你看呢？", "晚上什么时候空着？" })
        {
            var client = MakeClient(async (message, ct) =>
            {
                using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
                var turns = body.RootElement.GetProperty("messages");
                Assert.AreEqual("周五要考英语，听力最弱。", turns[2].GetProperty("content").GetString());
                Assert.AreEqual(request, turns[4].GetProperty("content").GetString());
                return ToolStream(OfferedTool(body), "{}");
            });
            var answer = await client.ConverseAsync([("user", "周五要考英语，听力最弱。"), ("assistant", "今晚还有多少时间？"),
                ("user", request)], DailyStudyPlan.Empty(Date), [], [], _ => Assert.Fail(), default,
                includePlanningContext: false);
            Assert.AreEqual(new PetAssistantReply("", NeedsStudyContext: true), answer);
        }
    }

    [TestMethod]
    [DataRow("十分钟", false)]
    [DataRow("19:00–20:30", true)]
    public async Task PetConversation_ShortAnswerCanSpecifyOneExerciseDurationOrAnExactWindow(string reply, bool exactWindow)
    {
        var client = MakeClient(async (message, ct) =>
        {
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            using var context = JsonDocument.Parse(body.RootElement.GetProperty("messages")[2].GetProperty("content").GetString()!);
            Assert.AreEqual(exactWindow ? JsonValueKind.Array : JsonValueKind.Null, context.RootElement.GetProperty("parsedWindows").ValueKind);
            return ToolStream(OfferedTool(body), """
                {"windows":[{"startMinute":1140,"endMinute":1230}],"blocks":[{"title":"听力","startMinute":1140,"minutes":10,"isBreak":false}],"unscheduled":[]}
                """);
        }, hour: 19);
        var answer = await client.ConverseAsync([("user", "今晚有90分钟"), ("assistant", "听力留多久？"), ("user", reply)],
            DailyStudyPlan.Empty(Date), [], [], _ => { }, default, clarification: new("今晚有90分钟", "听力留多久？"));
        Assert.IsNotNull(answer.Draft);
        CollectionAssert.AreEqual(new[] { new StudyWindow(1140, 1230) }, answer.Draft.Windows);
    }

    [TestMethod]
    public async Task PetConversation_RevisesAnExistingDraftInOneCallAndPreservesLockedWork()
    {
        var locked = new StudyBlock("started", "早间复习", 540, 25) { HasStarted = true };
        var current = new DailyStudyPlan(Date, 6, [new(540, 565), new(1140, 1230)],
            [locked, new("listen", "英语听力", 1140, 25), new("read", "英语阅读", 1165, 30)], []);
        var applied = current with { Blocks = [locked, new("different", "已应用的单词复习", 1140, 15)] };
        const string request = "算了先阅读，给听力再留十分钟";
        int requests = 0;
        var client = MakeClient(async (message, ct) =>
        {
            requests++;
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Assert.AreEqual("draft_today_plan", OfferedTool(body));
            using var context = JsonDocument.Parse(body.RootElement.GetProperty("messages")[2].GetProperty("content").GetString()!);
            var data = context.RootElement;
            Assert.IsTrue(data.GetProperty("isDraft").GetBoolean());
            Assert.AreEqual(request, data.GetProperty("request").GetString());
            Assert.AreEqual("listen", data.GetProperty("current").GetProperty("blocks")[1].GetProperty("id").GetString());
            var original = data.GetProperty("appliedPlan").GetProperty("blocks")[1];
            Assert.AreEqual("已应用的单词复习", original.GetProperty("title").GetString());
            Assert.AreEqual(15, original.GetProperty("minutes").GetInt32());
            Assert.IsFalse(original.TryGetProperty("taskId", out _));
            Assert.AreEqual(JsonValueKind.Null, data.GetProperty("parsedWindows").ValueKind);
            return ToolStream(OfferedTool(body), """
                {"windows":[{"startMinute":1140,"endMinute":1230}],"segments":[{"id":"read","title":"英语阅读","windowIndex":0,"minutes":30,"isBreak":false},{"id":"listen","title":"英语听力","windowIndex":0,"minutes":10,"isBreak":false}],"unscheduled":[]}
                """);
        }, hour: 19);
        var reply = await client.ConverseAsync([("user", request)], current, [], [locked],
            _ => Assert.Fail(), default, isDraft: true, appliedPlan: applied);
        Assert.IsNotNull(reply.Draft);
        CollectionAssert.AreEqual(new[] { "started", "read", "listen" }, reply.Draft.Blocks.Select(b => b.Id).ToArray());
        CollectionAssert.AreEqual(current.Windows, reply.Draft.Windows);
        Assert.AreEqual(locked, reply.Draft.Blocks[0]);
        Assert.AreEqual(10, reply.Draft.Blocks[2].Minutes);
        Assert.AreEqual(25, current.Blocks[1].Minutes);
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public async Task PetConversation_SchedulesModelOrderedActivitiesAndKeepsTheFinalTenMinutesForReview()
    {
        var prior = new DailyStudyPlan(Date, 2, [new(1140, 1260)],
            [new("listen", "英语听力", 1140, 50), new("pause", "休息", 1190, 5, true),
             new("read", "英语阅读", 1195, 60), new("rest", "休息", 1255, 5, true)], []);
        int requests = 0;
        var client = MakeClient(async (message, ct) =>
        {
            requests++;
            using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            var function = body.RootElement.GetProperty("tools")[0].GetProperty("function");
            var schema = function.GetProperty("parameters").GetProperty("properties");
            Assert.IsFalse(schema.TryGetProperty("blocks", out _));
            var segment = schema.GetProperty("segments").GetProperty("items");
            CollectionAssert.AreEquivalent(new[] { "title", "windowIndex", "minutes", "isBreak" },
                segment.GetProperty("required").EnumerateArray().Select(p => p.GetString()!).ToArray());
            return ToolStream(OfferedTool(body), """
                {"windows":[{"startMinute":1140,"endMinute":1260}],"segments":[
                  {"id":"read","title":"英语阅读","minutes":60,"windowIndex":0,"isBreak":false,"flexible":true},
                  {"id":"pause","title":"休息","minutes":5,"windowIndex":0,"isBreak":true},
                  {"id":"listen","title":"英语听力","minutes":50,"windowIndex":0,"isBreak":false,"flexible":true},
                  {"title":"复盘","minutes":10,"windowIndex":0,"isBreak":false,"endAtWindowEnd":true}
                ],"unscheduled":[]}
                """);
        }, hour: 19);
        var result = await client.ConverseAsync([("user", "把阅读放在听力之前，最后留十分钟复盘")],
            prior, [], [], _ => Assert.Fail(), default, isDraft: true);
        Assert.IsNotNull(result.Draft);
        var blocks = result.Draft.Blocks;
        CollectionAssert.AreEqual(new[] { "英语阅读", "休息", "英语听力", "复盘" }, blocks.Select(b => b.Title).ToArray());
        Assert.AreEqual(5, blocks[1].Minutes);
        Assert.AreEqual(1250, blocks[^1].StartMinute);
        Assert.AreEqual(10, blocks[^1].Minutes);
        Assert.IsTrue(blocks[0].Minutes + blocks[2].Minutes <= 105);
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public async Task PetConversation_OnlyExecutesTheOfferedToolWithCompleteArguments()
    {
        const string question = "今晚最想完成哪一科？";
        string arguments = JsonSerializer.Serialize(new { question });
        var valid = MakeClient((_, _) => Task.FromResult(ToolStream("draft_today_plan", arguments)));
        var followup = await Assert.ThrowsAsync<StudyPlanQuestionException>(() => valid.ConverseAsync(
            [("user", "今晚有空")], DailyStudyPlan.Empty(Date), [], [], _ => { }, default));
        Assert.AreEqual(question, followup.Message);
        foreach (var stream in new[]
        {
            ToolStream("apply_plan", arguments), ToolStream("draft_today_plan", arguments, index: 1),
            ToolStream("draft_today_plan", arguments, finish: "length"),
            ToolStream("draft_today_plan", """{"blocks":[],"question":"学什么？"}"""),
            ToolStream("draft_today_plan", """{"windows":[{"startMinute":1200,"endMinute":1240}],"blocks":[{"title":"冒用","taskId":"unknown","startMinute":1200,"minutes":15,"isBreak":false}],"unscheduled":[]}""")
        })
        {
            var invalid = MakeClient((_, _) => Task.FromResult(stream));
            await Assert.ThrowsAsync<InvalidOperationException>(() => invalid.ConverseAsync(
                [("user", "今晚有空")], DailyStudyPlan.Empty(Date), [], [], _ => { }, default));
        }
    }

    internal static StudyAssistantClient MakeClient(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply,
        int hour = 1)
    {
        var settings = new StudyAssistantSettings(null);
        settings.SaveConnection("deepseek-flash", "fixture-api-key");
        return new(settings, new HttpClient(new RecordingHandler(reply)), new TestClock(hour));
    }

    private sealed class TestClock(int hour) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 24, hour, 0, 0, TimeSpan.Zero);
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> reply)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => reply(request, ct);
    }

    internal static HttpResponseMessage Completion(string content) => Response(JsonSerializer.Serialize(new
        { choices = new[] { new { message = new { content }, finish_reason = "stop" } } }), "application/json");

    private static string OfferedTool(JsonDocument body) =>
        body.RootElement.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString()!;

    internal static HttpResponseMessage ToolStream(string name, string arguments, int index = 0, string finish = "tool_calls")
    {
        int split = arguments.Length / 2;
        var first = new { index, id = "call_1", type = "function", function = new { name, arguments = arguments[..split] } };
        var last = new { index, function = new { arguments = arguments[split..] } };
        string head = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { tool_calls = new[] { first } } } } });
        string tail = JsonSerializer.Serialize(new { choices = new[] { new { delta = new { tool_calls = new[] { last } }, finish_reason = finish } } });
        return Response($"data: {head}\n\ndata: {tail}\n\ndata: [DONE]\n\n", "text/event-stream");
    }

    private static HttpResponseMessage Response(string body, string mediaType) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, mediaType) };
}
