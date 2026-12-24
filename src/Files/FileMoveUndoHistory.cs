namespace DesktopOrganizer;

internal enum FileMoveUndoStatus
{
    Unavailable,
    Candidate,
    Pending,
    Undone,
    Missing,
    Replaced,
    Superseded,
    NeedsReview
}

/// <summary>按账本追加顺序建立只读视图。仅在加载或落盘后发布，不读取磁盘上的用户文件。</summary>
internal sealed class FileMoveUndoHistory
{
    private const int Capacity = 20;
    private readonly Dictionary<string, FileMoveUndoStatus> _status = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<FileOperationJournalEntry> Entries { get; }
    public IReadOnlyList<FileOperationJournalEntry> Candidates { get; }
    public FileOperationJournalEntry? Next => Candidates.FirstOrDefault();
    public FileMoveUndoStatus StatusOf(string id) => _status.GetValueOrDefault(id);

    public FileMoveUndoHistory(IReadOnlyList<FileOperationJournalEntry> entries)
    {
        Entries = entries;
        var moves = new Dictionary<string, FileOperationJournalEntry>(StringComparer.OrdinalIgnoreCase);
        var valid = new List<FileOperationJournalEntry>();
        foreach (var entry in entries)
        {
            if (entry.Kind == FileOperationJournalKind.MoveIntoFolder &&
                entry.State == FileOperationJournalState.Succeeded)
            {
                if (FileMoveUndoReplay.IsValidMove(entry))
                {
                    moves[entry.Id] = entry;
                    valid.Add(entry);
                }
                else
                    _status[entry.Id] = FileMoveUndoStatus.NeedsReview;
            }
            else if (entry.Kind == FileOperationJournalKind.UndoMove &&
                     entry.UndoOfEntryId is { Length: > 0 } id)
            {
                if (!moves.TryGetValue(id, out var move) || !FileMoveUndoReplay.References(entry, move))
                {
                    _status.TryAdd(id, FileMoveUndoStatus.NeedsReview);
                    continue;
                }

                // 已核实的成功撤销不能被后续失败或重复引用重新放行。
                if (StatusOf(id) != FileMoveUndoStatus.Undone && AttemptStatus(entry, move) is { } status)
                    _status[id] = status;
            }
        }

        // 先限定最近 20 次有效移动。撤销、失效或再次占用同一目标不会补入更早的记录。
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<FileOperationJournalEntry>();
        foreach (var move in valid.TakeLast(Capacity).Reverse())
        {
            bool newest = destinations.Add(move.DestinationPath!);
            if (_status.ContainsKey(move.Id))
                continue;
            _status[move.Id] = newest ? FileMoveUndoStatus.Candidate : FileMoveUndoStatus.Superseded;
            if (newest)
                candidates.Add(move);
        }
        Candidates = candidates;
    }

    private static FileMoveUndoStatus? AttemptStatus(
        FileOperationJournalEntry undo, FileOperationJournalEntry move) => undo.State switch
    {
        FileOperationJournalState.Queued or FileOperationJournalState.Running => FileMoveUndoStatus.Pending,
        FileOperationJournalState.Succeeded => FileMoveUndoReplay.Matches(undo, move)
            ? FileMoveUndoStatus.Undone : FileMoveUndoStatus.NeedsReview,
        FileOperationJournalState.Uncertain => FileMoveUndoStatus.NeedsReview,
        FileOperationJournalState.Failed when undo.ErrorCode == "DestinationMissing" => FileMoveUndoStatus.Missing,
        FileOperationJournalState.Failed when undo.ErrorCode == "DestinationChanged" => FileMoveUndoStatus.Replaced,
        _ => null
    };
}
