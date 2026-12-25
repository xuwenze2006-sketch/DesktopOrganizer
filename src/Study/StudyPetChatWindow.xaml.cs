using System.Net.Http;
using System.Text.RegularExpressions;

namespace DesktopOrganizer;

internal enum PetHighFiveOffer { Wave, WaitForPalm, Unavailable }

public partial class StudyPetChatWindow : Window
{
    private readonly StudyDayCoordinator _study;
    private readonly StudyAssistantSettings _settings;
    private readonly Action _openPlan;
    private readonly Action<string> _react;
    private readonly Func<PetPersonality> _personality;
    private readonly PetPlaySession _play = new();
    private readonly PetGestureSession _gestures = new();
    private readonly PetOfflineConversation _offline = new();
    private readonly List<(string Role, string Content)> _history = [];
    private CancellationTokenSource? _request;
    private DailyStudyPlan? _displayedDraft;
    private DailyStudyPlan? _conversationDraft;
    private StudyRecommendation? _displayedNext;
    private string? _pendingPreference;
    private string? _awaitedQuestion;
    private bool _askedForPlan;
    private bool _closed;
    private (TextBlock Bubble, PetPersonality Personality)? _highFive;

    internal event Action<string>? Replied;
    internal event Action? PersonalitySettingsRequested;
    internal event Func<PetTemperament, PetHighFiveOffer>? HighFiveRequested;
    internal bool HasHighFiveInvitation => _highFive.HasValue;
    internal Func<DesktopPetWidget?>? GesturePet { get; init; }
    internal void ResetGestures()
    {
        _gestures.Reset();
        _offline.Reset();
    }

    internal StudyPetChatWindow(StudyDayCoordinator study, StudyAssistantSettings settings,
        Action openPlan, Action<string> react, Func<PetPersonality>? personality = null)
    {
        _study = study;
        _settings = settings;
        _openPlan = openPlan;
        _react = react;
        _personality = personality ?? (() => settings.Personality);
        InitializeComponent();
        InitializeBubbleInput();
        InitializeReplyVoice();
        MessageBoxInput.TextChanged += (_, _) => UpdateSendAvailability();
        Activated += (_, _) => { if (IsBubbleMode) CompactPersonaName.Text = _personality().Name; };
        _study.Changed += Study_Changed;
        Loaded += (_, _) => MessageBoxInput.Focus();
        Closed += (_, _) =>
        {
            _closed = true;
            _highFive = null;
            _study.Changed -= Study_Changed;
            _request?.Cancel();
            _history.Clear();
        };
        AddBubble(_personality().Greeting());
        RefreshDay();
    }

    private void RefreshDay()
    {
        try { _study.RefreshDay(); RenderStudy(); }
        catch (Exception ex) when (IsExpected(ex)) { AddBubble(ex.Message); }
    }

    private void Study_Changed()
    {
        if (_closed) return;
        if (Dispatcher.CheckAccess()) RenderStudy();
        else _ = Dispatcher.InvokeAsync(() => { if (!_closed) RenderStudy(); });
    }

    private void RenderStudy()
    {
        RefreshRecommendation();
        if (ReferenceEquals(_study.Draft, _displayedDraft)) return;
        _displayedDraft = _study.Draft;
        DraftCard.Visibility = _displayedDraft is null ? Visibility.Collapsed : Visibility.Visible;
        if (_displayedDraft is { } draft)
        {
            var lines = draft.Blocks.OrderBy(block => block.StartMinute).Select(block =>
                $"{StudyDayCoordinator.Time(block.StartMinute)}–{StudyDayCoordinator.Time(block.StartMinute + block.Minutes)}  {block.Title}" +
                (block.HasStarted ? "（已开始过）" : "")).ToList();
            if (lines.Count == 0) lines.Add("草稿中没有学习或休息时段。");
            var omissions = _study.LastDraftOmissions;
            if (omissions.Count > 0)
                lines.Insert(0, "本次移出：" + string.Join("、", omissions.Take(3)) + (omissions.Count > 3 ? $"等 {omissions.Count} 项" : ""));
            if (draft.Windows.Length > 0)
                lines.Add("可用时间：" + string.Join("、", draft.Windows.Select(window =>
                    $"{StudyDayCoordinator.Time(window.StartMinute)}–{StudyDayCoordinator.Time(window.EndMinute)}")));
            if (draft.Assumption is { } assumption) lines.Add(assumption);
            if (draft.Unscheduled.Length > 0) lines.Add("待安排：" + string.Join("、", draft.Unscheduled));
            if (omissions.Count > 3) lines.Add("全部移出项：" + string.Join("、", omissions));
            DraftText.Text = string.Join(Environment.NewLine, lines);
            var changes = _study.Current.Blocks.Length == 0 ? [] : _study.DescribeChanges(includeAssumption: false);
            DraftChangesText.Text = string.Join(Environment.NewLine, changes);
            DraftChanges.Visibility = changes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            DraftChanges.IsExpanded = false;
            DraftScroll.ScrollToTop();
        }
        CompactPlaceholder.Text = _displayedDraft is null ? "聊聊天，或安排今天的学习…" : "想怎么调整？";
        QueueCompactMeasure();
    }

    internal void RefreshRecommendation()
    {
        var next = _study.Recommendation;
        if (next != _displayedNext)
        {
            _displayedNext = next;
            NextText.Text = next.Block is null ? string.Empty : DescribeRecommendation(next);
            NextText.ToolTip = NextText.Text;
            StartNextButton.Content = next is { Block: not null, IsCurrent: false } ? "提前开始" : StudyRecommendationText.StartLabel(next);
            StartNextButton.Visibility = next is { Block: not null, Minutes: > 0 }
                ? Visibility.Visible : Visibility.Collapsed;
        }
        StartNextButton.IsEnabled = _study.CanStartPlannedBlock && StartNextButton.Visibility == Visibility.Visible;
        StartNextButton.ToolTip = _study.Draft is null ? null : "请先采用或放弃正在编辑的草稿。";
    }

    private string DescribeRecommendation(StudyRecommendation next) =>
        StudyRecommendationText.Guidance(next) ?? (_study.Current.Blocks.Length == 0
            ? "今天还没有安排。直接告诉我什么时候有空、想学什么，就能一起排今日计划。"
            : "今天没有可开始的时段了。告诉我还有多久，我可以帮你调整今日计划。");

    private TextBlock AddBubble(string message, bool mine = false)
    {
        var label = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap };
        var bubble = new Border
        {
            Child = label, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 2, 0, 4),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            CornerRadius = new CornerRadius(9),
            Background = (Brush)FindResource(mine ? "WarmDialogSelectedBrush" : "WarmDialogHeaderBrush")
        };
        System.Windows.Automation.AutomationProperties.SetName(bubble, mine ? "你" : "桌宠");
        Conversation.Children.Add(bubble);
        if (Conversation.Children.Count > 30) Conversation.Children.RemoveAt(0);
        ConversationScroll.ScrollToEnd();
        if (!mine) BindCompactReply(label);
        return label;
    }

    private void ShowReply(string message, TextBlock? placeholder = null, string? reaction = null)
    {
        if (_closed) return;
        if (placeholder is null) AddBubble(message);
        else placeholder.Text = message;
        _react(reaction ?? "reply");
        Replied?.Invoke(message);
    }

    private async void Send_Click(object sender, RoutedEventArgs e) =>
        await SubmitAsync(null);

    private async void MakePlan_Click(object sender, RoutedEventArgs e) =>
        await SubmitAsync(PetMessageKind.Plan);

    private async void Remember_Click(object sender, RoutedEventArgs e) =>
        await SubmitAsync(PetMessageKind.Remember);

    private void OpenPlayMenu_Click(object sender, RoutedEventArgs e)
    {
        PlayButton.ContextMenu.PlacementTarget = PlayButton;
        PlayButton.ContextMenu.IsOpen = true;
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (!_closed && _request is null && sender is MenuItem { Header: string command })
        {
            InterruptReplyVoice();
            TryPlay(command, _personality());
        }
    }

    private void PersonalitySettings_Click(object sender, RoutedEventArgs e)
    {
        PersonalitySettingsRequested?.Invoke();
        if (IsBubbleMode) CompactPersonaName.Text = _personality().Name;
    }

    private void ApplyChatAppearance(bool compact)
    {
        ChatSurface.SetResourceReference(Border.BackgroundProperty, compact ? "PetChatPaper" : "WarmDialogSurfaceBrush");
        PetChatTitle.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        if (compact) CompactPersonaName.Text = _personality().Name;
        PlayButton.SetResourceReference(StyleProperty, compact ? "PetChatPlayTool" : "WarmDialogQuietButtonStyle");
        MessageBoxInput.SetResourceReference(StyleProperty, compact ? "PetChatComposerInput" : "WarmDialogTextBoxStyle");
        SendButton.SetResourceReference(StyleProperty, compact ? "PetChatSendTool" : "WarmDialogPrimaryButtonStyle");
        StopButton.SetResourceReference(StyleProperty, compact ? "PetChatSendTool" : "WarmDialogSecondaryButtonStyle");
        SendButton.ContentTemplate = compact ? (DataTemplate)FindResource("PetChatSendGlyph") : null;
        StopButton.ContentTemplate = compact ? (DataTemplate)FindResource("PetChatStopGlyph") : null;
        UpdateSendAvailability();
    }

    private void UpdateSendAvailability() =>
        SendButton.IsEnabled = !IsBubbleMode || !string.IsNullOrWhiteSpace(MessageBoxInput.Text);

    private bool TryPlay(string command, PetPersonality personality)
    {
        if (!_play.TryPlay(command, personality.Temperament, out var reply)) return false;
        ResetGestures();
        var highFive = reply.OffersHighFive ? HighFiveRequested?.Invoke(personality.Temperament) : null;
        if (highFive == PetHighFiveOffer.Unavailable)
        {
            const string unavailable = "等我在桌面上站稳再碰掌吧。可以先检查桌宠是否显示。";
            AddBubble(command, mine: true);
            AddBubble(unavailable);
            RememberTurn(command, unavailable);
            return true;
        }
        if (highFive == PetHighFiveOffer.WaitForPalm)
        {
            if (_highFive is { } pending)
                BindCompactReply(pending.Bubble);
            else
            {
                string invitation = personality.HighFiveInvitation();
                AddBubble(command, mine: true);
                _highFive = (AddBubble(invitation), personality);
                RememberTurn(command, invitation);
            }
            return true;
        }
        StartRoundItem.Header = _play.CanReplay ? "再来一局" : "猜拳";
        StartRoundItem.Visibility = _play.IsAwaitingMove ? Visibility.Collapsed : Visibility.Visible;
        RockItem.Visibility = ScissorsItem.Visibility = PaperItem.Visibility =
            _play.IsAwaitingMove ? Visibility.Visible : Visibility.Collapsed;
        EndRoundItem.Visibility = _play.IsAwaitingMove || _play.CanReplay ? Visibility.Visible : Visibility.Collapsed;
        AddBubble(command, mine: true);
        RememberTurn(command, reply.Text);
        ShowReply(reply.Text, reaction: reply.Motion);
        return true;
    }

    private bool TryGesture(string input, PetPersonality personality)
    {
        var pet = GesturePet?.Invoke();
        if (!_gestures.TryRespond(input, personality, pet?.CharacterId ?? DesktopPetWidget.CatCharacterId, out var reply))
            return false;

        _offline.Reset();
        AddBubble(input, mine: true);
        if (GesturePet == null)
        {
            RememberTurn(input, reply.Text);
            ShowReply(reply.Text, reaction: reply.Motion);
        }
        else if (pet != null && PetGestureSession.Perform(pet, reply.Motion, _gestures.IsReplay))
        {
            RememberTurn(input, reply.Text);
            AddBubble(reply.Text);
            if (reply.Motion != "stop") Replied?.Invoke(reply.Text);
        }
        else
        {
            ResetGestures();
            AddBubble(pet?.IsHighFiveInProgress == true ? "先碰个掌，再试别的动作吧。"
                : pet?.IsVisible == true ? "等我站稳再试吧。" : "先让桌宠显示在桌面上，再试这个动作吧。");
        }
        return true;
    }

    internal bool FinishHighFive(bool hit)
    {
        if (_closed || _highFive is not { } pending) return false;
        _highFive = null;
        string invitation = pending.Bubble.Text;
        string result = pending.Personality.HighFiveResult(hit);
        pending.Bubble.Text = result;
        int turn = _history.FindLastIndex(message => message.Role == "assistant" && message.Content == invitation);
        if (turn >= 0) _history[turn] = ("assistant", result);
        if (hit) Replied?.Invoke(result);
        return true;
    }

    private void RememberTurn(string input, string answer)
    {
        _history.Add(("user", input));
        _history.Add(("assistant", answer));
        if (_history.Count > 12) _history.RemoveRange(0, _history.Count - 12);
    }

    private async void MessageBoxInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!ShouldSubmit(IsBubbleMode, e.Key, Keyboard.Modifiers, _composing)) return;
        e.Handled = true;
        if (!e.IsRepeat && (!IsBubbleMode || !string.IsNullOrWhiteSpace(MessageBoxInput.Text))) await SubmitAsync(null);
    }

    internal async Task SubmitAsync(PetMessageKind? chosen = null)
    {
        if (_closed || _request is not null) return;
        if (chosen != null) ResetGestures();
        string input = MessageBoxInput.Text.Trim();
        if (input.Length == 0)
        {
            if (chosen == PetMessageKind.Plan) _askedForPlan = true;
            AddBubble(chosen switch
            {
                PetMessageKind.Remember => "想让我记住哪条偏好？把它写在输入框里。",
                PetMessageKind.Plan when (_study.Draft ?? _study.Current).Blocks.Any(b => !b.HasStarted) =>
                    "今天临时有事？可以说“现在只剩半小时”或“今晚只能学到八点半”，也可以告诉我哪一项优先。",
                PetMessageKind.Plan => "今天几点有空？可以写“现在有 90 分钟”，也可以给两段时间。",
                _ => "写下想聊的话，再点发送。"
            });
            MessageBoxInput.Focus();
            return;
        }
        InterruptReplyVoice();
        var personality = _personality();
        if (chosen is null && (TryPlay(input, personality) || TryGesture(input, personality)))
        {
            if (MessageBoxInput.Text.Trim() == input) MessageBoxInput.Clear();
            return;
        }
        AddBubble(input, mine: true);
        SetPreference(null);
        using var request = new CancellationTokenSource();
        _request = request;
        UpdateButtons();
        TextBlock? reply = null;
        bool answeredOffline = false;
        try
        {
            _study.RefreshDay();
            var kind = chosen ?? StudyPetIntent.Classify(input);
            bool answering = chosen is null && kind == PetMessageKind.Chat && _awaitedQuestion is not null &&
                _awaitedQuestion == _study.PendingQuestion;
            if (answering && input == "取消追问")
            {
                _study.CancelQuestion();
                _awaitedQuestion = null;
                _askedForPlan = false;
                ShowReply("好，继续聊天。");
                MessageBoxInput.Clear();
                return;
            }
            if (answering || (_askedForPlan && chosen is null && kind == PetMessageKind.Chat)) kind = PetMessageKind.Plan;
            if (kind == PetMessageKind.Remember)
            {
                var preference = StudyPetIntent.PreferenceText(input);
                if (string.IsNullOrWhiteSpace(preference) || preference.Length > StudyAssistantSettings.MaxPreferenceLength ||
                    preference.Any(char.IsControl))
                    throw new ArgumentException($"请写一行要记住的偏好，最多 {StudyAssistantSettings.MaxPreferenceLength} 字。");
                SetPreference(preference);
            }
            else if (kind == PetMessageKind.Remaining && _study.CurrentTimer is { } timer)
            {
                string activity = timer.IsBreak ? "本次休息" : timer.Title is { } title ? $"专注「{title}」" : "本轮专注";
                int seconds = (int)Math.Ceiling(timer.Remaining.TotalSeconds);
                string time = seconds < 60 ? $"{seconds} 秒" : seconds % 60 == 0
                    ? $"{seconds / 60} 分钟" : $"{seconds / 60} 分 {seconds % 60} 秒";
                ShowReply(seconds == 0 ? $"{activity}的时间到了。" :
                    $"{activity}{(timer.IsPaused ? "已暂停" : "进行中")}，还剩 {time}。");
            }
            else if (kind is PetMessageKind.Next or PetMessageKind.Remaining)
            {
                RenderStudy();
                ShowReply(DescribeRecommendation(_study.Recommendation));
            }
            else if (_settings.IsConfigured || kind == PetMessageKind.Plan || _study.CanCompressSchedule(input))
            {
                var reaction = StudyPetIntent.Reaction(input);
                bool editing = _conversationDraft is not null && ReferenceEquals(_conversationDraft, _study.Draft);
                bool planning = kind == PetMessageKind.Plan || (editing && reaction is null) || StudyPetIntent.AsksAboutOwnPlan(input);
                reply = AddBubble(planning ? "正在看今天的安排…" : "…");
                var turns = _history.Append(("user", input)).ToArray();
                bool hasText = false;
                var result = await _study.ConverseAsync(turns, planning, delta =>
                {
                    void ShowDelta()
                    {
                        if (_closed || request.IsCancellationRequested || !ReferenceEquals(_request, request)) return;
                        reply.Text = hasText ? reply.Text + delta : delta;
                        hasText = true;
                        ConversationScroll.ScrollToEnd();
                    }
                    if (Dispatcher.CheckAccess()) ShowDelta();
                    else _ = Dispatcher.InvokeAsync(ShowDelta);
                }, request.Token, personality);
                request.Token.ThrowIfCancellationRequested();
                if (_closed) return;
                _awaitedQuestion = null;
                _conversationDraft = result.Draft;
                string answer = result.Text;
                if (result.Draft is not null)
                {
                    RenderStudy();
                    if (string.IsNullOrWhiteSpace(answer)) answer = "看看这版时间表。可以接着说怎么改，合适就点「应用计划」。";
                }
                if (string.IsNullOrWhiteSpace(answer)) throw new InvalidDataException("没有收到回复，请重试。");
                RememberTurn(input, answer);
                ShowReply(answer, reply, reaction ?? result.Cue
                    ?? (result.Draft is not null ? "think" : null));
            }
            else
            {
                var answer = _offline.Reply(input, personality) ?? throw new InvalidOperationException(personality.OfflineHelp());
                answeredOffline = true;
                ShowReply(answer.Text, reaction: answer.Motion);
            }
            _askedForPlan = false;
            if (MessageBoxInput.Text.Trim() == input) MessageBoxInput.Clear();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested || _closed)
        {
            if (!_closed) (reply ?? AddBubble("")).Text = "已停止。";
        }
        catch (StudyPlanQuestionException ex)
        {
            if (_closed) return;
            _askedForPlan = false;
            _awaitedQuestion = _study.PendingQuestion;
            string question = ex.Message + "\n可以直接补充，或发送「取消追问」继续聊天。";
            RememberTurn(input, question);
            ShowReply(question, reply, ex.Cue ?? "think");
            if (MessageBoxInput.Text.Trim() == input) MessageBoxInput.Clear();
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (!_closed) (reply ?? AddBubble("")).Text = ex is OperationCanceledException
                ? "等待回复超时，请重试。" : ex.Message;
        }
        finally
        {
            if (!answeredOffline) _offline.Reset();
            _request = null;
            if (!_closed) { UpdateButtons(); ConversationScroll.ScrollToEnd(); }
        }
    }

    private static bool IsExpected(Exception ex) => ex is InvalidOperationException or ArgumentException or
        IOException or InvalidDataException or UnauthorizedAccessException or HttpRequestException or JsonException or OperationCanceledException;

    private void UpdateButtons()
    {
        bool idle = _request is null;
        SendButton.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        PlayButton.IsEnabled = MakePlanButton.IsEnabled = CompactPlanButton.IsEnabled = RememberButton.IsEnabled =
            AdoptButton.IsEnabled = DiscardButton.IsEnabled = idle;
    }

    private void SetPreference(string? value)
    {
        _pendingPreference = value;
        PreferenceText.Text = value is null ? string.Empty : $"保存为长期偏好？\n{value}";
        PreferenceCard.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void SavePreference_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingPreference is not { } preference) return;
        try
        {
            _settings.AddPreference(preference);
            SetPreference(null);
            ShowReply("记住了。你可以在系统设置里查看或删除这条偏好。");
        }
        catch (Exception ex) when (IsExpected(ex)) { AddBubble(ex.Message); }
    }

    private void Adopt_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var shown = _displayedDraft;
            _study.RefreshDay();
            if (shown is null || !ReferenceEquals(shown, _study.Draft))
                throw new InvalidOperationException("草稿已变化，请先查看最新安排。");
            _study.Adopt();
            RenderStudy();
            ShowReply("已应用到今日日程。");
        }
        catch (Exception ex) when (IsExpected(ex)) { AddBubble(ex.Message); }
    }

    private void StartNext_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var shown = _displayedNext;
            _study.RefreshDay();
            if (shown?.Block is not { } block || !_study.StartRecommended(shown, allowEarlyStart: true))
                AddBubble(_study.Error ?? "这一项暂时不能开始，请查看当前计时和今日计划。");
            else AddBubble("已开始 · " + block.Title);
            RenderStudy();
        }
        catch (Exception ex) when (IsExpected(ex)) { AddBubble(ex.Message); }
    }

    private void CancelPreference_Click(object sender, RoutedEventArgs e) => SetPreference(null);
    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        if (_displayedDraft is not null && ReferenceEquals(_displayedDraft, _study.Draft))
        {
            _study.Discard();
            ShowReply("已放弃这版草稿。");
        }
        RenderStudy();
    }
    private void Stop_Click(object sender, RoutedEventArgs e) => _request?.Cancel();
    private void OpenPlan_Click(object sender, RoutedEventArgs e) => _openPlan();
}

internal enum PetMessageKind { Chat, Plan, Next, Remaining, Remember }

internal static class StudyPetIntent
{
    private static readonly string[] RememberPrefixes = ["请帮我记住", "帮我记住", "请记住", "记住", "记一下我的偏好"];
    private static readonly string[] LatePrefixes = ["我迟到了", "迟到了", "我来晚了", "来晚了"];

    internal static PetMessageKind Classify(string input)
    {
        var text = input.Trim().TrimEnd('?', '？', '。', '！', '!');
        if (RememberPrefixes.Any(word => text.StartsWith(word, StringComparison.Ordinal))) return PetMessageKind.Remember;
        var late = LatePrefixes.FirstOrDefault(word => text.StartsWith(word, StringComparison.Ordinal));
        var question = late is null ? text : text[late.Length..].TrimStart('，', ',', '。', '；', ';', ' ', '：', ':');
        if (question is "还剩几分钟" or "还剩多久" or "还有几分钟" or "还有多久" or "这一项还剩多久" or "这轮还剩多久")
            return PetMessageKind.Remaining;
        if ((late is not null && question is ("" or "怎么办")) || question is "下一项" or "下一项是什么" or
            "下一项是什么任务" or "接下来学什么" or "接下来做什么" or "下一个任务是什么" or "现在学什么" or "现在该学什么")
            return PetMessageKind.Next;
        if (new[] { "帮我排", "排个", "重排", "排学习", "排一下", "安排学习", "调整计划", "改一下计划",
                "帮我安排", "只能学到", "改排" }.Any(text.Contains))
            return PetMessageKind.Plan;
        // Route a stated time window and learning goal intact. The planner interprets the end time.
        if (Regex.IsMatch(text, @"^(?:今天)?我?(?:从)?(?:现在|接下来)(?:开始|起)?\s*(?:一直)?(?:到|至)\s*[^，,；;。？！?\s]{1,30}?" +
                @"(?:[，,；;、\s]+我?(?:想|要|打算|先)?|我?(?:想|要|打算|先))\s*(?:学|复习|预习|练|读|背|做|写|刷).+"))
            return PetMessageKind.Plan;
        if (Regex.IsMatch(text, @"(?:现在|今天|今晚|下午|上午|晚上|还有|只剩下?|提前)\s*(?:只有|有|还剩|空出|可用|还能学)?\s*[\d一二两三四五六七八九十半]+\s*(?:个?小时|分钟)|(?:\d{1,2}[:：]\d{2}|[\d一二两三四五六七八九十]+点)(?:半|\d+分)?\s*(?:到|至|[-–—])",
                RegexOptions.CultureInvariant))
            return PetMessageKind.Plan;
        return PetMessageKind.Chat;
    }

    internal static string PreferenceText(string input)
    {
        string text = input.Trim();
        string? prefix = RememberPrefixes.FirstOrDefault(word => text.StartsWith(word, StringComparison.Ordinal));
        return (prefix is null ? text : text[prefix.Length..]).TrimStart('：', ':', '，', ',', ' ').Trim();
    }

    internal static bool AsksAboutOwnPlan(string input) =>
        Regex.IsMatch(input, @"(?:我(?:的|今天的)|今天(?:的|有(?:哪些|什么))|今日)(?:学习)?(?:日程|安排|计划)|(?:日程表|计划表)(?:里|上)|今天(?:都)?(?:要学什么|怎么排的|安排了什么)");

    internal static string? Reaction(string input)
    {
        string text = input.Trim().TrimEnd('。', '！', '!', '？', '?');
        if (text is "你好" or "嗨" or "早上好" or "打个招呼" or "挥挥手") return "wave";
        if (text is "休息一下" or "去休息吧" or "晚安") return "rest";
        return text is "鼓励我" or "给我打气" or "摸摸头" or "夸夸我" ? "touch" : null;
    }

}
