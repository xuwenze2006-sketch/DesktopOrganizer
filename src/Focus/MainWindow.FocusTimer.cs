using System.Globalization;

namespace DesktopOrganizer;

internal sealed record FocusSoundChoice(FocusSoundKind Kind, string Label)
{
    public static IReadOnlyList<FocusSoundChoice> All { get; } =
    [
        new(FocusSoundKind.SoftChime, "柔和钟声"),
        new(FocusSoundKind.ClearBell, "清脆铃音"),
        new(FocusSoundKind.WoodTap, "木质轻敲"),
        new(FocusSoundKind.Arpeggio, "电子音阶"),
        new(FocusSoundKind.System, "系统提示音")
    ];
}

public partial class MainWindow
{
    private readonly FocusCountdown _focusCountdown;
    private readonly DispatcherTimer _focusTimer;
    private readonly Action<FocusSoundKind> _playFocusSound;
    private readonly FocusSoundPlayer? _focusSoundPlayer;
    private bool _focusTimerDisposed;
    private int? _lastFocusMinutes;
    private bool _focusEndConfirmation;
    private bool _isEditingFocusDuration;
    private bool _isChoosingFocusSound;

    private void FocusCountdown_Completed()
    {
        ReactToFocusEvent(_focusCountdown.IsBreak ? "wave" : "touch");
        ShowPetSpeech(CurrentPetPersonality.RoundCompleted(_focusCountdown.IsBreak));
        if (FocusSoundToggle.IsChecked == true) PlayFocusSound(SelectedSound(_focusCountdown.IsBreak));
    }

    private FocusSoundKind SelectedSound(bool isBreak) =>
        (isBreak ? BreakSoundSelector : FocusSoundSelector).SelectedValue is FocusSoundKind kind ? kind : FocusSoundKind.SoftChime;

    private void FocusSoundPreview_Click(object sender, RoutedEventArgs e) =>
        PlayFocusSound(SelectedSound(ReferenceEquals(sender, BreakSoundPreviewButton)));

    private void FocusSoundSelector_DropDownOpened(object? sender, EventArgs e)
    {
        _isChoosingFocusSound = true;
        _controlPanelAutoCollapseTimer.Stop();
    }

    private void FocusSoundSelector_DropDownClosed(object? sender, EventArgs e)
    {
        _isChoosingFocusSound = FocusSoundSelector.IsDropDownOpen || BreakSoundSelector.IsDropDownOpen;
        ScheduleControlPanelAutoCollapse();
    }

    private void PlayFocusSound(FocusSoundKind kind)
    {
        if (_isClosing || _focusTimerDisposed) return;
        try
        {
            _playFocusSound(kind);
            // 系统静音时，调用成功也不代表用户听到了声音。
            FocusSoundHint.Text = "仅本次运行 · 系统音量";
        }
        catch (Exception ex)
        {
            FocusSoundHint.Text = "未能播放，可重试试听";
            _diagnostics.Log($"ERROR operation=focus-sound, type={ex.GetType().Name}, message={ex.Message}");
        }
    }

    private int SelectedFocusMinutes => (int)Math.Round(FocusDurationSlider.Value);

    private void FocusDurationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateFocusDurationSelection();
        QueueFocusPreferencesSave();
    }

    private void UpdateFocusDurationSelection()
    {
        int minutes = SelectedFocusMinutes;
        FocusCustomMinutesText.Text = $"{minutes} 分钟";
        FocusLessButton.IsEnabled = minutes > 1;
        FocusMoreButton.IsEnabled = minutes < 180;
        if (_focusCountdown.State == FocusCountdownState.Idle)
            FocusTimeText.Text = FormatFocusTime(TimeSpan.FromMinutes(minutes));
    }

    private void FocusDurationStep_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed ||
            _focusCountdown.State is FocusCountdownState.Running or FocusCountdownState.Paused) return;
        int delta = ReferenceEquals(sender, FocusLessButton) ? -1 : 1;
        FocusDurationSlider.Value = Math.Clamp(SelectedFocusMinutes + delta, 1, 180);
    }

    private void FocusDurationEdit_Click(object sender, RoutedEventArgs e) => EditFocusDuration();

    private bool CanEditFocusDuration => !_isClosing && !_focusTimerDisposed &&
        _focusCountdown.State == FocusCountdownState.Idle;

    internal void EditFocusDuration(Func<SimpleInputDialog, bool?>? confirm = null)
    {
        if (_isEditingFocusDuration || !CanEditFocusDuration) return;
        _isEditingFocusDuration = true;
        _controlPanelAutoCollapseTimer.Stop();
        try
        {
            SimpleInputDialog dialog = CreateInputDialog("输入专注分钟数（1–180）：",
                SelectedFocusMinutes.ToString(CultureInfo.InvariantCulture));
            dialog.Title = "设置专注时长";
            dialog.ConfigureValidation(text => TryParseFocusMinutes(text, out _), "请输入 1–180 之间的整数分钟。");
            if ((confirm != null ? confirm(dialog) : dialog.ShowDialog()) == true &&
                CanEditFocusDuration && TryParseFocusMinutes(dialog.ResultText, out int minutes))
                FocusDurationSlider.Value = minutes;
        }
        finally
        {
            _isEditingFocusDuration = false;
            if (!_isClosing && !_focusTimerDisposed) ScheduleControlPanelAutoCollapse();
        }
    }

    private static bool TryParseFocusMinutes(string text, out int minutes) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) && minutes is >= 1 and <= 180;

    private void FocusCustomStart_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        StartFocusRound(SelectedFocusMinutes, isBreak: false);
    }

    private void FocusPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || sender is not Button button) return;
        int minutes = ReferenceEquals(button, FocusBreakButton) ? _focusWorkspace.State.RestMinutes :
            ReferenceEquals(button, Focus45Button) ? 45 : 25;
        StartFocusRound(minutes, ReferenceEquals(button, FocusBreakButton));
    }

    private void StartFocusRound(int minutes, bool isBreak)
    {
        if (_focusWorkspace.Start(minutes, isBreak) && !isBreak) _lastFocusMinutes = minutes;
        RefreshFocusCountdown();
    }

    private void FocusNextFocus_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || _focusCountdown.State != FocusCountdownState.Completed) return;
        StartFocusRound(_lastFocusMinutes ?? SelectedFocusMinutes, isBreak: false);
    }

    private void FocusNextBreak_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || _focusCountdown.State != FocusCountdownState.Completed || _focusCountdown.IsBreak) return;
        StartFocusRound(_focusWorkspace.State.RestMinutes, isBreak: true);
    }

    private static string FormatFocusTime(TimeSpan time)
    {
        long seconds = (long)Math.Floor(time.TotalSeconds);
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    private void FocusPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        if (_focusEndConfirmation) _focusEndConfirmation = false;
        else _focusWorkspace.PauseOrResume();
        RefreshFocusCountdown();
    }

    private void FocusQuickPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed ||
            _focusCountdown.State is not (FocusCountdownState.Running or FocusCountdownState.Paused)) return;
        _focusEndConfirmation = false;
        _focusWorkspace.PauseOrResume();
        RefreshFocusCountdown();
    }

    private void FocusSkipBreak_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || _focusWorkspace.IsBusy || _focusEndConfirmation || !_focusCountdown.IsBreak ||
            _focusCountdown.State is not (FocusCountdownState.Running or FocusCountdownState.Paused)) return;
        _focusWorkspace.Reset();
        StartFocusRound(_lastFocusMinutes ?? SelectedFocusMinutes, isBreak: false);
    }

    private void FocusReset_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        bool wasCompleted = _focusCountdown.State == FocusCountdownState.Completed;
        _focusWorkspace.Refresh();
        if ((_focusCountdown.State is FocusCountdownState.Running or FocusCountdownState.Paused) && !_focusEndConfirmation)
            _focusEndConfirmation = true;
        else if (_focusCountdown.State != FocusCountdownState.Idle)
        {
            _focusEndConfirmation = false;
            // 结束本轮时自然完成优先；只有完成页的“另选时长”才清掉完成状态。
            _focusWorkspace.Reset(preserveCompletion: !wasCompleted);
        }
        RefreshFocusCountdown();
    }

    private void FocusStatus_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        ControlPanelTabs.SelectedItem = FocusCommandTab;
        SetCommandsExpanded(true);
        ScheduleControlPanelClamp(DispatcherPriority.ContextIdle);
    }

    private void FocusTimer_Tick(object? sender, EventArgs e) => RefreshFocusCountdown();

    internal void RefreshFocusCountdown()
    {
        if (_isClosing || _focusTimerDisposed) return;
        _focusWorkspace.Refresh();
        RenderFocusCountdown();
    }

    private void RenderFocusCountdown()
    {
        if (_isClosing || _focusTimerDisposed) return;
        FocusCountdownState state = _focusCountdown.State;
        bool active = state is FocusCountdownState.Running or FocusCountdownState.Paused;
        bool completed = state == FocusCountdownState.Completed;
        bool idle = state == FocusCountdownState.Idle;
        bool isBreak = _focusCountdown.IsBreak;
        DesktopPet.SetStudyPose(state, isBreak);
        if (!active) _focusEndConfirmation = false;
        bool confirmEnd = _focusEndConfirmation;
        string kind = isBreak ? "休息" : "专注";
        FocusTimeText.Text = idle ? FormatFocusTime(TimeSpan.FromMinutes(SelectedFocusMinutes)) : _focusCountdown.DisplayTime;
        FocusPhaseText.Text = confirmEnd ? "要结束本轮吗？" : state switch
        {
            FocusCountdownState.Running => $"{kind}中",
            FocusCountdownState.Paused => $"{kind}已暂停",
            FocusCountdownState.Completed => isBreak ? "休息结束" : "本轮已完成",
            _ => "专注一下"
        };
        FocusEndTimeText.Text = _focusCountdown.EndTimeHint;
        FocusEndTimeText.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusRoundsText.Text = $"本次已完成 {_focusCountdown.CompletedFocusRounds} 轮专注";
        long focusedMinutes = (long)Math.Floor(_focusCountdown.FocusedTime.TotalMinutes);
        FocusTotalText.Text = focusedMinutes == 0 && _focusCountdown.FocusedTime > TimeSpan.Zero
            ? "本次已专注不足 1 分钟" : $"本次已专注 {focusedMinutes} 分钟";
        FocusRoundDetails.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        FocusRoundText.Text = $"本轮{kind} {_focusCountdown.Duration.TotalMinutes:0} 分钟";
        FocusElapsedText.Text = $"{(completed ? "已完成" : "已进行")} {FormatFocusTime(_focusCountdown.Duration - _focusCountdown.Remaining)}";
        bool canSkipBreak = active && isBreak && !confirmEnd;
        FocusSkipBreakButton.Visibility = canSkipBreak ? Visibility.Visible : Visibility.Collapsed;
        FocusSkipBreakActions.Visibility = FocusSkipBreakButton.Visibility;
        FocusSkipBreakButton.Content = $"结束休息，专注 {_lastFocusMinutes ?? SelectedFocusMinutes} 分钟";
        FocusActivityHint.Visibility = active && !canSkipBreak ? Visibility.Visible : Visibility.Collapsed;
        FocusActivityHint.Text = confirmEnd
            ? (state == FocusCountdownState.Paused ? "当前已暂停；点“返回本轮”可取消。" : "计时仍在继续；点“返回本轮”可取消。")
            : state == FocusCountdownState.Paused ? "暂停期间不计入专注时长" : "收起或隐藏面板后，计时仍会继续";
        FocusCompletionActions.Visibility = completed ? Visibility.Visible : Visibility.Collapsed;
        FocusNextBreakButton.Visibility = completed && !isBreak ? Visibility.Visible : Visibility.Collapsed;
        FocusNextFocusButton.Content = $"{(isBreak ? "开始专注" : "再专注")} {_lastFocusMinutes ?? SelectedFocusMinutes} 分钟";
        Grid.SetColumn(FocusNextFocusButton, isBreak ? 0 : 1);
        Grid.SetColumnSpan(FocusNextFocusButton, isBreak ? 2 : 1);
        FocusHintText.Text = confirmEnd ? "结束后将无法继续本轮。" : state switch
        {
            FocusCountdownState.Running => isBreak ? "放松一下，看看远处。" : "这一段，只做一件事。",
            FocusCountdownState.Paused => "已暂停，准备好后继续。",
            FocusCountdownState.Completed => isBreak ? "休息好了，开始下一轮。" : "完成一轮，给自己一点休息时间。",
            _ => "选一段时间，给手头的事情一点专注。"
        };
        FocusProgress.Value = 100 * (1 - _focusCountdown.Remaining.TotalSeconds / _focusCountdown.Duration.TotalSeconds);
        FocusPresets.IsEnabled = !active && _focusWorkspace.IsInitialized && !_focusWorkspace.IsBusy;
        FocusCustomControls.IsEnabled = FocusPresets.IsEnabled;
        FocusPresets.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        FocusCustomControls.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        FocusPauseButton.IsEnabled = active;
        FocusPauseButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusPauseButton.Content = confirmEnd ? "返回本轮" : state == FocusCountdownState.Paused ? "继续计时" : "暂停计时";
        FocusPauseButton.ToolTip = confirmEnd ? "取消结束，保留本轮计时状态" : "暂停或继续本轮计时";
        FocusQuickPauseButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusQuickPauseButton.Content = state == FocusCountdownState.Paused ? "继续计时" : "暂停计时";
        FocusQuickPauseButton.ToolTip = $"{(state == FocusCountdownState.Paused ? "继续" : "暂停")}本轮{kind}，无需展开面板";
        FocusResetButton.IsEnabled = state != FocusCountdownState.Idle;
        FocusResetButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        FocusResetButton.Content = completed ? "另选时长" : confirmEnd ? "确认结束" : "结束本轮";
        FocusResetButton.ToolTip = completed ? "返回自定义时长选择，不会开始计时" :
            confirmEnd ? "结束本轮，保留已经投入的专注时长" : "提前结束本轮前先确认";
        // 原结束按钮的位置改为返回；原位重复点击不会直接确认结束。
        Grid.SetColumn(FocusPauseButton, confirmEnd ? 1 : 0);
        Grid.SetColumn(FocusResetButton, confirmEnd ? 0 : 1);
        FocusPauseButton.Margin = new Thickness(confirmEnd ? 4 : 0, 0, 0, 0);
        FocusResetButton.Margin = new Thickness(confirmEnd ? 0 : 4, 0, 0, 0);
        FocusStatusButton.Content = state switch
        {
            FocusCountdownState.Paused => $"已暂停 · {_focusCountdown.DisplayTime}",
            FocusCountdownState.Completed => isBreak ? "✓ 休息结束" : "✓ 专注完成",
            _ => $"{kind} {_focusCountdown.DisplayTime}"
        };
        Visibility visibility = state == FocusCountdownState.Idle ? Visibility.Collapsed : Visibility.Visible;
        FocusStatusBar.Visibility = visibility;
        if (FocusStatusButton.Visibility != visibility)
        {
            FocusStatusButton.Visibility = visibility;
            ScheduleControlPanelClamp(DispatcherPriority.ContextIdle);
        }
        // 隐藏控制条、暂停整理或切换页签不改变计时；仅运行状态需要刷新。
        _focusTimer.IsEnabled = state == FocusCountdownState.Running;
        RenderFocusWorkspace();
    }

    internal void DisposeFocusCountdown()
    {
        if (_focusTimerDisposed) return;
        _focusTimerDisposed = true;
        DisposeFocusWorkspace();
        _focusTimer.Stop();
        _focusCountdown.Completed -= FocusCountdown_Completed;
        _focusTimer.Tick -= FocusTimer_Tick;
        FocusDurationSlider.ValueChanged -= FocusDurationSlider_ValueChanged;
        FocusSoundSelector.IsDropDownOpen = false;
        BreakSoundSelector.IsDropDownOpen = false;
        _focusSoundPlayer?.Dispose();
    }
}
