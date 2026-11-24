namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly FocusWorkspaceController _focusWorkspace;
    private readonly TimeProvider _focusClock;
    private DispatcherTimer? _focusPreferencesTimer;
    private FocusWorkbenchWindow? _focusWorkbench;
    private bool _applyingFocusPreferences;
    private bool _focusPreferencesDirty;
    private bool _savingFocusPreferences;
    private long _focusPreferenceEdit;
    private long _focusDraftIntent;
    private long _displayedFocusRevision = -1;
    private bool _readingToday;
    private bool _todayReadAgain;
    private DateOnly? _todayDate;
    private string? _lastActiveFocusId;
    private string? _lastFocusStorageError;

    private async void InitializeFocusWorkspace()
    {
        _focusPreferencesTimer = new DispatcherTimer(DispatcherPriority.Background)
        { Interval = TimeSpan.FromMilliseconds(650) };
        _focusPreferencesTimer.Tick += FocusPreferencesTimer_Tick;
        FocusSoundSelector.SelectionChanged += FocusSoundPreference_Changed;
        BreakSoundSelector.SelectionChanged += FocusSoundPreference_Changed;
        _focusWorkspace.Changed += FocusWorkspace_Changed;
        _focusWorkspace.PresetApplied += FocusWorkspace_PresetApplied;
        await _focusWorkspace.InitializeAsync();
        if (!_isClosing && !_focusTimerDisposed && _studyDay.Current.Blocks.Any(b => b.StartPending))
            await _studyDay.RecoverPendingStartsAsync();
        if (Dispatcher.CheckAccess()) { if (!_focusTimerDisposed) RenderFocusCountdown(); }
        else if (!Dispatcher.HasShutdownStarted)
            await Dispatcher.InvokeAsync(() => { if (!_focusTimerDisposed) RenderFocusCountdown(); });
    }

    private void FocusWorkspace_Changed()
    {
        if (_isClosing || _focusTimerDisposed) return;
        // Controller.Refresh emits Changed itself; rendering must never refresh again.
        RenderFocusCountdown();
    }

    private void FocusWorkspace_PresetApplied(FocusPreset preset)
    {
        if (_isClosing || _focusTimerDisposed) return;
        // Applying a scheme is the latest explicit choice, including reapplying the
        // same scheme. Retire an older, not-yet-saved slider or sound draft.
        if (_focusDraftIntent <= _focusWorkspace.LastAppliedPresetIntent)
        {
            _focusPreferencesTimer?.Stop();
            _focusPreferenceEdit++;
            _focusPreferencesDirty = false;
        }
        _displayedFocusRevision = -1;
        _lastFocusMinutes = preset.FocusMinutes;
        RenderFocusCountdown();
    }

    private void RenderFocusWorkspace()
    {
        var state = _focusWorkspace.State;
        if (!_focusPreferencesDirty && _displayedFocusRevision != state.Revision)
        {
            _applyingFocusPreferences = true;
            try
            {
                FocusDurationSlider.Value = state.FocusMinutes;
                FocusSoundSelector.SelectedValue = state.FocusSound;
                BreakSoundSelector.SelectedValue = state.RestSound;
                _displayedFocusRevision = state.Revision;
                UpdateFocusDurationSelection();
            }
            finally { _applyingFocusPreferences = false; }
        }
        string title = _focusWorkspace.Active?.PlanBlockTitle ?? _focusWorkspace.Active?.TaskTitle ??
            (state.Tasks.FirstOrDefault(task => task.Id == state.SelectedTaskId && !task.IsCompleted)?.Title ?? "自由专注");
        if (_focusWorkspace.IsWriteProtected) title = "自由专注";
        FocusStatusButton.Tag = title;
        FocusTargetText.Text = title;
        FocusTargetText.ToolTip = title;
        FocusStatusButton.ToolTip = $"{title} · {_focusCountdown.DisplayTime}，查看本轮";
        FocusStartSelectedButton.Content = $"开始专注 {SelectedFocusMinutes} 分钟";
        FocusStartSelectedButton.Visibility = _focusCountdown.State == FocusCountdownState.Idle ? Visibility.Visible : Visibility.Collapsed;
        FocusStartSelectedButton.IsEnabled = _focusWorkspace.IsInitialized && !_focusWorkspace.IsBusy;
        FocusNextFocusButton.IsEnabled = FocusNextBreakButton.IsEnabled = FocusSkipBreakButton.IsEnabled = FocusStartSelectedButton.IsEnabled;
        FocusWorkbenchButton.IsEnabled = _focusWorkspace.IsInitialized;
        RenderStudyNext();
        FocusBreakButton.Content = FocusNextBreakButton.Content = $"休息 {state.RestMinutes} 分钟";
        FocusNextBreakButton.ToolTip = $"开始 {state.RestMinutes} 分钟休息；休息不计入专注时长";
        var error = _focusWorkspace.Error;
        FocusWorkspaceError.Text = error ?? string.Empty;
        FocusWorkspaceError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        var date = DateOnly.FromDateTime(_focusClock.GetLocalNow().DateTime);
        string? activeId = _focusWorkspace.Active?.Id;
        bool finalized = _lastActiveFocusId is not null && _lastActiveFocusId != activeId;
        bool recovered = _lastFocusStorageError is not null && error is null;
        _lastActiveFocusId = activeId;
        _lastFocusStorageError = error;
        if (_focusWorkspace.IsInitialized && (_todayDate != date || finalized || recovered))
        {
            _todayDate = date;
            _ = ReadTodayFocusAsync();
        }
    }

    private async Task ReadTodayFocusAsync()
    {
        if (_focusTimerDisposed || _isClosing) return;
        if (_readingToday) { _todayReadAgain = true; return; }
        _readingToday = true;
        try
        {
            do
            {
                _todayReadAgain = false;
                var date = _todayDate;
                long ticks = 0;
                int completed = 0;
                int skip = 0;
                FocusHistoryPage page;
                do
                {
                    page = await _focusWorkspace.ReadHistoryAsync(date, date, skip, 50);
                    ticks += page.Rows.Sum(row => row.FocusedTicks);
                    completed += page.Rows.Count(row => row.Outcome == FocusSessionOutcome.Completed);
                    skip += page.Rows.Length;
                } while (skip < page.Total && page.Rows.Length != 0 && !_focusTimerDisposed);
                if (!_focusTimerDisposed && date == _todayDate)
                    FocusTodayText.Text = $"今日已结算 {TimeSpan.FromTicks(ticks).TotalMinutes:0.#} 分钟 · 完成 {completed} 轮";
            } while (_todayReadAgain && !_focusTimerDisposed);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
        {
            if (!_focusTimerDisposed) FocusTodayText.Text = "今日记录读取失败，可在工作台重试";
        }
        finally { _readingToday = false; }
    }

    private void FocusSoundPreference_Changed(object sender, SelectionChangedEventArgs e) => QueueFocusPreferencesSave();

    private void QueueFocusPreferencesSave()
    {
        if (_applyingFocusPreferences || _focusTimerDisposed || _isClosing || !_focusWorkspace.IsInitialized) return;
        _focusPreferencesDirty = true;
        _focusPreferenceEdit++;
        _focusDraftIntent = _focusWorkspace.RegisterPreferencesEdit();
        _focusPreferencesTimer?.Stop();
        _focusPreferencesTimer?.Start();
        FocusStartSelectedButton.Content = $"开始专注 {SelectedFocusMinutes} 分钟";
    }

    private async void FocusPreferencesTimer_Tick(object? sender, EventArgs e)
    {
        _focusPreferencesTimer?.Stop();
        await SaveFocusPreferencesAsync();
    }

    internal async Task SaveFocusPreferencesAsync()
    {
        if (!_focusPreferencesDirty || _savingFocusPreferences || _focusWorkspace.IsWriteProtected) return;
        if (_focusWorkspace.IsBusy)
        {
            if (!_focusTimerDisposed && !_isClosing) _focusPreferencesTimer?.Start();
            return;
        }
        _savingFocusPreferences = true;
        long edit = _focusPreferenceEdit;
        try
        {
            bool saved = await _focusWorkspace.SavePreferencesAsync(SelectedFocusMinutes,
                _focusWorkspace.State.RestMinutes, SelectedSound(false), SelectedSound(true));
            if (saved && edit == _focusPreferenceEdit) _focusPreferencesDirty = false;
        }
        finally
        {
            _savingFocusPreferences = false;
            if (!_focusTimerDisposed)
            {
                RenderFocusCountdown();
                if (edit != _focusPreferenceEdit) _focusPreferencesTimer?.Start();
            }
        }
    }

    private void FocusWorkbench_Click(object sender, RoutedEventArgs e) => OpenFocusWorkbench(todayPlan: false);

    private async void OpenFocusWorkbench(bool todayPlan)
    {
        if (_isClosing || _focusTimerDisposed || !_focusWorkspace.IsInitialized) return;
        await SaveFocusPreferencesAsync();
        if (_isClosing || _focusTimerDisposed) return;
        _studyDay.RefreshDay();
        if (_focusWorkbench is { } existing)
        {
            if (todayPlan) existing.OpenTodayPlan();
            existing.Activate();
            return;
        }
        var workbench = new FocusWorkbenchWindow(_focusWorkspace, study: _studyDay);
        _focusWorkbench = workbench;
        // Match other dialogs: desktop-attached host ownership would constrain the
        // workbench to the desktop's Z-order. Its lifecycle is owned explicitly here.
        if (!_isAttachedToDesktop) workbench.Owner = this;
        else workbench.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        workbench.Closed += (_, _) => { _focusWorkbench = null; _ = ReadTodayFocusAsync(); };
        workbench.Show();
        if (todayPlan) workbench.OpenTodayPlan();
    }

    private void FocusSettings_Changed(object sender, RoutedEventArgs e)
    {
        if (_focusPreferencesTimer is null) return; // XAML initialization.
        ScheduleControlPanelAutoCollapse();
        ScheduleControlPanelClamp(DispatcherPriority.ContextIdle);
    }

    internal void ApplyFocusPanelBounds(Rect workArea)
    {
        ExpandedCommands.Width = Math.Clamp(workArea.Width - 46, 280, 420);
        // Header, compact status, tabs, padding and edge insets stay outside the scroller.
        FocusCardScroll.MaxHeight = Math.Max(100, workArea.Height - 190);
    }

    private void DisposeFocusWorkspace()
    {
        _focusPreferencesTimer?.Stop();
        CloseStudyReminder();
        _studyDay.InvalidatePendingProposal();
        _studyDay.Changed -= RenderStudyNext;
        _focusWorkspace.RoundStarted -= StudyRoundStarted;
        _studyChat?.Close();
        _assistantSettingsWindow?.Close();
        _focusWorkspace.Changed -= FocusWorkspace_Changed;
        _focusWorkspace.PresetApplied -= FocusWorkspace_PresetApplied;
        FocusSoundSelector.SelectionChanged -= FocusSoundPreference_Changed;
        BreakSoundSelector.SelectionChanged -= FocusSoundPreference_Changed;
        _focusWorkbench?.Close();
        _focusWorkspace.Shutdown(_focusPreferencesDirty
            ? (SelectedFocusMinutes, _focusWorkspace.State.RestMinutes, SelectedSound(false), SelectedSound(true)) : null,
            preferencesIntent: _focusDraftIntent);
    }
}
