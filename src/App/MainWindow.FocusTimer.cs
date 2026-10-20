namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly FocusCountdown _focusCountdown;
    private readonly DispatcherTimer _focusTimer;
    private bool _focusTimerDisposed;

    private int SelectedFocusMinutes => (int)Math.Round(FocusDurationSlider.Value);

    private void FocusDurationSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        UpdateFocusDurationSelection();

    private void UpdateFocusDurationSelection()
    {
        int minutes = SelectedFocusMinutes;
        FocusCustomMinutesText.Text = $"{minutes} 分钟";
        FocusLessButton.IsEnabled = minutes > 1;
        FocusMoreButton.IsEnabled = minutes < 180;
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
        _focusCountdown.Start(SelectedFocusMinutes, isBreak: false);
        RefreshFocusCountdown();
    }

    private void FocusPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosing || _focusTimerDisposed || sender is not Button button) return;
        int minutes = ReferenceEquals(button, FocusBreakButton) ? 5 :
            ReferenceEquals(button, Focus45Button) ? 45 : 25;
        _focusCountdown.Start(minutes, ReferenceEquals(button, FocusBreakButton));
        RefreshFocusCountdown();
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
        bool isBreak = _focusCountdown.IsBreak;
        string kind = isBreak ? "休息" : "专注";
        FocusTimeText.Text = _focusCountdown.DisplayTime;
        FocusEndTimeText.Text = _focusCountdown.EndTimeHint;
        FocusEndTimeText.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        FocusRoundsText.Text = $"本次已完成 {_focusCountdown.CompletedFocusRounds} 轮专注";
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
        FocusPauseButton.IsEnabled = active;
        FocusPauseButton.Content = state == FocusCountdownState.Paused ? "继续" : "暂停";
        FocusResetButton.IsEnabled = state != FocusCountdownState.Idle;
        FocusResetButton.Content = state == FocusCountdownState.Completed ? "收好本轮" : "结束";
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
