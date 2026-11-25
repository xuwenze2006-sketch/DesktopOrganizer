namespace DesktopOrganizer;

internal static class StudyRecommendationText
{
    internal static string? Guidance(StudyRecommendation suggestion)
    {
        var missed = suggestion.MissedStudyCount;
        if (suggestion.Block is not { } block)
            return missed == 0 ? null : $"有 {missed} 段学习还没开始，可在今日计划选一段补学。";

        string catchUp = missed > 0 ? $"错过的 {missed} 段可稍后补学。" : string.Empty;
        if (!suggestion.IsCurrent)
            return $"下一段 {StudyDayCoordinator.Time(block.StartMinute)} 开始「{block.Title}」，共 {block.Minutes} 分钟。{catchUp}";
        if (suggestion.Minutes == 0)
            return $"「{block.Title}」还剩不到 1 分钟，可以准备下一段了。{catchUp}";

        string end = StudyDayCoordinator.Time(block.StartMinute + block.Minutes);
        return $"「{block.Title}」到 {end}，还能{(block.IsBreak ? "休息" : "学")} {suggestion.Minutes} 分钟。{catchUp}";
    }

    internal static string? StartLabel(StudyRecommendation suggestion) =>
        suggestion is { IsCurrent: true, Minutes: > 0, Block: { } block }
            ? $"{(block.IsBreak ? "开始休息" : "开始专注")} · {suggestion.Minutes} 分钟" : null;

    internal static string StartDuration(StudyRecommendation suggestion) =>
        suggestion.Minutes == 0 ? "剩余不足 1 分钟"
        : suggestion.IsCurrent ? $"剩余 {suggestion.Minutes} 分钟" : $"{suggestion.Minutes} 分钟";
}
