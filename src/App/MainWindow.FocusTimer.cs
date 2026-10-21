namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly FocusCountdown _focusCountdown;
    private readonly DispatcherTimer _focusTimer;
    private bool _focusTimerDisposed;
    private int? _lastFocusMinutes;

    private int SelectedFocusMinutes => (int)Math.Round(FocusDurationSlider.Value);

    private void FocusDurationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateFocusDurationSelection();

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

    private void FocusCustomStart_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        StartFocusRound(SelectedFocusMinutes, isBreak: false);
    }

    private void FocusPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || sender is not Button button) return;
        int minutes = ReferenceEquals(button, FocusBreakButton) ? 5 :
            ReferenceEquals(button, Focus45Button) ? 45 : 25;
        StartFocusRound(minutes, ReferenceEquals(button, FocusBreakButton));
    }

    private void StartFocusRound(int minutes, bool isBreak)
    {
        if (_focusCountdown.Start(minutes, isBreak) && !isBreak) _lastFocusMinutes = minutes;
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
        StartFocusRound(5, isBreak: true);
    }

    private static string FormatFocusTime(TimeSpan time)
    {
        long seconds = (long)Math.Floor(time.TotalSeconds);
        return $"{seconds / 60:00}:{seconds % 60:00}";
    }

    private void FocusPause_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        _focusCountdown.PauseOrResume();
        RefreshFocusCountdown();
    }

    private void FocusReset_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed) return;
        _focusCountdown.Reset();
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
        _focusCountdown.Refresh();
        FocusCountdownState state = _focusCountdown.State;
        bool active = state is FocusCountdownState.Running or FocusCountdownState.Paused;
        bool completed = state == FocusCountdownState.Completed;
        bool idle = state == FocusCountdownState.Idle;
        bool isBreak = _focusCountdown.IsBreak;
        string kind = isBreak ? "休息" : "专注";
        FocusTimeText.Text = idle ? FormatFocusTime(TimeSpan.FromMinutes(SelectedFocusMinutes)) : _focusCountdown.DisplayTime;
        FocusPhaseText.Text = state switch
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
        FocusActivityHint.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusActivityHint.Text = state == FocusCountdownState.Paused ? "暂停期间不计入专注时长" : "收起或隐藏面板后，计时仍会继续";
        FocusCompletionActions.Visibility = completed ? Visibility.Visible : Visibility.Collapsed;
        FocusNextBreakButton.Visibility = completed && !isBreak ? Visibility.Visible : Visibility.Collapsed;
        FocusNextFocusButton.Content = $"{(isBreak ? "开始专注" : "再专注")} {_lastFocusMinutes ?? SelectedFocusMinutes} 分钟";
        Grid.SetColumn(FocusNextFocusButton, isBreak ? 0 : 1);
        Grid.SetColumnSpan(FocusNextFocusButton, isBreak ? 2 : 1);
        FocusHintText.Text = state switch
        {
            FocusCountdownState.Running => isBreak ? "放松一下，看看远处。" : "这一段，只做一件事。",
            FocusCountdownState.Paused => "已暂停，准备好后继续。",
            FocusCountdownState.Completed => isBreak ? "休息好了，开始下一轮。" : "完成一轮，给自己一点休息时间。",
            _ => "选一段时间，给手头的事情一点专注。"
        };
        FocusProgress.Value = 100 * (1 - _focusCountdown.Remaining.TotalSeconds / _focusCountdown.Duration.TotalSeconds);
        FocusPresets.IsEnabled = !active;
        FocusCustomControls.IsEnabled = !active;
        FocusPresets.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        FocusCustomControls.Visibility = idle ? Visibility.Visible : Visibility.Collapsed;
        FocusPauseButton.IsEnabled = active;
        FocusPauseButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusPauseButton.Content = state == FocusCountdownState.Paused ? "继续计时" : "暂停计时";
        FocusResetButton.IsEnabled = state != FocusCountdownState.Idle;
        FocusResetButton.Visibility = idle ? Visibility.Collapsed : Visibility.Visible;
        FocusResetButton.Content = completed ? "调整时长" : "结束本轮";
        FocusStatusButton.Content = state switch
        {
            FocusCountdownState.Paused => $"Ⅱ {kind}已暂停 · {_focusCountdown.DisplayTime}",
            FocusCountdownState.Completed => isBreak ? "✓ 休息结束 · 开始下一轮" : "✓ 专注完成 · 休息一下",
            _ => $"◷ {kind} {_focusCountdown.DisplayTime} · 查看"
        };
        Visibility visibility = state == FocusCountdownState.Idle ? Visibility.Collapsed : Visibility.Visible;
        if (FocusStatusButton.Visibility != visibility)
        {
            FocusStatusButton.Visibility = visibility;
            ScheduleControlPanelClamp(DispatcherPriority.ContextIdle);
        }
        // 隐藏控制条、暂停整理或切换页签不改变计时；仅运行状态需要刷新。
        _focusTimer.IsEnabled = state == FocusCountdownState.Running;
    }

    internal void DisposeFocusCountdown()
    {
        if (_focusTimerDisposed) return;
        _focusTimerDisposed = true;
        _focusTimer.Stop();
        _focusTimer.Tick -= FocusTimer_Tick;
        FocusDurationSlider.ValueChanged -= FocusDurationSlider_ValueChanged;
    }
}
