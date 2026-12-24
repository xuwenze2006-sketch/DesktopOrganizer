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
    private readonly HashSet<string> _conflicts = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, FileMoveUndoStatus> _status = new(StringComparer.OrdinalIgnoreCase);

    public bool HasConflictingEvidence(string id) => _conflicts.Contains(id);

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
                {
                    _conflicts.Add(entry.Id);
                    _status[entry.Id] = FileMoveUndoStatus.NeedsReview;
                }
            }
            else if (entry.Kind == FileOperationJournalKind.UndoMove &&
                     entry.UndoOfEntryId is { Length: > 0 } id)
            {
                if (!moves.TryGetValue(id, out var move) || !FileMoveUndoReplay.References(entry, move))
                {
                    _conflicts.Add(entry.Id);
                    _status.TryAdd(id, FileMoveUndoStatus.NeedsReview);
                    continue;
                }

                if (entry.State == FileOperationJournalState.Succeeded && !FileMoveUndoReplay.Matches(entry, move))
                    _conflicts.Add(entry.Id);

                // 已核实的成功撤销不能被后续失败或重复引用重新放行。
                if (StatusOf(id) != FileMoveUndoStatus.Undone && AttemptStatus(entry, move) is { } status)
                    _status[id] = status;
            }
        }

        // 先限定最近 20 次有效移动。撤销、失效或再次占用同一目标不会补入更早的记录。
        var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var originals = new HashSet<(string Path, string Identity)>();
        var candidates = new List<FileOperationJournalEntry>();
        foreach (var move in valid.TakeLast(Capacity).Reverse())
        {
            // 两个集合都要更新，即使最新一条已经撤销。不同原路径的硬链接不能仅凭身份互相淘汰。
            bool latestDestination = destinations.Add(move.DestinationPath!);
            bool latestOriginal = originals.Add(FileMoveUndoReplay.OriginalKey(move));
            bool newest = latestDestination && latestOriginal;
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
        FileOperationJournalState.Failed when undo.ErrorCode == nameof(UndoMoveCompletionKind.DestinationMissing)
            => FileMoveUndoStatus.Missing,
        FileOperationJournalState.Failed when undo.ErrorCode == nameof(UndoMoveCompletionKind.DestinationChanged)
            => FileMoveUndoStatus.Replaced,
        _ => null
    };
}

internal readonly record struct FileMoveUndoAvailability(
    FileMoveUndoHistory History, bool Busy, string? ProtectionWarning)
{
    public bool IsProtected => !string.IsNullOrWhiteSpace(ProtectionWarning);
    public bool CanUndo => !IsProtected && !Busy && History.Next != null;

    public string Hint => IsProtected ? "操作账本处于保护状态，请在操作中心核对"
        : Busy ? "已有文件操作正在进行，请完成后再撤销"
        : History.Next is { } next
            ? $"撤销：把“{Path.GetFileName(next.SourcePath)}”移回原位置\n{next.SourcePath}\n执行时重新核验文件身份和原位置"
            : "当前没有可撤销的真实文件移动";

    public string DescribeMove(string id) => History.StatusOf(id) switch
    {
        FileMoveUndoStatus.Undone => "已成功撤销，不可再次撤销",
        FileMoveUndoStatus.Missing => "原记录路径找不到项目，已移出候选",
        FileMoveUndoStatus.Replaced => "移动后的项目已被替换，已移出候选",
        FileMoveUndoStatus.Superseded => "已有后续移动，已移出候选",
        FileMoveUndoStatus.NeedsReview => "撤销证据不足，需人工核对",
        FileMoveUndoStatus.Pending when IsProtected => "账本保护中，需人工核对",
        FileMoveUndoStatus.Pending => "正在撤销，请勿重复发起",
        FileMoveUndoStatus.Candidate when IsProtected => "账本保护中，暂不可撤销",
        FileMoveUndoStatus.Candidate when Busy => "正在处理文件，暂不可撤销",
        FileMoveUndoStatus.Candidate when History.Next?.Id == id => "下一项撤销（执行时重新核验）",
        FileMoveUndoStatus.Candidate => "后续撤销候选（按顺序撤销）",
        _ => "当前不在撤销候选中"
    };
}
