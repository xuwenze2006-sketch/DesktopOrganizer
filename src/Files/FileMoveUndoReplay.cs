namespace DesktopOrganizer;

/// <summary>只用账本证据决定哪些撤销可以补回。实际文件身份由调用方另行核验。</summary>
internal static class FileMoveUndoReplay
{
    internal readonly record struct Request(
        FileOperationJournalEntry Undo, FileOperationJournalEntry Move, bool Superseded);

    public static bool IsValidMove(FileOperationJournalEntry? move) =>
        move is { Kind: FileOperationJournalKind.MoveIntoFolder, State: FileOperationJournalState.Succeeded } &&
        !string.IsNullOrWhiteSpace(move.ExpectedIdentity) &&
        MatchesIdentity(move.ResultIdentity, move.ExpectedIdentity) &&
        Path.IsPathFullyQualified(move.SourcePath ?? "") &&
        Path.IsPathFullyQualified(move.DestinationPath ?? "") &&
        !string.Equals(move.SourcePath, move.DestinationPath, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(Path.GetFileName(move.DestinationPath)) &&
        !string.IsNullOrWhiteSpace(Path.GetFileName(move.SourcePath)) &&
        MatchesName(move.DisplayName, move.SourcePath!);

    public static bool Matches(FileOperationJournalEntry undo, FileOperationJournalEntry? move) =>
        undo.State == FileOperationJournalState.Succeeded && References(undo, move) &&
        MatchesIdentity(undo.ResultIdentity, undo.ExpectedIdentity!);

    public static bool References(FileOperationJournalEntry undo, FileOperationJournalEntry? move) =>
        undo.Kind == FileOperationJournalKind.UndoMove && move != null && IsValidMove(move) &&
        string.Equals(undo.UndoOfEntryId, move.Id, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(undo.SourcePath, move.DestinationPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(undo.DestinationPath, move.SourcePath, StringComparison.OrdinalIgnoreCase) &&
        MatchesName(undo.DisplayName, move.SourcePath!) &&
        string.Equals(undo.ExpectedIdentity, move.ExpectedIdentity, StringComparison.Ordinal);

    // 兼容早期缺少显示名或结果身份的记录，不用矛盾的值覆盖原文件信息。
    private static bool MatchesName(string? name, string path) =>
        string.IsNullOrWhiteSpace(name) ||
        string.Equals(name, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase);

    private static bool MatchesIdentity(string? result, string expected) =>
        string.IsNullOrWhiteSpace(result) || string.Equals(result, expected, StringComparison.Ordinal);

    internal static (string Path, string Identity) OriginalKey(FileOperationJournalEntry move) =>
        (move.SourcePath!.ToUpperInvariant(), move.ExpectedIdentity!);

    public static IEnumerable<Request> Pending(
        IReadOnlyList<FileOperationJournalEntry> entries, IReadOnlySet<string> processed)
    {
        var moves = new Dictionary<string, FileOperationJournalEntry>(StringComparer.OrdinalIgnoreCase);
        var pending = new List<Request>();
        var latest = new Dictionary<(string Path, string Identity), string>();
        // 账本按操作追加。已处理的后一次撤销也能使前一次待补回失效，不能按系统时间排序。
        foreach (var entry in entries)
        {
            if (entry.Kind == FileOperationJournalKind.MoveIntoFolder)
            {
                moves[entry.Id] = entry;
                continue;
            }
            if (entry.Kind != FileOperationJournalKind.UndoMove ||
                !moves.TryGetValue(entry.UndoOfEntryId ?? "", out var move) || !Matches(entry, move))
                continue;

            latest[OriginalKey(move)] = entry.Id;
            if (entry.UndoLayoutReplayVersion == 1 && !processed.Contains(entry.Id) && move.LayoutSnapshot != null)
                pending.Add(new(entry, move, false));
        }

        foreach (var request in pending)
            yield return request with { Superseded = latest[OriginalKey(request.Move)] != request.Undo.Id };
    }
}
