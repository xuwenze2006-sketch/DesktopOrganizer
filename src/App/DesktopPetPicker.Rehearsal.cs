namespace DesktopOrganizer;

public partial class DesktopPetPicker
{
    private readonly PetGestureSession _gestures = new();
    private readonly PetOfflineConversation _offline = new();
    private readonly PetReplyVoice _trialVoice = new();
    private readonly Dictionary<PetTemperament, PetPersonality> _personas = [];
    private (string Character, PetTemperament Temperament)? _lastTrial;
    private bool _composing;
    internal IPetSpeechReader TrialReader { set => _trialVoice.Reader = value; }
    private PetPersonality TrialPersona => RehearsalPersona.SelectedValue is PetTemperament t ? _personas[t] : PetPersonality.Default;

    private void InitializeRehearsal(PetPersonality original, bool voice)
    {
        foreach (var t in Enum.GetValues<PetTemperament>())
        {
            var persona = new PetPersonality(t, original.Description);
            _personas.Add(t, persona);
            RehearsalPersona.Items.Add(new ComboBoxItem { Tag = t, Content = persona.Name });
        }
        RehearsalPersona.SelectedValue = original.Temperament;
        ReadReplies.IsChecked = voice;
        _trialVoice.Changed += error =>
        {
            SampleVoice.Content = _trialVoice.Playing ? "停止" : "试听";
            VoiceNotice.Text = error ?? VoiceHint();
        };
        RehearsalInput.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => _composing = true), true);
        RehearsalInput.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((_, _) => _composing = false), true);
        RehearsalInput.LostKeyboardFocus += (_, _) => _composing = false;
        RehearsalInput.TextChanged += (_, _) => UpdateSend();
        RehearsalInput.PreviewKeyDown += (_, e) =>
        {
            if (!ShouldRehearse(e.Key, Keyboard.Modifiers, _composing)) return;
            e.Handled = true;
            if (!e.IsRepeat) SubmitRehearsal();
        };
        UpdateSend();
        CompositionPanel.IsVisibleChanged += (_, _) => { if (!CompositionPanel.IsVisible) _trialVoice.Stop(); };
    }

    private string VoiceHint() => ReadReplies.IsChecked == true
        ? "本机中文朗读 · 长回复只读开头，可随时停止"
        : "离线试演 · 不联网，不更改日程";

    internal static bool ShouldRehearse(Key key, ModifierKeys modifiers, bool composing) =>
        !composing && key == Key.Enter && modifiers == ModifierKeys.None;

    private void Workshop_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _composing || LibraryFilter.IsDropDownOpen ||
            RehearsalPersona.IsDropDownOpen || PresetsCombo.IsDropDownOpen) return;
        if (CancelStageDrag()) e.Handled = true;
        else if (_trialVoice.Playing) { _trialVoice.Stop(); e.Handled = true; }
        else if (SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0)
        { SearchBox.Clear(); e.Handled = true; }
    }

    private void UpdateRehearsal()
    {
        var trial = (SelectedCharacterId, TrialPersona.Temperament);
        bool duo = SelectedCharacterId == DesktopPetCatalog.SunsetDuoId;
        if (_lastTrial != trial)
        {
            _lastTrial = trial;
            _gestures.Reset();
            _offline.Reset();
            _trialVoice.Stop();
            RepeatAction.IsEnabled = false;
            RehearsalReply.Text = TrialPersona.Greeting();
            NextLineHint.Text = OpeningHint;
            VoiceNotice.Text = VoiceHint();
            GreetAction.Content = SelectedCharacterId == DesktopPetWidget.CatCharacterId ? "眨眼" : "挥手";
            TouchAction.Content = duo ? "相视" : "摸头";
            SwayAction.Visibility = duo ? Visibility.Visible : Visibility.Collapsed;
        }
        StageLabel.Text = DesktopPetCatalog.Find(SelectedCharacterId).Name;
        StageHint.Text = SceneSelected ? "拖动角色 · 滚轮缩放" : "轻点角色互动";
        PreviewStage.ToolTip = SceneSelected ? "轻点互动，拖动调整位置，滚轮缩放，Esc 取消拖动" : "轻点角色互动，开启背景后可拖动和缩放";
    }

    private void Mode_Click(object sender, RoutedEventArgs e)
    {
        CancelStageDrag();
        _trialVoice.Stop();
        UpdateStageMode(false);
        PlacementScroll.ScrollToTop();
    }

    private void UpdateStageMode(bool stacked)
    {
        StageModes.Visibility = stacked ? Visibility.Collapsed : Visibility.Visible;
        bool position = PositionView.IsChecked == true;
        InteractionTools.Visibility = stacked || !position ? Visibility.Visible : Visibility.Collapsed;
        PositionTools.Visibility = stacked || position ? Visibility.Visible : Visibility.Collapsed;
        PositionTools.Margin = new Thickness(0, stacked ? 12 : 0, 0, 0);
        if (!InteractionTools.IsVisible) _trialVoice.Stop();
    }

    private void RehearsalPersona_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _refreshing) return;
        _preview.StopGesture();
        UpdatePreview();
    }

    private void Voice_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready || _refreshing) return;
        _trialVoice.Stop();
        VoiceNotice.Text = VoiceHint();
        UpdatePreview();
    }

    internal bool TryApplyPersonality(StudyAssistantSettings settings)
    {
        if (_initial is null || TrialPersona.Temperament == _initial.Temperament) return true;
        try { settings.SetTemperament(_initial.Temperament, TrialPersona.Temperament); return true; }
        catch (Exception error) when (error is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            DraftStatus.Text = "性格未保存";
            SelectedDescription.Text = error.Message;
            SelectedDescription.ToolTip = error.Message;
            return false;
        }
    }

    private void SampleVoice_Click(object sender, RoutedEventArgs e)
    {
        if (_trialVoice.Playing) _trialVoice.Stop();
        else _trialVoice.Play(_preview, TrialPersona.Greeting());
    }

    private void RehearsalAction_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string action }) RunRehearsal(action);
    }

    private void UpdateSend() => RehearseButton.IsEnabled = !string.IsNullOrWhiteSpace(RehearsalInput.Text);
    private const string OpeningHint = "试试「挥挥手」或「我卡住了」";
    private void Rehearse_Click(object sender, RoutedEventArgs e)
    {
        SubmitRehearsal();
        RehearsalInput.Focus();
    }

    private void SubmitRehearsal()
    {
        string input = RehearsalInput.Text.Trim();
        if (input.Length == 0 || _composing) return;
        if (RunRehearsal(input)) RehearsalInput.Clear();
        else RehearsalInput.SelectAll();
    }

    internal bool RunRehearsal(string input)
    {
        if (!_preview.CanPerformGesture || _stageDrag is not null || _importCancellation is not null) return false;
        _trialVoice.Stop();
        var persona = TrialPersona;
        bool stop = false;
        string text;
        if (_gestures.TryRespond(input, persona, SelectedCharacterId, out var action))
        {
            _offline.Reset();
            if (!PetGestureSession.Perform(_preview, action.Motion, _gestures.IsReplay))
            {
                _gestures.Reset();
                return false;
            }
            text = action.Text;
            stop = action.Motion == "stop";
            RepeatAction.IsEnabled = !stop;
            NextLineHint.Text = action.Motion switch
            {
                "stop" => OpeningHint,
                "rest" => "说「醒醒」叫我回来",
                _ => "接着说「再来一次」或「换一个」"
            };
        }
        else
        {
            RepeatAction.IsEnabled = false;
            if (_offline.Reply(input, persona) is not { } answer)
            {
                NextLineHint.Text = OpeningHint;
                RehearsalReply.Text = input.StartsWith("再") || input.StartsWith("换")
                    ? "先试一个动作，一分钟内可以说「再来一次」。桌面聊天也能这样玩。"
                    : "试试「挥挥手」「醒醒」或「鼓励我」。更多话题可以到桌面气泡里聊。";
                return false;
            }
            text = answer.Text;
            NextLineHint.Text = answer.Motion switch
            {
                "listen" => "可以接着说「我好多了」",
                "celebrate" => "可以接着说「然后呢」",
                "encourage" => "试试「我做出来了」",
                "rest" => "说「醒醒」叫我回来",
                _ => OpeningHint
            };
            if (!PetGestureSession.Perform(_preview, answer.Motion)) _preview.ShowExpression(answer.Motion);
        }
        RehearsalReply.Text = text;
        if (ReadReplies.IsChecked == true && !stop)
            _trialVoice.Play(_preview, text);
        return true;
    }
}
