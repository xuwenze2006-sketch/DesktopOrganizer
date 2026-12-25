namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly StudyDayCoordinator _studyDay;
    private readonly StudyAssistantSettings _studySettings;
    private readonly StudyAssistantClient _studyClient;
    private StudyPetChatWindow? _studyChat;
    private Rect? _bubbleToolbarBounds;
    private StudyAssistantSettingsWindow? _assistantSettingsWindow;
    private StudyRecommendation? _shownStudyRecommendation;
    private PetPersonality CurrentPetPersonality => _studySettings.Personality;

    private void RenderStudyNext()
    {
        if (_isClosing || _focusTimerDisposed) return;
        RefreshDesktopAgenda();
        if (_studyReminderWindow is not null) RefreshStudyReminder();
        var recommendation = _studyDay.Recommendation;
        _shownStudyRecommendation = recommendation;
        var next = recommendation.Block;
        StudyNextRow.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        if (next is null) return;
        string label = recommendation.IsCurrent ? "当前时段" : "下一项";
        StudyNextText.Text = $"{label}  {StudyDayCoordinator.Time(next.StartMinute)}  {next.Title} · {StudyRecommendationText.StartDuration(recommendation)}";
        StudyNextText.ToolTip = StudyNextText.Text;
        StudyNextButton.ToolTip = _studyDay.Draft is null ? null : "请先采用或放弃正在编辑的草稿。";
        StudyNextButton.IsEnabled = recommendation.Minutes > 0 && _studyDay.CanStartPlannedBlock;
    }

    private void StudyNext_Click(object sender, RoutedEventArgs e)
    {
        var shown = _shownStudyRecommendation;
        if (shown?.Block is null) return;
        try
        {
            if (!_studyDay.StartRecommended(shown, allowEarlyStart: true))
            {
                StatusText.Text = _studyDay.Error ?? (_studyDay.Draft is null
                    ? "当前无法开始，请核对更新后的时段。" : "请先采用或放弃正在编辑的草稿。");
                RenderStudyNext();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        { StatusText.Text = ex.Message; }
    }

    private void StudyRoundStarted(bool isBreak)
    {
        if (!isBreak) _lastFocusMinutes = (int)_focusCountdown.Duration.TotalMinutes;
        ReactToFocusEvent(isBreak ? "rest" : "wave");
        var title = _focusWorkspace.Active?.PlanBlockTitle ?? _focusWorkspace.Active?.TaskTitle;
        int minutes = (int)_focusCountdown.Duration.TotalMinutes;
        ShowPetSpeech(CurrentPetPersonality.RoundStarted(isBreak, minutes, title));
    }

    private void ReactToFocusEvent(string fallback)
    {
        if (DesktopPet.SupportsStudyCompanion && (!_focusCountdown.IsBreak || DesktopPet.IsHighFiveInProgress))
            DesktopPet.SetStudyPose(_focusCountdown.State, _focusCountdown.IsBreak);
        else ReactToStudyEvent(fallback);
    }

    private void ReactToStudyEvent(string action)
    {
        if (_isClosing || _focusTimerDisposed || !DesktopPet.IsVisible || _isDesktopPetDragging) return;
        switch (action)
        {
            case "wave": DesktopPet.Wave(); break;
            case "touch": DesktopPet.ReactToTouch(); break;
            case "rest": DesktopPet.Rest(); break;
            case "reply" when DesktopPet.CharacterId != DesktopPetCatalog.RealtimePartnerId: DesktopPet.Reply(); break;
            case "listen" or "encourage" or "celebrate" or "think": DesktopPet.ShowExpression(action); break;
        }
    }

    private void StudySettings_Click(object sender, RoutedEventArgs e) => OpenStudySettings(false);

    private void PetPersonalitySettings_Click(object sender, RoutedEventArgs e) => OpenStudySettings(true);

    private void OpenStudySettings(bool editPersonality)
    {
        if (_assistantSettingsWindow is { } existing)
        {
            existing.Activate();
            if (editPersonality) existing.FocusPersonality();
            return;
        }
        var dialog = new StudyAssistantSettingsWindow(_studySettings, _studyClient);
        _assistantSettingsWindow = dialog;
        ConfigureModalDialogOwner(dialog);
        if (editPersonality) dialog.FocusPersonality();
        dialog.Closed += (_, _) => _assistantSettingsWindow = null;
        dialog.ShowDialog();
    }

    private void StudyPetChat_Click(object sender, RoutedEventArgs e) => OpenPetChat(bubble: false);

    private void ReplyToPetSpeech() => OpenPetChat(bubble: true, PetSpeech.Message);

    private void OpenPetChat(bool bubble, string? openingText = null)
    {
        if (_isClosing || (bubble && (!DesktopPet.IsVisible || _isDesktopPetDragging))) return;
        _studyDay.RefreshDay();
        var chat = _studyChat ?? CreatePetChat();
        bool reposition = bubble || !chat.IsVisible || chat.IsBubbleMode != bubble;
        chat.SetBubbleMode(bubble, openingText);
        PetSpeech.Dismiss();
        if (reposition)
        {
            if (bubble) PlacePetChatBubble(chat);
            else PlaceFullPetChat(chat);
        }
        PresentPetChat(chat);
    }

    internal Action<StudyPetChatWindow> PresentPetChat { get; set; } = chat =>
    {
        if (!chat.IsVisible) chat.Show();
        if (chat.WindowState == WindowState.Minimized) chat.WindowState = WindowState.Normal;
        chat.Activate();
        chat.MessageBoxInput.Focus();
    };

    private StudyPetChatWindow CreatePetChat()
    {
        var chat = new StudyPetChatWindow(_studyDay, _studySettings,
            () => OpenFocusWorkbench(todayPlan: true), ReactToStudyEvent)
        {
            GesturePet = () => _isClosing || _focusTimerDisposed || _isDesktopPetDragging ? null : DesktopPet
        };
        _studyChat = chat;
        chat.SetReplyVoice(_appLayout.DesktopPet.ReadRepliesAloud);
        if (!_isAttachedToDesktop) chat.Owner = this;
        chat.ExpandRequested += () => OpenPetChat(bubble: false);
        chat.PersonalitySettingsRequested += () => OpenStudySettings(true);
        chat.HighFiveRequested += temperament =>
        {
            if (!DesktopPet.SupportsStudyCompanion) return PetHighFiveOffer.Wave;
            if (_isClosing || _isDesktopPetDragging || !DesktopPet.IsVisible || !DesktopPet.BeginHighFive(temperament))
                return PetHighFiveOffer.Unavailable;
            MakeRoomForPalm();
            return PetHighFiveOffer.WaitForPalm;
        };
        void DismissHighFive() => chat.FinishHighFive(false);
        void MakeRoomForPalm()
        {
            if (!chat.IsBubbleMode && ChatCoversHighFivePalm(chat))
            {
                chat.SetBubbleMode(true);
                PlacePetChatBubble(chat);
            }
        }
        DesktopPet.RealtimePalmPresented += MakeRoomForPalm;
        DesktopPet.HighFiveDismissed += DismissHighFive;
        chat.Replied += text =>
        {
            if (!chat.IsBubbleMode) ShowPetSpeech(text);
        };
        chat.Loaded += (_, _) => { if (chat.IsBubbleMode) PlacePetChatBubble(chat); };
        chat.SizeChanged += (_, _) => { if (chat.IsBubbleMode && chat.IsVisible) PlacePetChatBubble(chat); };
        void ToolbarLayoutChanged(object? sender, EventArgs e)
        {
            if (chat.IsBubbleMode && GetBubbleToolbarBounds() != _bubbleToolbarBounds) PlacePetChatBubble(chat);
        }
        chat.IsVisibleChanged += (_, _) =>
        {
            if (chat.IsVisible) RootGrid.LayoutUpdated += ToolbarLayoutChanged;
            else RootGrid.LayoutUpdated -= ToolbarLayoutChanged;
        };
        chat.Closed += (_, _) =>
        {
            DesktopPet.HighFiveDismissed -= DismissHighFive;
            DesktopPet.RealtimePalmPresented -= MakeRoomForPalm;
            RootGrid.LayoutUpdated -= ToolbarLayoutChanged;
            _studyChat = null;
        };
        return chat;
    }

    private Rect? GetBubbleToolbarBounds()
    {
        FrameworkElement toolbar = ControlPanel.IsVisible ? ControlPanel : ControlPanelRestoreButton;
        if (!toolbar.IsVisible || toolbar.ActualWidth <= 0 || toolbar.ActualHeight <= 0) return null;
        var origin = VisualTreeHelper.GetOffset(toolbar);
        return new Rect(origin.X, origin.Y, toolbar.ActualWidth, toolbar.ActualHeight);
    }

    private bool ChatCoversHighFivePalm(StudyPetChatWindow chat)
    {
        var palm = DesktopPet.HighFivePalmBounds;
        if (PresentationSource.FromVisual(DesktopPet) is HwndSource &&
            PresentationSource.FromVisual(chat) is HwndSource source &&
            NativeMethods.GetWindowScreenBounds(source.Handle) is { } windowPixels)
        {
            // A maximized window on another monitor can leave the pet entirely visible.
            var palmPixels = new Rect(DesktopPet.PointToScreen(palm.TopLeft), DesktopPet.PointToScreen(palm.BottomRight));
            return windowPixels.IntersectsWith(palmPixels);
        }
        if (chat.WindowState == WindowState.Maximized) return true;
        if (!double.IsFinite(chat.Left) || !double.IsFinite(chat.Top)) return false;
        var palmBounds = DesktopPet.TransformToAncestor(RootGrid).TransformBounds(palm);
        palmBounds.Offset(double.IsFinite(Left) ? Left : 0, double.IsFinite(Top) ? Top : 0);
        return new Rect(chat.Left, chat.Top, chat.Width, chat.Height).IntersectsWith(palmBounds);
    }

    private void PlacePetChatBubble(StudyPetChatWindow chat)
    {
        var character = GetPetCharacterOnDesktop(DesktopPet.SpeechAnchorBounds);
        _bubbleToolbarBounds = GetBubbleToolbarBounds();
        PetChatBubblePlacement.Place(chat, this, character, _desktopGeometry.FindMonitorForRect(character), _bubbleToolbarBounds);
    }

    private void PlaceFullPetChat(StudyPetChatWindow chat)
    {
        var character = GetPetCharacterOnDesktop(DesktopPet.CharacterBounds);
        var work = _desktopGeometry.FindMonitorForRect(character).WorkArea;
        double right = work.Right - character.Right;
        double left = character.Left - work.Left;
        double x = right >= chat.Width + 8 || right >= left ? character.Right + 8 : character.Left - chat.Width - 8;
        chat.WindowStartupLocation = WindowStartupLocation.Manual;
        chat.Left = Left + Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - chat.Width));
        chat.Top = Top + Math.Clamp(character.Top, work.Top, Math.Max(work.Top, work.Bottom - chat.Height));
    }

    private void OpenTodayPlanFromPet_Click(object sender, RoutedEventArgs e) => OpenFocusWorkbench(todayPlan: true);
}
