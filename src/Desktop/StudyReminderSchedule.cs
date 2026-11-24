namespace DesktopOrganizer;

internal sealed record StudyReminder(DateOnly Date, StudyBlock Block);
internal sealed record StudyReminderDecisions(DateOnly Date, StudyBlock[] Dismissed, StudyBlock? Snoozed, DateTimeOffset? SnoozedUntil);

/// <summary>Resolves the reminder to display without starting a timer or changing the saved plan.</summary>
internal sealed class StudyReminderSchedule
{
    private static readonly TimeSpan SnoozeDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RecallWindow = TimeSpan.FromMinutes(5);
    private readonly HashSet<StudyBlock> _dismissed = [];
    private DateOnly _today;
    private (StudyReminder Reminder, DateTimeOffset Due)? _snoozed;

    public StudyReminderSchedule(StudyReminderDecisions? saved = null)
    {
        if (saved is null) return;
        _today = saved.Date;
        _dismissed.UnionWith(saved.Dismissed);
        if (saved.Snoozed is { } block && saved.SnoozedUntil is { } due)
            _snoozed = (new StudyReminder(saved.Date, block), due);
    }

    public StudyReminderDecisions Snapshot() =>
        new(_today, [.. _dismissed], _snoozed?.Reminder.Block, _snoozed?.Due);

    public StudyReminder? GetDue(DailyStudyPlan applied, IReadOnlyList<FocusTaskItem> tasks, DateTimeOffset localNow, bool canPrompt)
    {
        var today = DateOnly.FromDateTime(localNow.DateTime);
        if (_today != today)
        {
            _today = today;
            _dismissed.Clear();
            _snoozed = null;
        }
        if (!canPrompt || applied.Revision <= 0 || applied.Date != today) return null;

        // An explicit request to be called back can cross into the following segment.
        if (_snoozed is { } pending)
        {
            var block = pending.Reminder.Block;
            if (applied.Blocks.Contains(block) && IsEligible(block, tasks))
            {
                var sinceDue = localNow - pending.Due;
                if (sinceDue >= -SnoozeDelay && sinceDue < TimeSpan.Zero) return null;
                if (sinceDue >= TimeSpan.Zero && sinceDue < RecallWindow) return pending.Reminder;
            }
            _snoozed = null;
        }

        int minute = localNow.Hour * 60 + localNow.Minute;
        var current = applied.Blocks.FirstOrDefault(b =>
            b.StartMinute <= minute && minute < b.StartMinute + b.Minutes && IsEligible(b, tasks));
        return current is null || _dismissed.Contains(current) ? null : new StudyReminder(today, current);
    }

    public void Snooze(StudyReminder shown, DateTimeOffset localNow)
    {
        if (shown.Date == _today && shown.Date == DateOnly.FromDateTime(localNow.DateTime))
            _snoozed = (shown, localNow + SnoozeDelay);
    }

    public void Dismiss(StudyReminder shown)
    {
        if (shown.Date != _today) return;
        _dismissed.Add(shown.Block);
        if (_snoozed?.Reminder == shown) _snoozed = null;
    }

    private static bool IsEligible(StudyBlock block, IReadOnlyList<FocusTaskItem> tasks) =>
        !block.HasStarted && (block.TaskId is null || tasks.Any(t => t.Id == block.TaskId && !t.IsCompleted));
}
