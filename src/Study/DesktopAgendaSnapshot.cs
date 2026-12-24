namespace DesktopOrganizer;

internal sealed record DesktopAgendaRow(string Time, string Title, string Status, bool IsCurrent);

internal sealed record DesktopAgendaSnapshot(DateOnly Date, IReadOnlyList<DesktopAgendaRow> Rows, string? Note)
{
    private const int MaxRows = 3;
    internal IReadOnlyList<DesktopAgendaRow> AllRows { get; init; } = Rows;

    public static DesktopAgendaSnapshot Build(DailyStudyPlan applied, DateTimeOffset localNow,
        FocusActiveSession? active = null, FocusCountdownState state = FocusCountdownState.Idle)
    {
        var today = DateOnly.FromDateTime(localNow.DateTime);
        if (applied.Date != today || applied.Revision <= 0 || applied.Blocks.Length == 0)
            return new(today, [], null);

        int minute = localNow.Hour * 60 + localNow.Minute;
        var ordered = applied.Blocks.OrderBy(b => b.StartMinute).ToArray();
        var running = active is not null && active.StartedLocalDate == today && state is (FocusCountdownState.Running or FocusCountdownState.Paused)
            ? ordered.FirstOrDefault(b => b.Id == active.PlanBlockId && !b.IsBreak) : null;

        var visible = new List<StudyBlock>(MaxRows);
        if (running is not null) visible.Add(running);
        visible.AddRange(ordered.Where(b => b != running && b.StartMinute + b.Minutes > minute).Take(MaxRows - visible.Count));
        bool dayIsOver = visible.Count == 0;
        if (dayIsOver) visible.AddRange(ordered.TakeLast(MaxRows));

        DesktopAgendaRow Describe(StudyBlock block)
        {
            bool currentSlot = block.StartMinute <= minute && minute < block.StartMinute + block.Minutes;
            bool activeBlock = block == running;
            string status = block switch
            {
                _ when activeBlock => state == FocusCountdownState.Paused ? "已暂停" : "专注中",
                { StartPending: true } => "启动待确认",
                { HasStarted: true } => "已开始",
                _ when currentSlot => block.IsBreak ? "休息时段" : "当前时段",
                _ when block.StartMinute < minute => "已过时段",
                _ => block.IsBreak ? "休息" : "待开始"
            };
            string range = $"{StudyDayCoordinator.Time(block.StartMinute)}–{StudyDayCoordinator.Time(block.StartMinute + block.Minutes)}";
            return new DesktopAgendaRow(range, block.Title, status, activeBlock || (running is null && currentSlot));
        }

        var allRows = ordered.Select(Describe).ToArray();
        var preview = visible.Select(block => allRows[Array.IndexOf(ordered, block)]).ToArray();
        return new(today, preview, dayIsOver ? "今天的日程时段已结束" : null) { AllRows = allRows };
    }
}
