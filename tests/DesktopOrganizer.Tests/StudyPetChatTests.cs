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
    [DataRow("我迟到了怎么办？", "Next")]
    [DataRow("我迟到了，现在学什么？", "Next")]
    [DataRow("来晚了，接下来做什么？", "Next")]
    [DataRow("我迟到了，帮我重排学习计划", "Plan")]
    [DataRow("我迟到了，你觉得怎么跟老师解释？", "Chat")]
    [DataRow("还剩几分钟？", "Remaining")]
    [DataRow("上课迟到了怎么跟老师说？", "Chat")]
    [DataRow("记住我喜欢45分钟一轮", "Remember")]
    [DataRow("今晚只有90分钟，先做物理", "Plan")]
    [DataRow("下午三点到四点，晚上八点到九点半", "Plan")]
    [DataRow("我晚上只能学到八点半了", "Plan")]
    [DataRow("只剩半小时了", "Plan")]
    [DataRow("现在到晚上，学英语", "Plan")]
    [DataRow("请记住：现在到晚上，学英语", "Remember")]
    [DataRow("你觉得我晚上学英语怎么样？", "Chat")]
    [DataRow("我现在到晚上都在上课", "Chat")]
    [DataRow("我觉得学习太难了", "Chat")]
    [DataRow("我只剩一支笔了", "Chat")]
    public void PlainMessagesReachTheirExpectedAction(string text, string expected) =>
        Assert.AreEqual(expected, StudyPetIntent.Classify(text).ToString());

    [STATestMethod]
    public void PlainEveningStudyRequestShowsTheSharedDraftWithoutStartingFocus()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Send("现在到晚上，学英语");
        Assert.IsNotNull(fixture.Study.Draft);
        Assert.AreEqual(Visibility.Visible, fixture.Window.DraftCard.Visibility);
        StringAssert.Contains(fixture.Window.DraftText.Text, "英语听力");
        StringAssert.Contains(fixture.Window.DraftText.Text, "先按今晚 20:45 结束");
        Assert.IsNull(fixture.Study.Next);
        Assert.IsNull(fixture.Focus.Active);
        Assert.HasCount(1, fixture.Handler.Requests);
        Assert.AreEqual(1, fixture.Handler.PlanRequests);
    }

    [STATestMethod]
    public void ImplicitRequestAndRevisionCanBeReviewedAndAppliedInsideTheBubble()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        var chat = fixture.Window;
        chat.SetBubbleMode(true);
        fixture.Handler.RequestStudyContext = true;
        fixture.Send("明早英语小测，吃晚饭前想把听力捡起来");
        StringAssert.Contains(chat.DraftText.Text, "08:00–08:25  英语听力");
        Assert.IsFalse(chat.CompactScroll.IsAncestorOf(chat.AdoptButton));
        Assert.AreEqual("应用计划", chat.AdoptButton.Content);
        Assert.IsEmpty(fixture.Study.Current.Blocks);

        fixture.Handler.PlanReplies.Enqueue("""{"windows":[{"startMinute":480,"endMinute":540}],"blocks":[{"title":"英语阅读","startMinute":485,"minutes":20,"isBreak":false},{"title":"听力收尾","startMinute":510,"minutes":10,"isBreak":false}],"unscheduled":[]}""");
        fixture.Send("先读一篇，耳朵留到最后十分钟");
        StringAssert.Contains(chat.DraftText.Text, "08:05–08:25  英语阅读");
        StringAssert.Contains(chat.DraftText.Text, "08:30–08:40  听力收尾");
        StringAssert.Contains(chat.DraftText.Text, "本次移出：08:00 英语听力");
        Assert.HasCount(3, fixture.Handler.Requests);
        Assert.IsEmpty(fixture.Study.Current.Blocks);
        Click(chat.AdoptButton);
        CollectionAssert.AreEqual(new[] { "英语阅读", "听力收尾" }, fixture.Study.Current.Blocks.Select(block => block.Title).ToArray());
        Assert.IsNull(fixture.Study.Draft);
        Assert.IsNull(fixture.Focus.Active);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LosingTimeInTheBubbleCompressesTheCurrentDraftBeforeExplicitAdoption(bool configured)
    {
        using var fixture = new ChatFixture();
        if (configured) fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Clock.Advance(TimeSpan.FromHours(11.5)); // local 19:30
        var initial = fixture.Study.Current with
        {
            Windows = [new(1170, 1260)],
            Blocks = [new("listen", "听力", 1170, 40), new("read", "阅读", 1210, 50)]
        };
        fixture.Study.ReplaceDraft(initial);
        fixture.Study.Adopt();
        fixture.Window.SetBubbleMode(true);
        fixture.Send("今晚只能学到八点半");
        var first = fixture.Study.Draft!;
        Assert.IsNotNull(first);
        Assert.AreEqual(1230, first.Windows.Max(w => w.EndMinute));
        CollectionAssert.AreEqual(new[] { "listen", "read" }, first.Blocks.Select(b => b.Id).ToArray());
        StringAssert.Contains(fixture.Window.DraftText.Text, "20:30");
        Assert.AreEqual(1260, fixture.Study.Current.Windows.Single().EndMinute);
        fixture.Send("临时少半小时");
        var second = fixture.Study.Draft!;
        Assert.IsNotNull(second);
        Assert.AreEqual(1200, second.Windows.Max(w => w.EndMinute));
        Assert.AreEqual(Visibility.Visible, fixture.Window.DraftCard.Visibility);
        Assert.AreEqual(1260, fixture.Study.Current.Windows.Single().EndMinute);
        Click(fixture.Window.AdoptButton);
        Assert.AreEqual(1200, fixture.Study.Current.Windows.Single().EndMinute);
        Assert.IsNull(fixture.Study.Draft);
        Assert.IsNull(fixture.Focus.Active);
        Assert.IsEmpty(fixture.Handler.Requests);
    }

    [STATestMethod]
    public void CompactPlanningEntryKeepsTheNextShortMessageInPlanningContext()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Window.SetBubbleMode(true);
        Click(fixture.Window.CompactPlanButton);
        Assert.IsEmpty(fixture.Handler.Requests);
        StringAssert.Contains(fixture.Window.CompactReply.Text, "几点有空");
        fixture.Send("听力，午饭前弄完");
        Assert.AreEqual(1, fixture.Handler.PlanRequests);
        Assert.HasCount(1, fixture.Handler.Requests);
        Assert.IsNotNull(fixture.Study.Draft);
    }

    [STATestMethod]
    public void AnAvailabilityQuestionCanReadTodaysPlanWithoutProposingAnyEdits()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Study.ReplaceDraft(fixture.Study.Current with
        {
            Windows = [new(480, 600)], Blocks = [new("reading", "private-reading", 480, 45)]
        });
        fixture.Study.Adopt();
        fixture.Handler.RequestStudyContext = true;
        fixture.Handler.ReplyToPlanWithText = true;
        fixture.Send("晚饭前还塞得下半小时吗？");
        Assert.HasCount(2, fixture.Handler.Requests);
        Assert.DoesNotContain("private-reading", fixture.Handler.Requests[0]);
        StringAssert.Contains(fixture.Handler.Requests[1], "private-reading");
        Assert.IsNull(fixture.Study.Draft);
        Assert.AreEqual("reading", fixture.Study.Current.Blocks.Single().Id);
        Assert.IsNull(fixture.Focus.Active);
    }

    [STATestMethod]
    public void TheReplyToAPlannerQuestionContinuesOnlyWithinTheAskingChat()
    {
        using var fixture = new ChatFixture();
        var spoken = new List<string>();
        fixture.Window.Replied += spoken.Add;
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Handler.PlanReplies.Enqueue("""{"question":"几点吃完晚饭？"}""");
        fixture.Send("帮我安排晚饭后的英语");
        var question = fixture.LastBubble;
        StringAssert.Contains(question, "几点吃完晚饭");
        Assert.AreEqual(question, spoken.Single());
        Assert.AreEqual("", fixture.Window.MessageBoxInput.Text);
        fixture.Send("七点半左右");
        Assert.IsNotNull(fixture.Study.Draft);
        CollectionAssert.AreEqual(new[] { question, fixture.LastBubble }, spoken);
        Assert.AreEqual(2, fixture.Handler.PlanRequests);
        fixture.Send("你好");
        Assert.AreEqual(2, fixture.Handler.PlanRequests);
        fixture.Handler.PlanReplies.Enqueue("""{"question":"今天几点有空？"}""");
        fixture.Send("帮我排英语");
        fixture.Reopen();
        fixture.Send("你好");
        Assert.AreEqual(3, fixture.Handler.PlanRequests);
        Assert.AreEqual("保存偏好，开始计时。", fixture.LastBubble);

        fixture.Handler.PlanReplies.Enqueue("""{"question":"今天几点有空？"}""");
        fixture.Send("帮我排听力");
        fixture.Send("取消追问");
        Assert.IsNull(fixture.Study.PendingQuestion);
        Assert.IsNotNull(fixture.Study.Draft);
        Assert.AreEqual(4, fixture.Handler.PlanRequests);
    }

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
    public void LateQuestionInTheBubbleUsesTheCurrentSlotAndOnlyItsRemainingTime()
    {
        using var fixture = new ChatFixture();
        var missed = new StudyBlock("old", "听写", 450, 15);
        var current = new StudyBlock("current", "英语跟读", 470, 25);
        fixture.Study.ReplaceDraft(fixture.Study.Current with
        {
            Windows = [new(450, 495)],
            Blocks = [missed, current]
        });
        fixture.Study.Adopt();
        fixture.Window.SetBubbleMode(true);
        fixture.Send("我迟到了，现在学什么？");
        StringAssert.Contains(fixture.LastBubble, "英语跟读");
        StringAssert.Contains(fixture.LastBubble, "15 分钟");
        Assert.AreEqual(fixture.LastBubble, fixture.Window.CompactReply.Text);
        Assert.IsNull(fixture.Focus.Active);
        fixture.Window.SetBubbleMode(false);
        Click(fixture.Window.StartNextButton);
        Assert.AreEqual(current.Id, fixture.Focus.Active?.PlanBlockId);
        Assert.AreEqual(15, fixture.Focus.Active?.PlannedMinutes);
        Assert.IsFalse(fixture.Study.Current.Blocks.Single(b => b.Id == missed.Id).HasStarted);
        Assert.IsEmpty(fixture.Handler.Requests);
    }

    [STATestMethod]
    public void NoRemainingSlotIsReportedWithoutOfferingAnExpiredStart()
    {
        using var fixture = new ChatFixture();
        fixture.Study.ReplaceDraft(fixture.Study.Current with
        {
            Windows = [new(450, 475)],
            Blocks = [new("old", "听写", 450, 25)]
        });
        fixture.Study.Adopt();
        fixture.Send("下一项是什么？");
        StringAssert.Contains(fixture.LastBubble, "今日计划");
        Assert.AreEqual(Visibility.Collapsed, fixture.Window.StartNextButton.Visibility);
        Assert.IsNull(fixture.Focus.Active);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RemainingTimeUsesTheLiveTimerAndKeepsPausedTimeFixed(bool isBreak)
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        var first = new StudyBlock("active", "听力练习", 480, 10, isBreak);
        var future = new StudyBlock("future", "下一段阅读", 490, 15);
        fixture.Study.ReplaceDraft(fixture.Study.Current with
        {
            Windows = [new(480, 505)], Blocks = [first, future]
        });
        fixture.Study.Adopt();
        Assert.IsTrue(fixture.Study.StartRecommended(fixture.Study.Recommendation));
        fixture.Clock.Advance(TimeSpan.FromSeconds(74));
        fixture.Send("抽休息签");
        fixture.Send("还剩几分钟？");
        StringAssert.Contains(fixture.LastBubble, isBreak ? "休息" : first.Title);
        StringAssert.Contains(fixture.LastBubble, "8 分 46 秒");
        Assert.IsFalse(fixture.LastBubble.Contains(future.Title, StringComparison.Ordinal));
        Assert.AreEqual(FocusCountdownState.Running, fixture.Focus.Countdown.State);
        fixture.Focus.PauseOrResume();
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        fixture.Send("还剩多久？");
        StringAssert.Contains(fixture.LastBubble, "已暂停");
        StringAssert.Contains(fixture.LastBubble, "8 分 46 秒");
        Assert.AreEqual(FocusCountdownState.Paused, fixture.Focus.Countdown.State);
        Assert.IsEmpty(fixture.Handler.Requests);
    }

    [STATestMethod]
    public void ChatStreamsOneReplyAndLetsAnExplicitGestureOverrideTheSpeakingMotion()
    {
        using var fixture = new ChatFixture();
        var spoken = new List<string>();
        fixture.Window.Replied += spoken.Add;
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Send("你好");
        Assert.AreEqual("保存偏好，开始计时。", fixture.LastBubble);
        CollectionAssert.AreEqual(new[] { fixture.LastBubble }, spoken);
        CollectionAssert.AreEqual(new[] { "wave" }, fixture.Reactions);
        Assert.IsEmpty(fixture.Settings.Preferences);
        Assert.IsNull(fixture.Focus.Active);
        fixture.Send("继续聊");
        CollectionAssert.AreEqual(new[] { "wave", "reply" }, fixture.Reactions);
        StringAssert.Contains(fixture.Handler.Requests[1], "你好");
        fixture.Reopen();
        fixture.Send("换个话题");
        Assert.IsFalse(fixture.Handler.Requests[2].Contains("你好", StringComparison.Ordinal));
    }

    [STATestMethod]
    public void SpeechMirrorsAnOfflineAnswerAndKeepsPreferencesAndErrorsInsideChat()
    {
        using var fixture = new ChatFixture();
        var spoken = new List<string>();
        fixture.Window.Replied += spoken.Add;
        fixture.Send("下一项是什么？");
        var offlineAnswer = fixture.LastBubble;
        StringAssert.Contains(offlineAnswer, "今天还没有");
        fixture.Send("记住我的偏好");
        fixture.Send("读书时怎样记笔记？");
        StringAssert.Contains(fixture.LastBubble, "DeepSeek");
        CollectionAssert.AreEqual(new[] { offlineAnswer }, spoken);
        CollectionAssert.AreEqual(new[] { "reply" }, fixture.Reactions);
    }

    [STATestMethod]
    [DataRow("你好", "wave")]
    [DataRow("晚安", "rest")]
    [DataRow("鼓励我", "touch")]
    public void OfflineGesturesShowAReplyAndPlayTheRequestedMotion(string input, string expectedMotion)
    {
        using var fixture = new ChatFixture();
        var spoken = new List<string>();
        fixture.Window.Replied += spoken.Add;
        fixture.Send(input);
        Assert.AreNotEqual(input, fixture.LastBubble);
        CollectionAssert.AreEqual(new[] { fixture.LastBubble }, spoken);
        CollectionAssert.AreEqual(new[] { expectedMotion }, fixture.Reactions);
        Assert.IsEmpty(fixture.Handler.Requests);
        Assert.IsNull(fixture.Focus.Active);
    }

    [STATestMethod]
    public void PlayMenuAndTypedMovesShareARoundAcrossChatSizesAndLeaveTheComposerAlone()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        var chat = fixture.Window;
        var spoken = new List<string>();
        chat.Replied += spoken.Add;
        fixture.Send("请记住：早晨先学英语");
        chat.SetBubbleMode(true);
        chat.MessageBoxInput.Text = "还在写的消息";
        ChoosePlay(chat, "猜拳");
        StringAssert.Contains(chat.CompactReply.Text, "石头");
        Assert.AreEqual("还在写的消息", chat.MessageBoxInput.Text);
        Assert.AreEqual(Visibility.Visible, chat.PreferenceCard.Visibility);
        Assert.IsFalse(chat.PlayButton.ContextMenu.Items.OfType<MenuItem>()
            .Any(item => Equals(item.Header, "再来一局") && item.Visibility == Visibility.Visible));
        Click(chat.CloseBubbleButton);
        chat.SetBubbleMode(true);
        chat.SetBubbleMode(false);
        fixture.Send("剪刀");
        StringAssert.Contains(fixture.LastBubble, "你出剪刀");
        ChoosePlay(chat, "再来一局");
        ChoosePlay(chat, "布");
        StringAssert.Contains(fixture.LastBubble, "第 2 局");
        ChoosePlay(chat, "击掌");
        ChoosePlay(chat, "抽休息签");
        StringAssert.Contains(fixture.LastBubble, "签");
        Assert.HasCount(6, spoken);
        Assert.AreEqual(Visibility.Visible, chat.PreferenceCard.Visibility);
        Assert.IsEmpty(fixture.Settings.Preferences);
        Assert.IsEmpty(fixture.Handler.Requests);
        Assert.IsNull(fixture.Focus.Active);

        int settingsOpened = 0;
        chat.PersonalitySettingsRequested += () => settingsOpened++;
        ChoosePlay(chat, "性格设定…");
        Assert.AreEqual(1, settingsOpened);
        fixture.Send("刚才我们各出了什么？");
        StringAssert.Contains(fixture.Handler.Requests.Single(), "你出剪刀");
        fixture.Reopen();
        fixture.Send("布");
        Assert.HasCount(2, fixture.Handler.Requests);
        Assert.IsFalse(fixture.Handler.Requests[1].Contains("你出剪刀", StringComparison.Ordinal));
    }

    [STATestMethod]
    public void PlayDoesNotConsumeAPlannerQuestionAndExplicitStudyActionsStillHavePriority()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Handler.PlanReplies.Enqueue("""{"question":"几点吃完晚饭？"}""");
        fixture.Send("帮我安排晚饭后的英语");
        var question = fixture.Study.PendingQuestion;
        Assert.IsNotNull(question);
        fixture.Send("猜拳");
        fixture.Send("石头");
        Assert.AreEqual(question, fixture.Study.PendingQuestion);
        fixture.Send("七点半左右");
        Assert.IsNotNull(fixture.Study.Draft);
        Assert.AreEqual(2, fixture.Handler.PlanRequests);
        fixture.Window.MessageBoxInput.Text = "击掌";
        ChatFixture.Wait(fixture.Window.SubmitAsync(PetMessageKind.Remember));
        StringAssert.Contains(fixture.Window.PreferenceText.Text, "击掌");
        Assert.HasCount(2, fixture.Handler.Requests);
    }

    [STATestMethod]
    public void OpenChatUsesTheLatestPersonalityForOfflineGesturesAndOnlineConversation()
    {
        var current = PetPersonality.Default;
        using var fixture = new ChatFixture(() => current);
        Assert.AreEqual(current.Greeting(), fixture.LastBubble);
        fixture.Send("鼓励我");
        Assert.AreEqual(current.Encourage(), fixture.LastBubble);
        current = new(PetTemperament.Playful, "Use stars as a metaphor");
        fixture.Send("鼓励我");
        Assert.AreEqual(current.Encourage(), fixture.LastBubble);
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        fixture.Send("你好");
        StringAssert.Contains(fixture.Handler.Requests.Single(), current.Description);
    }

    private static void ChoosePlay(StudyPetChatWindow window, string title)
    {
        var item = window.PlayButton.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, title));
        Assert.AreEqual(Visibility.Visible, item.Visibility, title);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    [STATestMethod]
    public void ClosingChatBeforeTheServiceFinishesPreventsLatePetSpeech()
    {
        using var fixture = new ChatFixture();
        fixture.Settings.SaveConnection("deepseek-flash", "offline-test-key");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Handler.HoldResponse = release.Task;
        var spoken = new List<string>();
        fixture.Window.Replied += spoken.Add;
        fixture.Window.MessageBoxInput.Text = "你好";
        var pending = fixture.Window.SubmitAsync();
        Assert.IsFalse(pending.IsCompleted);
        fixture.Reopen();
        release.SetResult();
        ChatFixture.Wait(pending);
        Assert.IsEmpty(spoken);
        Assert.IsEmpty(fixture.Reactions);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    internal sealed class ChatFixture : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        private readonly HttpClient _http;
        private readonly StudyAssistantClient _client;
        public readonly StudyAssistantSettings Settings = new(null);
        public readonly ManualFocusTimeProvider Clock = new();
        public readonly FakeHandler Handler = new();
        public readonly List<string> Reactions = [];
        public FocusWorkspaceController Focus { get; }
        public StudyDayCoordinator Study { get; }
        public StudyPetChatWindow Window { get; private set; }
        public string LastBubble => ((TextBlock)((Border)Window.Conversation.Children[Window.Conversation.Children.Count - 1]).Child).Text;

        private readonly Func<PetPersonality>? _personality;

        public ChatFixture(Func<PetPersonality>? personality = null)
        {
            _personality = personality;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            _http = new HttpClient(Handler);
            _client = new(Settings, _http, Clock);
            Focus = new(new FocusCountdown(Clock), new MemoryFocusWorkspaceStore(), Clock);
            Wait(Focus.InitializeAsync());
            Study = new(Focus, new DailyStudyPlanStore(null), _client, Settings, Clock);
            Window = MakeWindow();
        }

        private StudyPetChatWindow MakeWindow() => new(Study, Settings, () => { }, Reactions.Add, _personality);
        public void Reopen() { Window.Close(); Window = MakeWindow(); }
        public void Send(string input)
        {
            Window.MessageBoxInput.Text = input;
            Wait(Window.SubmitAsync());
        }

        public static void Wait(Task task)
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

    internal sealed class FakeHandler : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public bool RequestStudyContext { get; set; }
        public bool ReplyToPlanWithText { get; set; }
        public Queue<string> PlanReplies { get; } = new();
        public Task? HoldResponse { get; set; }
        public int PlanRequests { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            Requests.Add(string.Join("\n", payload.RootElement.GetProperty("messages").EnumerateArray()
                .Select(message => message.GetProperty("content").GetString())));
            if (HoldResponse is { } hold) await hold;
            string? tool = payload.RootElement.TryGetProperty("tools", out var tools)
                ? tools[0].GetProperty("function").GetProperty("name").GetString() : null;
            if (tool == "request_study_context" && RequestStudyContext)
            {
                RequestStudyContext = false;
                return ToolCall(tool, "{}");
            }
            if ((tool == "draft_today_plan" && !ReplyToPlanWithText) || payload.RootElement.TryGetProperty("response_format", out _))
            {
                PlanRequests++;
                var plan = PlanReplies.TryDequeue(out var reply) ? reply :
                    """{"windows":[{"startMinute":480,"endMinute":1245}],"blocks":[{"title":"英语听力","startMinute":480,"minutes":25,"isBreak":false}],"unscheduled":[],"assumption":"先按今晚 20:45 结束"}""";
                if (tool is not null) return ToolCall(tool, plan);
                var json = System.Text.Json.JsonSerializer.Serialize(new
                {
                    choices = new[] { new { message = new { content = plan }, finish_reason = "stop" } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
            var stream = "data: {\"choices\":[{\"delta\":{\"content\":\"保存偏好，\"}}]}\n\n" +
                         "data: {\"choices\":[{\"delta\":{\"content\":\"开始计时。\"},\"finish_reason\":\"stop\"}]}\n\n" +
                         "data: [DONE]\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(stream, Encoding.UTF8, "text/event-stream")
            };
        }

        private static HttpResponseMessage ToolCall(string name, string arguments)
        {
            var call = new { index = 0, id = "call_1", type = "function", function = new { name, arguments } };
            var chunk = System.Text.Json.JsonSerializer.Serialize(new
            {
                choices = new[] { new { delta = new { tool_calls = new[] { call } }, finish_reason = "tool_calls" } }
            });
            return new(HttpStatusCode.OK) { Content = new StringContent($"data: {chunk}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
        }
    }
}
