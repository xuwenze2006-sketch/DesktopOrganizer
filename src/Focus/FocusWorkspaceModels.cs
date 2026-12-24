namespace DesktopOrganizer;

internal sealed record FocusTaskItem(string Id, string Title, bool IsCompleted,
    DateTimeOffset CreatedUtc, DateTimeOffset? CompletedUtc = null)
{
    public int Priority { get; init; }
    public DateOnly? DueDate { get; init; }
    public int? EstimatedMinutes { get; init; }
}

internal sealed record FocusPreset(string Id, string Name, int FocusMinutes, int RestMinutes,
    FocusSoundKind FocusSound, FocusSoundKind RestSound, bool IsBuiltIn = false);

internal sealed record FocusWorkspaceState
{
    public int Version { get; init; } = 1;
    public long Revision { get; init; }
    public FocusTaskItem[] Tasks { get; init; } = [];
    public FocusPreset[] Presets { get; init; } = [];
    public string? SelectedTaskId { get; init; }
    public string? SelectedPresetId { get; init; }
    public int FocusMinutes { get; init; } = 25;
    public int RestMinutes { get; init; } = 5;
    public FocusSoundKind FocusSound { get; init; } = FocusSoundKind.SoftChime;
    public FocusSoundKind RestSound { get; init; } = FocusSoundKind.ClearBell;

    public static FocusWorkspaceState CreateDefault() => new()
    {
        Presets =
        [
            new("builtin-25-5", "25 / 5", 25, 5, FocusSoundKind.SoftChime, FocusSoundKind.ClearBell, true),
            new("builtin-45-5", "45 / 5", 45, 5, FocusSoundKind.SoftChime, FocusSoundKind.ClearBell, true),
        ],
        SelectedPresetId = "builtin-25-5",
    };
}

internal enum FocusSessionOutcome { Completed, EarlyEnded, Interrupted }

internal sealed record FocusSessionRecord(string Id, string? TaskId, string? TaskTitle,
    DateTimeOffset StartedUtc, DateOnly StartedLocalDate, TimeSpan StartedOffset,
    DateTimeOffset EndedUtc, int PlannedMinutes, long FocusedTicks, FocusSessionOutcome Outcome)
{
    public string? PlanBlockId { get; init; }
    public string? PlanBlockTitle { get; init; }
}

internal sealed record FocusActiveSession(string Id, string? TaskId, string? TaskTitle,
    DateTimeOffset StartedUtc, DateOnly StartedLocalDate, TimeSpan StartedOffset,
    int PlannedMinutes, long FocusedTicks, DateTimeOffset UpdatedUtc)
{
    public string? PlanBlockId { get; init; }
    public string? PlanBlockTitle { get; init; }
}

internal sealed record FocusCheckpoint
{
    public int Version { get; init; } = 1;
    public long Revision { get; init; }
    public FocusActiveSession? Active { get; init; }
    public FocusSessionRecord[] PendingRecords { get; init; } = [];
    public static FocusCheckpoint Empty => new();
}

internal sealed record FocusWorkspaceLoadResult(FocusWorkspaceState State, FocusCheckpoint Checkpoint,
    bool IsWriteProtected, string? Warning);

internal sealed record FocusHistoryPage(FocusSessionRecord[] Rows, int Total);

internal interface IFocusWorkspaceStore
{
    FocusWorkspaceLoadResult Load();
    void SaveState(FocusWorkspaceState next);
    void SaveCheckpoint(FocusCheckpoint next);
    void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records);
    FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50);
}
