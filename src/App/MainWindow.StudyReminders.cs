namespace DesktopOrganizer;

public partial class MainWindow
{
    private StudyReminder? _shownStudyReminder;
    private StudyReminderWindow? _studyReminderWindow;
    private (StudyReminder Reminder, DateTimeOffset RetryAt)? _reminderRetry;
    internal Action<StudyReminderWindow> ShowStudyReminderWindow { get; set; } = window => window.Show();

    internal void RefreshStudyReminder()
    {
        var due = _isClosing || _focusTimerDisposed || _isSafeModeActive ? null : _studyDay.GetDueReminder();
        if (_reminderRetry is { } failure)
        {
            if (failure.Reminder == due && _focusClock.GetUtcNow() < failure.RetryAt) return;
            _reminderRetry = null;
        }
        if (due == _shownStudyReminder)
        {
            _studyReminderWindow?.UpdateRecommendation(_studyDay.Recommendation);
            return;
        }
        CloseStudyReminder();
        if (due is null) return;

        try
        {
            var window = new StudyReminderWindow(due.Block, _appLayout.DesktopPet.CharacterId);
            window.UpdateRecommendation(_studyDay.Recommendation);
            StudyReminderScreen.Place(window, this, _desktopGeometry, GetDesktopPetPosition(),
                _desktopWindowHandle, _desktopHostHandle);
            _shownStudyReminder = due;
            _studyReminderWindow = window;
            window.Closed += StudyReminder_Closed;
            ShowStudyReminderWindow(window);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or System.ComponentModel.Win32Exception)
        {
            CloseStudyReminder();
            _reminderRetry = (due, _focusClock.GetUtcNow().AddMinutes(1));
            _diagnostics.Log($"STUDY_REMINDER displayFailed={ex.GetType().Name}");
            return;
        }
        ReactToStudyEvent(due.Block.IsBreak ? "rest" : "wave");
    }

    private void CloseStudyReminder()
    {
        if (_studyReminderWindow is not { } window) return;
        _studyReminderWindow = null;
        _shownStudyReminder = null;
        window.Closed -= StudyReminder_Closed;
        window.Close();
    }

    private void StudyReminder_Closed(object? sender, EventArgs e)
    {
        if (sender is not StudyReminderWindow window || window != _studyReminderWindow || _shownStudyReminder is not { } shown) return;
        window.Closed -= StudyReminder_Closed;
        _studyReminderWindow = null;
        _shownStudyReminder = null;
        if (_isClosing || _isSafeModeActive || _focusTimerDisposed) return;
        try
        {
            if (!_studyDay.RespondToReminder(shown, window.Choice, window.DisplayedRecommendation))
                StatusText.Text = "学习时段已更新，请查看当前安排。";
            RefreshStudyReminder();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            StatusText.Text = $"启动计划时段失败：{ex.Message}";
            RefreshStudyReminder();
            if (_studyReminderWindow is { } retry && _shownStudyReminder == shown)
            {
                retry.CueText.Text = "这段未能启动，可以重试或稍后提醒。";
                retry.CueText.ToolTip = StatusText.Text;
            }
        }
    }
}
