namespace DesktopOrganizer;

internal sealed partial class StudyAssistantClient
{
    private sealed record DraftSegment(string Title, int Minutes, bool IsBreak, int WindowIndex,
        string? TaskId = null, string? Id = null, int? AtMinute = null, bool EndAtWindowEnd = false, bool Flexible = false);

    private static DraftBlock[] PlaceSegments(StudyWindow[] windows, DraftSegment[] segments,
        IReadOnlyList<StudyBlock> locked, int earliest)
    {
        if (segments.Length > 512 || segments.Any(s => s is null || s.Minutes is < 1 or > 180 ||
            s.WindowIndex < 0 || s.WindowIndex >= windows.Length || s.AtMinute is < 0 or >= 1440))
            throw new InvalidDataException("计划段的时长、起点或所属可用时段无效。");

        var blocks = new List<DraftBlock>(segments.Length);
        foreach (var group in segments.GroupBy(s => s.WindowIndex))
        {
            var window = windows[group.Key];
            var free = DailyStudyPlanner.Unoccupied([window], locked, earliest).ToArray();
            var items = group.ToArray();
            var starts = new int[items.Length];
            var lengths = items.Select(s => s.Minutes).ToArray();
            if (!TryPlaceInWindow(window, free, items, lengths, starts))
            {
                // Reserve fixed durations first. Then grow the most discounted flexible segment
                // by one minute at a time, respecting gaps and exact starts/ends at every step.
                var flexible = new PriorityQueue<int, (double Fraction, int Index)>();
                for (int i = 0; i < items.Length; i++)
                {
                    var item = items[i];
                    if (!item.Flexible) continue;
                    if (item.AtMinute is int at && item.EndAtWindowEnd)
                    {
                        int span = window.EndMinute - at;
                        if (span >= 1 && span <= item.Minutes) lengths[i] = span;
                        continue;
                    }
                    lengths[i] = 1;
                    if (item.Minutes > 1) flexible.Enqueue(i, (1.0 / item.Minutes, i));
                }
                if (!TryPlaceInWindow(window, free, items, lengths, starts))
                    throw new InvalidDataException("可用时间容不下这些安排，请调整固定时刻、时长或学习项目。");
                while (flexible.TryDequeue(out int i, out _))
                {
                    lengths[i]++;
                    if (!TryPlaceInWindow(window, free, items, lengths, starts))
                        lengths[i]--;
                    else if (lengths[i] < items[i].Minutes)
                        flexible.Enqueue(i, ((double)lengths[i] / items[i].Minutes, i));
                }
                // The final growth attempt may have failed after writing only some of the starts.
                TryPlaceInWindow(window, free, items, lengths, starts);
            }
            for (int i = 0; i < items.Length; i++)
            {
                var item = items[i];
                blocks.Add(new(item.Title, starts[i], lengths[i], item.IsBreak, item.TaskId, item.Id));
            }
        }
        return blocks.ToArray();
    }

    private static bool TryPlaceInWindow(StudyWindow window, StudyWindow[] free, DraftSegment[] items,
        int[] lengths, int[] starts)
    {
        int gap = 0, cursor = window.StartMinute;
        for (int i = 0; i < items.Length; i++)
        {
            var item = items[i];
            int length = lengths[i];
            int? anchor = item.AtMinute;
            if (item.EndAtWindowEnd)
            {
                int endAnchor = window.EndMinute - length;
                if (anchor is not null && anchor != endAnchor) return false;
                anchor = endAnchor;
            }
            if (anchor < cursor) return false;
            while (gap < free.Length)
            {
                var space = free[gap];
                int start = anchor ?? Math.Max(cursor, space.StartMinute);
                if (start < space.StartMinute) return false;
                if (start + length <= space.EndMinute)
                {
                    starts[i] = start;
                    cursor = start + length;
                    break;
                }
                gap++;
            }
            if (gap == free.Length) return false;
        }
        return true;
    }
}
