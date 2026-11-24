using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyPetChatTests
{
    [TestMethod]
    [DataRow("下一项是什么？", "Next")]
    [DataRow("记住我喜欢45分钟一轮", "Remember")]
    [DataRow("今晚只有90分钟，先做物理", "Plan")]
    [DataRow("下午三点到四点，晚上八点到九点半", "Plan")]
    [DataRow("我晚上只能学到八点半了", "Plan")]
    [DataRow("只剩半小时了", "Plan")]
    [DataRow("我觉得学习太难了", "Chat")]
    [DataRow("我只剩一支笔了", "Chat")]
    public void PlainMessagesReachTheirExpectedAction(string text, string expected) =>
        Assert.AreEqual(expected, StudyPetIntent.Classify(text).ToString());

    [STATestMethod]
    public void RememberRequiresExplicitConfirmationAndUnsentMessagesExpireWithWindow()
    {
        using var fixture = new ChatFixture();
        fixture.Send("记住我喜欢45分钟一轮");
        Assert.AreEqual(Visibility.Visible, fixture.Window.PreferenceCard.Visibility);
        Assert.IsEmpty(fixture.Settings.Preferences);
        fixture.Reopen();
        Assert.AreEqual(Visibility.Collapsed, fixture.Window.PreferenceCard.Visibility);
        Assert.AreEqual(1, fixture.Window.Conversation.Children.Count);
        fixture.Send("请记住：午饭后先休息");
        Click(fixture.Window.SavePreferenceButton);
        CollectionAssert.AreEqual(new[] { "午饭后先休息" }, fixture.Settings.Preferences);
        Assert.AreEqual(0, fixture.Handler.Requests.Count);
    }

    [STATestMethod]
    public void NextAndPlanApprovalUseSharedPlanWithoutNetworkOrPrematureTimerStart()
    {
        using var fixture = new ChatFixture();
        var draft = fixture.Study.Current with
        {
            Windows = [new(480, 540)],
            Blocks = [new("physics", "计算物理", 480, 25)]
        };
        fixture.Study.ReplaceDraft(draft);
        Assert.AreEqual(Visibility.Visible, fixture.Window.DraftCard.Visibility);
        Assert.IsNull(fixture.Study.Next);
        Click(fixture.Window.AdoptButton);
        Assert.AreEqual(Visibility.Collapsed, fixture.Window.DraftCard.Visibility);
        fixture.Send("下一项是什么？");
        StringAssert.Contains(fixture.LastBubble, "计算物理");
        Assert.IsNull(fixture.Focus.Active);
        Click(fixture.Window.StartNextButton);
        Assert.AreEqual("计算物理", fixture.Focus.Active!.PlanBlockTitle);
        Assert.AreEqual(0, fixture.Handler.Requests.Count);
    }

    [STATestMethod]
    public void ChatStreamsKeepsHistoryForThisWindowAndOnlyUserIntentTriggersReaction()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Send("你好");
        Assert.AreEqual("保存偏好，开始计时。", fixture.LastBubble);
        CollectionAssert.AreEqual(new[] { "wave" }, fixture.Reactions);
        Assert.IsEmpty(fixture.Settings.Preferences);
        Assert.IsNull(fixture.Focus.Active);
        fixture.Send("继续聊");
        StringAssert.Contains(fixture.Handler.Requests[1], "你好");
        fixture.Reopen();
        fixture.Send("换个话题");
        Assert.IsFalse(fixture.Handler.Requests[2].Contains("你好", StringComparison.Ordinal));
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private sealed class ChatFixture : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        private readonly HttpClient _http;
        private readonly StudyAssistantClient _client;
        public readonly StudyAssistantSettings Settings = new(null);
        public readonly FakeHandler Handler = new();
        public readonly List<string> Reactions = [];
        public FocusWorkspaceController Focus { get; }
        public StudyDayCoordinator Study { get; }
        public StudyPetChatWindow Window { get; private set; }
        public string LastBubble => ((TextBlock)((Border)Window.Conversation.Children[Window.Conversation.Children.Count - 1]).Child).Text;

        public ChatFixture()
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            var clock = new ManualFocusTimeProvider();
            _http = new HttpClient(Handler);
            _client = new(Settings, _http, clock);
            Focus = new(new FocusCountdown(clock), new MemoryFocusWorkspaceStore(), clock);
            Wait(Focus.InitializeAsync());
            Study = new(Focus, new DailyStudyPlanStore(null), _client, Settings, clock);
            Window = MakeWindow();
        }

        private StudyPetChatWindow MakeWindow() => new(Study, _client, Settings, () => { }, Reactions.Add);
        public void Reopen() { Window.Close(); Window = MakeWindow(); }
        public void Send(string input)
        {
            Window.MessageBoxInput.Text = input;
            Wait(Window.SubmitAsync());
        }

        private static void Wait(Task task)
        {
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(10))
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(1);
            }
            Assert.IsTrue(task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            Window.Close();
            Focus.Shutdown();
            Wait(Focus.FlushAsync());
            _http.Dispose();
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Requests.Add(string.Join("\n", payload.RootElement.GetProperty("messages").EnumerateArray()
                .Select(message => message.GetProperty("content").GetString())));
            var stream = "data: {\"choices\":[{\"delta\":{\"content\":\"保存偏好，\"}}]}\n\n" +
                         "data: {\"choices\":[{\"delta\":{\"content\":\"开始计时。\"},\"finish_reason\":\"stop\"}]}\n\n" +
                         "data: [DONE]\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(stream, Encoding.UTF8, "text/event-stream")
            };
        }
    }
}
