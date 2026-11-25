namespace DesktopOrganizer;

internal sealed partial class StudyDayCoordinator
{
    private readonly StudyReminderChoiceStore _reminderChoices;
    private readonly StudyReminderSchedule _reminderSchedule;
    public bool RemindersEnabled { get; private set; }
    public string? ReminderWarning { get; private set; }

    private StudyReminderSchedule ReadReminderSchedule()
    {
        try { return new(_reminderChoices.Load()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ReminderWarning = "上次的提醒选择未能读取，今天仍可在提醒中选择开始或稍后。";
            return new();
        }
    }

    public void SetRemindersEnabled(bool enabled)
    {
        if (RemindersEnabled == enabled) return;
        _settings.SetRemindersEnabled(enabled);
        RemindersEnabled = enabled;
        Changed?.Invoke();
    }

    public StudyReminder? GetDueReminder()
    {
        RefreshDay();
        return _reminderSchedule.GetDue(Current, _focus.State.Tasks, _clock.GetLocalNow(),
            RemindersEnabled && CanStartPlannedBlock);
    }

    public bool RespondToReminder(StudyReminder shown, StudyReminderChoice choice, StudyRecommendation? displayed = null)
    {
        if (GetDueReminder() != shown) return false;
        switch (choice)
        {
            case StudyReminderChoice.Start:
                var next = displayed ?? Recommendation;
                return next.IsCurrent && next.Block == shown.Block && StartRecommended(next);
            case StudyReminderChoice.Snooze: _reminderSchedule.Snooze(shown, _clock.GetLocalNow()); break;
            case StudyReminderChoice.Dismiss: _reminderSchedule.Dismiss(shown); break;
            default: throw new ArgumentOutOfRangeException(nameof(choice));
        }
        try
        {
            _reminderChoices.Save(_reminderSchedule.Snapshot());
            ReminderWarning = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ReminderWarning = "这次提醒选择在当前运行期间有效，未能保存到下次启动。";
        }
        Changed?.Invoke();
        return true;
    }
}
