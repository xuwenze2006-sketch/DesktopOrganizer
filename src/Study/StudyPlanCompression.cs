namespace DesktopOrganizer;

internal sealed record StudyTimeChange(int? EndMinute = null, int? RemainingMinutes = null,
    int? ReduceMinutes = null, int? BusyStartMinute = null, int? BusyEndMinute = null);

internal static class StudyPlanCompression
{
    internal static StudyWindow[] GetAvailableWindows(DailyStudyPlan basis, StudyTimeChange change,
        int nowMinute, IReadOnlyList<StudyBlock> locked)
    {
        DailyStudyPlanner.Validate(basis);
        if (nowMinute is < 0 or > 1440)
            throw new InvalidDataException("压缩计划的起点须在今天以内。");
        if (!basis.Blocks.Where(b => b.HasStarted).OrderBy(b => b.Id, StringComparer.Ordinal)
            .SequenceEqual(locked.OrderBy(b => b.Id, StringComparer.Ordinal)))
            throw new InvalidDataException("已开始的时段已变动，请重新查看今天的安排。");
        int kinds = (change.EndMinute.HasValue ? 1 : 0) + (change.RemainingMinutes.HasValue ? 1 : 0)
            + (change.ReduceMinutes.HasValue ? 1 : 0) + (change.BusyStartMinute.HasValue ? 1 : 0);
        if (kinds != 1 || change.EndMinute is < 0 or > 1440 || change.RemainingMinutes is < 0 or > 1440 ||
            change.ReduceMinutes is < 1 or > 1440 || change.BusyStartMinute.HasValue != change.BusyEndMinute.HasValue ||
            change.BusyStartMinute is < 0 or >= 1440 || change.BusyEndMinute is <= 0 or > 1440 ||
            change.BusyStartMinute >= change.BusyEndMinute)
            throw new InvalidDataException("请给出今天的截止时间、剩余时长、要减掉的时长或一段没空的时间。");

        var future = DailyStudyPlanner.Unoccupied(basis.Windows, [], nowMinute).ToArray();
        int budget = change.RemainingMinutes ?? future.Sum(w => w.EndMinute - w.StartMinute) - (change.ReduceMinutes ?? 0);
        var allowed = new List<StudyWindow>();
        foreach (var span in future)
        {
            if (budget <= 0) break;
            int end = Math.Min(Math.Min(span.EndMinute, change.EndMinute ?? 1440), span.StartMinute + budget);
            if (end <= span.StartMinute) break;
            budget -= end - span.StartMinute;
            if (change.BusyStartMinute is int from && change.BusyEndMinute is int to && from < end && to > span.StartMinute)
            {
                if (from > span.StartMinute) allowed.Add(new(span.StartMinute, from));
                if (to < end) allowed.Add(new(to, end));
            }
            else allowed.Add(new(span.StartMinute, end));
        }
        // The current round counts towards the user's time budget even though it cannot be rescheduled.
        return DailyStudyPlanner.Unoccupied(allowed, locked, nowMinute).ToArray();
    }

    internal static DailyStudyPlan Apply(DailyStudyPlan basis, StudyTimeChange change, int nowMinute,
        IReadOnlyList<StudyBlock> locked)
    {
        var free = GetAvailableWindows(basis, change, nowMinute, locked);
        var pending = basis.Blocks.Where(b => !b.HasStarted).OrderBy(b => b.StartMinute).ToArray();
        var future = pending.Where(b => b.StartMinute + b.Minutes > nowMinute).ToArray();
        var lengths = future.Select(b => b.Minutes).ToArray();
        var starts = new int[future.Length];
        if (!TryPlace(free, lengths, starts)) Compress(future, free, lengths, starts);

        // Keep intentional gaps when the original clock times still fit around the new arrangement.
        int next = 1440;
        for (int i = future.Length - 1; i >= 0; i--)
        {
            if (lengths[i] == 0) continue;
            int original = future[i].StartMinute;
            int end = original + lengths[i];
            if (original > starts[i] && end <= next && free.Any(w => w.StartMinute <= original && end <= w.EndMinute))
                starts[i] = original;
            next = starts[i];
        }
        var scheduled = future.Select((b, i) => b with { StartMinute = starts[i], Minutes = lengths[i] })
            .Where(b => b.Minutes > 0).ToArray();
        var scheduledIds = scheduled.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        var backlog = basis.Unscheduled.ToList();
        var known = backlog.ToHashSet(StringComparer.Ordinal);
        backlog.AddRange(pending.Where(b => !b.IsBreak && !scheduledIds.Contains(b.Id))
            .Select(b => b.Title).Where(known.Add));
        var plan = basis with
        {
            Windows = DailyStudyPlanner.MergeCoverage(free.Concat(locked.Select(b => new StudyWindow(b.StartMinute, b.StartMinute + b.Minutes)))),
            Blocks = locked.Concat(scheduled).OrderBy(b => b.StartMinute).ToArray(),
            Unscheduled = backlog.ToArray(),
            Assumption = null
        };
        DailyStudyPlanner.Validate(plan);
        return plan;
    }

    private static void Compress(StudyBlock[] items, StudyWindow[] free, int[] lengths, int[] starts)
    {
        Array.Clear(lengths);
        // Reserve a short turn for each study topic in schedule order before assigning time to breaks.
        foreach (int i in Enumerable.Range(0, items.Length).OrderBy(i => items[i].IsBreak))
        {
            lengths[i] = Math.Min(items[i].Minutes, items[i].IsBreak ? 2 : 5);
            while (lengths[i] > 0 && !TryPlace(free, lengths, starts)) lengths[i]--;
        }

        var selected = Enumerable.Range(0, items.Length).Where(i => lengths[i] > 0).ToArray();
        if (selected.Length == 0) return;

        // Assign whole activities to windows before growing them. Otherwise, growing two
        // short activities in the first gap can strand usable time in a later gap.
        var best = Enumerable.Repeat(-1, selected.Length + 1).ToArray();
        best[0] = 0;
        var cuts = new int[free.Length][];
        for (int g = 0; g < free.Length; g++)
        {
            var gap = free[g];
            int capacity = gap.EndMinute - gap.StartMinute;
            int[] next = (int[])best.Clone(); // A window may be skipped.
            cuts[g] = Enumerable.Range(0, best.Length).ToArray();
            for (int first = 0; first < selected.Length; first++)
            {
                if (best[first] < 0) continue;
                int minimum = 0, wanted = 0, familiar = 0;
                for (int j = first; j < selected.Length; j++)
                {
                    int i = selected[j];
                    minimum += lengths[i];
                    if (minimum > capacity) break;
                    var item = items[i];
                    wanted += item.Minutes;
                    if (item.StartMinute < gap.EndMinute && item.StartMinute + item.Minutes > gap.StartMinute) familiar++;
                    // One preserved minute wins over any number of ties on the original window.
                    int score = best[first] + Math.Min(wanted, capacity) * (selected.Length + 1) + familiar;
                    if (score <= next[j + 1]) continue;
                    next[j + 1] = score;
                    cuts[g][j + 1] = first;
                }
            }
            best = next;
        }
        int end = selected.Length;
        for (int g = free.Length - 1; end > 0 && g >= 0; g--)
        {
            int first = cuts[g][end];
            if (first < end) FillWindow(free[g], selected.AsSpan(first, end - first), items, lengths, starts);
            end = first;
        }
    }

    private static void FillWindow(StudyWindow gap, ReadOnlySpan<int> selected, StudyBlock[] items,
        int[] lengths, int[] starts)
    {
        int extra = gap.EndMinute - gap.StartMinute;
        var queue = new PriorityQueue<int, (double Fraction, int Order)>();
        foreach (int i in selected)
        {
            extra -= lengths[i];
            if (lengths[i] < items[i].Minutes)
                queue.Enqueue(i, ((double)lengths[i] / items[i].Minutes, i));
        }
        while (extra > 0 && queue.TryDequeue(out int i, out _))
        {
            lengths[i]++;
            extra--;
            if (lengths[i] < items[i].Minutes)
                queue.Enqueue(i, ((double)lengths[i] / items[i].Minutes, i));
        }
        int cursor = gap.StartMinute;
        foreach (int i in selected)
        {
            starts[i] = cursor;
            cursor += lengths[i];
        }
    }

    private static bool TryPlace(StudyWindow[] free, int[] lengths, int[] starts)
    {
        int span = 0, cursor = 0;
        for (int i = 0; i < lengths.Length; i++)
        {
            if (lengths[i] == 0) continue;
            while (span < free.Length && Math.Max(free[span].StartMinute, cursor) + lengths[i] > free[span].EndMinute) span++;
            if (span == free.Length) return false;
            starts[i] = Math.Max(free[span].StartMinute, cursor);
            cursor = starts[i] + lengths[i];
        }
        return true;
    }
}
