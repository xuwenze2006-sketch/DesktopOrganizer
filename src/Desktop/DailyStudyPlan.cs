namespace DesktopOrganizer;

internal sealed record StudyWindow(int StartMinute, int EndMinute);

internal sealed record StudyBlock(string Id, string Title, int StartMinute, int Minutes,
    bool IsBreak = false, string? TaskId = null)
{
    public bool HasStarted { get; init; }
    public bool StartPending { get; init; }

    public bool CanStart(IReadOnlyList<FocusTaskItem> tasks) =>
        !HasStarted && (TaskId is null || tasks.Any(task => task.Id == TaskId && !task.IsCompleted));
}

internal sealed record DailyStudyPlan(DateOnly Date, long Revision, StudyWindow[] Windows,
    StudyBlock[] Blocks, string[] Unscheduled)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Assumption { get; init; }
    public static DailyStudyPlan Empty(DateOnly date) => new(date, 0, [], [], []);
}

internal static class DailyStudyPlanner
{
    public static void Validate(DailyStudyPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.Date == default || plan.Revision < 0 || plan.Windows is null ||
            plan.Blocks is null || plan.Unscheduled is null)
            throw new InvalidDataException("学习计划的日期、版本或内容不完整。");
        if (plan.Unscheduled.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("待安排事项缺少名称。");
        if (plan.Assumption is { } note && (string.IsNullOrWhiteSpace(note) || note.Length > 240 || note.Any(char.IsControl)))
            throw new InvalidDataException("时间建议应为不超过 240 字的一行文字。");
        ValidateWindows(plan.Windows);
        ValidateBlocks(plan.Blocks);
        foreach (var block in plan.Blocks)
            if (!plan.Windows.Any(window => window.StartMinute <= block.StartMinute &&
                    block.StartMinute + block.Minutes <= window.EndMinute))
                throw new InvalidDataException($"“{block.Title}”超出可用时段。");
    }

    public static DailyStudyPlan Build(DateOnly date, long revision, IReadOnlyList<StudyWindow> windows,
        IReadOnlyList<FocusTaskItem> tasks, int focusMinutes, int restMinutes, IReadOnlyList<StudyBlock> locked,
        int earliestMinute = 0, IReadOnlyList<FocusSessionRecord>? history = null, string? activeBlockId = null,
        IReadOnlySet<string>? prioritizedTaskIds = null, int? activeMinutes = null)
    {
        if (focusMinutes is < 1 or > 180 || restMinutes is < 1 or > 180)
            throw new InvalidDataException("专注和休息时长须为 1 到 180 分钟。");
        if (earliestMinute is < 0 or > 1440)
            throw new InvalidDataException("重新排程的起点须在当天以内。");
        ValidateWindows(windows);
        ValidateBlocks(locked);
        var blocks = locked.OrderBy(block => block.StartMinute).ToList();
        // Changing this evening's availability must not invalidate an earlier, recorded block.
        var coverage = MergeCoverage(windows.Concat(blocks.Select(block =>
            new StudyWindow(block.StartMinute, block.StartMinute + block.Minutes))));
        var reserved = UsedTaskMinutes(date, locked, history, activeBlockId, activeMinutes);
        var queue = tasks.Where(task => !task.IsCompleted)
            .OrderByDescending(task => prioritizedTaskIds?.Contains(task.Id) == true)
            .ThenByDescending(task => task.Priority)
            .ThenBy(task => task.DueDate ?? DateOnly.MaxValue)
            .Select(task => new Allocation(task, task.EstimatedMinutes ?? focusMinutes, reserved.GetValueOrDefault(task.Id)))
            .Where(item => item.Remaining > 0).ToArray();

        int taskIndex = 0, restUntil = 0;
        foreach (var gap in Unoccupied(windows, locked, earliestMinute))
        {
            if (taskIndex == queue.Length) break;
            int lastLockedEnd = locked.Where(block => !block.IsBreak && block.StartMinute + block.Minutes <= gap.StartMinute)
                .Select(block => block.StartMinute + block.Minutes).DefaultIfEmpty(-restMinutes).Max();
            restUntil = Math.Max(restUntil, lastLockedEnd + restMinutes);
            int at = gap.StartMinute;
            while (at < gap.EndMinute && taskIndex < queue.Length)
            {
                if (at < restUntil)
                {
                    int end = Math.Min(gap.EndMinute, restUntil);
                    blocks.Add(new(Guid.NewGuid().ToString("N"), "休息", at, end - at, IsBreak: true));
                    at = end;
                    continue;
                }
                var current = queue[taskIndex];
                int minutes = Math.Min(Math.Min(focusMinutes, current.Remaining), gap.EndMinute - at);
                blocks.Add(new(Guid.NewGuid().ToString("N"), current.Task.Title, at, minutes, TaskId: current.Task.Id));
                current.Remaining -= minutes;
                if (current.Remaining == 0) taskIndex++;
                at += minutes;
                restUntil = at + restMinutes;
            }
        }
        var pending = queue.Where(item => item.Remaining > 0)
            .Select(item => item.Remaining == item.Estimate ? item.Task.Title : $"{item.Task.Title}（剩余 {item.Remaining} 分钟）")
            .ToArray();
        var draft = new DailyStudyPlan(date, revision, coverage, blocks.OrderBy(block => block.StartMinute).ToArray(), pending);
        Validate(draft);
        return draft;
    }

    private static Dictionary<string, int> UsedTaskMinutes(DateOnly date, IReadOnlyList<StudyBlock> locked,
        IReadOnlyList<FocusSessionRecord>? history, string? activeBlockId, int? activeMinutes)
    {
        var byId = locked.Where(block => !block.IsBreak && block.TaskId is not null)
            .ToDictionary(block => block.Id, StringComparer.Ordinal);
        var ticks = new Dictionary<string, long>(StringComparer.Ordinal);
        if (activeBlockId is not null && byId.TryGetValue(activeBlockId, out var active))
            ticks[active.TaskId!] = (activeMinutes ?? active.Minutes) * TimeSpan.TicksPerMinute;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in history ?? [])
        {
            if (row.StartedLocalDate != date || row.PlanBlockId is not { } id || id == activeBlockId ||
                !byId.TryGetValue(id, out var block) || !seen.Add(row.Id)) continue;
            ticks[block.TaskId!] = ticks.GetValueOrDefault(block.TaskId!) + row.FocusedTicks;
        }
        // Round once per task. Two half-minute rounds consume one minute of its budget.
        return ticks.ToDictionary(pair => pair.Key, pair => (int)(pair.Value / TimeSpan.TicksPerMinute),
            StringComparer.Ordinal);
    }

    private sealed class Allocation(FocusTaskItem task, int estimate, int reserved)
    {
        public FocusTaskItem Task { get; } = task;
        public int Estimate { get; } = estimate;
        public int Remaining { get; set; } = estimate - reserved;
    }

    private static void ValidateWindows(IReadOnlyList<StudyWindow> windows)
    {
        if (windows.Any(window => window is null || window.StartMinute < 0 ||
                window.EndMinute > 1440 || window.StartMinute >= window.EndMinute))
            throw new InvalidDataException("可用时段的起止时间无效。");
        int end = 0;
        foreach (var window in windows.OrderBy(item => item.StartMinute))
        {
            if (window.StartMinute < end) throw new InvalidDataException("可用时段有重叠。");
            end = window.EndMinute;
        }
    }

    private static void ValidateBlocks(IReadOnlyList<StudyBlock> blocks)
    {
        if (blocks.Any(block => block is null || string.IsNullOrWhiteSpace(block.Id) ||
                string.IsNullOrWhiteSpace(block.Title) || block.Minutes is < 1 or > 180 ||
                block.StartMinute < 0 || block.StartMinute > 1440 - block.Minutes ||
                (block.StartPending && (!block.HasStarted || block.IsBreak)) ||
                (block.TaskId is not null && (block.IsBreak || string.IsNullOrWhiteSpace(block.TaskId)))))
            throw new InvalidDataException("计划段的名称、时刻、任务或时长无效。");
        int end = 0;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var block in blocks.OrderBy(item => item.StartMinute))
        {
            if (!ids.Add(block.Id)) throw new InvalidDataException("学习计划包含重复的计划段。");
            if (block.StartMinute < end) throw new InvalidDataException($"“{block.Title}”与另一个计划段重叠。");
            end = block.StartMinute + block.Minutes;
        }
    }

    internal static StudyWindow[] MergeCoverage(IEnumerable<StudyWindow> windows)
    {
        var merged = new List<StudyWindow>();
        foreach (var window in windows.OrderBy(item => item.StartMinute))
        {
            if (merged.Count == 0 || window.StartMinute >= merged[^1].EndMinute)
                merged.Add(window);
            else if (window.EndMinute > merged[^1].EndMinute)
                merged[^1] = merged[^1] with { EndMinute = window.EndMinute };
        }
        return merged.ToArray();
    }

    internal static IEnumerable<StudyWindow> Unoccupied(IReadOnlyList<StudyWindow> windows,
        IReadOnlyList<StudyBlock> locked, int earliestMinute)
    {
        var ordered = locked.OrderBy(block => block.StartMinute).ToArray();
        foreach (var window in windows.OrderBy(item => item.StartMinute))
        {
            int at = Math.Max(window.StartMinute, earliestMinute);
            if (at >= window.EndMinute) continue;
            foreach (var block in ordered)
            {
                if (block.StartMinute >= window.EndMinute) break;
                if (block.StartMinute + block.Minutes <= at) continue;
                if (block.StartMinute > at) yield return new(at, block.StartMinute);
                at = block.StartMinute + block.Minutes;
            }
            if (at < window.EndMinute) yield return new(at, window.EndMinute);
        }
    }
}
