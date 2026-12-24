using System.Globalization;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace DesktopOrganizer;

// All writers cooperate through a named mutex. A revision plus the last-read file hash
// prevents a second cooperating instance from silently losing data. The final hash
// check also detects external changes up to that check; File.Replace is not an OS CAS.
internal sealed class FocusWorkspaceStore : IFocusWorkspaceStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions RecoveryJsonOptions = new(JsonOptions) { RespectRequiredConstructorParameters = true };
    private readonly string _root;
    private readonly string _mutexName;
    private readonly Action<string>? _beforeReplace;
    private FocusWorkspaceLoadResult? _loaded;
    private string? _stateIdentity;
    private string? _checkpointIdentity;

    public FocusWorkspaceStore(string root, Action<string>? beforeReplace = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        _mutexName = "Local\\DesktopOrganizer.Focus." + Convert.ToHexString(
            SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_root.TrimEnd('\\', '/').ToUpperInvariant())));
        _beforeReplace = beforeReplace;
    }

    private string StatePath => Path.Combine(_root, "state.json");
    internal string RootDirectory => _root;
    private string CheckpointPath => Path.Combine(_root, "checkpoint.json");
    private string HistoryDirectory => Path.Combine(_root, "history");

    public FocusWorkspaceLoadResult Load() => Serialized(() =>
    {
        var warnings = new List<string>();
        var state = ReadProtected(StatePath, FocusWorkspaceState.CreateDefault, FocusWorkspaceValidation.State, warnings, out _stateIdentity);
        var checkpoint = ReadProtected(CheckpointPath, () => FocusCheckpoint.Empty, FocusWorkspaceValidation.Checkpoint, warnings,
            out _checkpointIdentity, _stateIdentity is not null ? RecoverFinishedCheckpoint : null);
        if (_stateIdentity is null && (checkpoint.Active is not null || checkpoint.PendingRecords.Length != 0))
            warnings.Add("任务状态缺失，但检查点仍包含会话；已保护原始证据。");
        _loaded = new(state, checkpoint, warnings.Count != 0, warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings));
        return Clone(_loaded);
    });

    public void SaveState(FocusWorkspaceState next) => Serialized(() =>
    {
        EnsureWritable();
        FocusWorkspaceValidation.State(next);
        CheckRevision<FocusWorkspaceState>(StatePath, next.Revision, _loaded!.State.Revision, _stateIdentity, FocusWorkspaceValidation.State);
        _stateIdentity = WriteAtomic(StatePath, next, () => CheckFileIdentity(StatePath, _stateIdentity));
        _loaded = _loaded with { State = Clone(next) };
    });

    public void SaveCheckpoint(FocusCheckpoint next) => Serialized(() =>
    {
        EnsureWritable();
        FocusWorkspaceValidation.Checkpoint(next);
        CheckRevision<FocusCheckpoint>(CheckpointPath, next.Revision, _loaded!.Checkpoint.Revision, _checkpointIdentity, FocusWorkspaceValidation.Checkpoint);
        _checkpointIdentity = WriteAtomic(CheckpointPath, next, () => CheckFileIdentity(CheckpointPath, _checkpointIdentity));
        _loaded = _loaded with { Checkpoint = Clone(next) };
    });

    public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records) => Serialized(() =>
    {
        EnsureWritable();
        foreach (var record in records) FocusWorkspaceValidation.Record(record);
        if (records.Count == 0) return;
        // Appends occur only when a round finishes/recovery runs. Scan all IDs here,
        // never on timer ticks or paged history queries, so an ID cannot move months.
        var months = ReadMonths(null, null);
        var known = new Dictionary<string, FocusSessionRecord>(StringComparer.Ordinal);
        foreach (var item in months.Values.SelectMany(month => month.Records))
            AddUnique(known, item);
        var changed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (known.TryGetValue(record.Id, out var existing))
            {
                if (existing != record) throw new InvalidDataException("相同专注轮次 ID 的历史内容冲突。");
                continue;
            }
            known.Add(record.Id, record);
            var month = Month(record.StartedLocalDate);
            if (!months.TryGetValue(month, out var document)) document = new();
            months[month] = document with { Records = [.. document.Records, record] };
            changed.Add(month);
        }
        // Cross-month operations may partially succeed. The durable checkpoint keeps
        // all pending IDs; retry recognizes successful records and writes the rest.
        foreach (var month in changed.Order(StringComparer.Ordinal))
            WriteAtomic(Path.Combine(HistoryDirectory, month + ".json"), months[month]);
    });

    public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50) => Serialized(() =>
    {
        FocusWorkspaceValidation.Range(fromDate, toDate, skip, take);
        var rows = ReadMonths(fromDate, toDate).Values.SelectMany(month => month.Records)
            .Where(row => (!fromDate.HasValue || row.StartedLocalDate >= fromDate.Value) &&
                          (!toDate.HasValue || row.StartedLocalDate <= toDate.Value))
            .OrderByDescending(row => row.StartedUtc).ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
        var unique = new Dictionary<string, FocusSessionRecord>(StringComparer.Ordinal);
        foreach (var row in rows) AddUnique(unique, row);
        return new FocusHistoryPage(unique.Values.Skip(skip).Take(take).ToArray(), unique.Count);
    });

    private Dictionary<string, FocusHistoryDocument> ReadMonths(DateOnly? from, DateOnly? to)
    {
        var result = new Dictionary<string, FocusHistoryDocument>(StringComparer.Ordinal);
        string[] files;
        string[] backups;
        try
        {
            files = Directory.GetFiles(HistoryDirectory, "*.json");
            backups = Directory.GetFiles(HistoryDirectory, "*.json.bak");
        }
        catch (DirectoryNotFoundException)
        {
            if (ExistsWithAccessCheck(HistoryDirectory) || ExistsWithAccessCheck(_root) && !Directory.Exists(_root))
                throw new IOException("历史目录被文件占用。");
            return result;
        }
        foreach (var file in files)
        {
            var month = Path.GetFileNameWithoutExtension(file);
            if (!DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException("历史月份文件名无效：" + month);
            if (from.HasValue && string.CompareOrdinal(month, Month(from.Value)) < 0 ||
                to.HasValue && string.CompareOrdinal(month, Month(to.Value)) > 0) continue;
            var document = ReadDocument<FocusHistoryDocument>(File.ReadAllBytes(file), FocusWorkspaceValidation.History);
            if (document.Records.Any(record => Month(record.StartedLocalDate) != month))
                throw new InvalidDataException("历史记录的开始月份与文件不符。");
            result.Add(month, document);
        }
        // A missing main file with a backup must not be mistaken for an empty month.
        foreach (var backup in backups)
        {
            var primary = backup[..^4];
            var month = Path.GetFileNameWithoutExtension(primary);
            if ((!from.HasValue || string.CompareOrdinal(month, Month(from.Value)) >= 0) &&
                (!to.HasValue || string.CompareOrdinal(month, Month(to.Value)) <= 0) && !File.Exists(primary))
                throw new InvalidDataException("历史主文件缺失，备份仍在：" + month);
        }
        return result;
    }

    private static void AddUnique(Dictionary<string, FocusSessionRecord> known, FocusSessionRecord record)
    {
        if (known.TryGetValue(record.Id, out var previous))
        {
            if (previous != record) throw new InvalidDataException("历史包含冲突的专注轮次 ID。");
        }
        else known.Add(record.Id, record);
    }

    // Recover only a fully written settlement that can be tied to the preceding
    // active round. An isolated backup cannot tell us how the round ended.
    private byte[]? RecoverFinishedCheckpoint()
    {
        const string prefix = ".checkpoint.json.";
        var candidates = Directory.GetFiles(_root, prefix + "*.tmp");
        if (candidates.Length != 1) return null;
        var candidate = candidates[0];
        var name = Path.GetFileNameWithoutExtension(candidate);
        var backup = CheckpointPath + ".bak";
        if (name.Length != prefix.Length + 32 || !name.StartsWith(prefix, StringComparison.Ordinal) ||
            !Guid.TryParseExact(name.AsSpan(prefix.Length), "N", out _) ||
            ((File.GetAttributes(candidate) | File.GetAttributes(backup)) &
             (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return null;

        var backupBytes = File.ReadAllBytes(backup);
        var previous = ReadDocument<FocusCheckpoint>(backupBytes, FocusWorkspaceValidation.Checkpoint, RecoveryJsonOptions);
        var bytes = File.ReadAllBytes(candidate);
        var next = ReadDocument<FocusCheckpoint>(bytes, FocusWorkspaceValidation.Checkpoint, RecoveryJsonOptions);
        if (previous.Active is not { } active || previous.PendingRecords.Length != 0 ||
            next.Revision <= 0 || next.Revision - 1 != previous.Revision ||
            next.Active is not null || next.PendingRecords is not [var record]) return null;
        if (record.Id != active.Id || record.TaskId != active.TaskId || record.TaskTitle != active.TaskTitle ||
            record.PlanBlockId != active.PlanBlockId || record.PlanBlockTitle != active.PlanBlockTitle ||
            record.StartedUtc != active.StartedUtc || record.StartedLocalDate != active.StartedLocalDate ||
            record.StartedOffset != active.StartedOffset || record.PlannedMinutes != active.PlannedMinutes ||
            record.EndedUtc < active.UpdatedUtc || record.FocusedTicks < active.FocusedTicks ||
            record.Outcome == FocusSessionOutcome.Completed && record.FocusedTicks != TimeSpan.FromMinutes(active.PlannedMinutes).Ticks)
            return null;

        foreach (var month in ReadMonths(null, null).Values)
            if (month.Records.Any(existing => existing.Id == record.Id && existing != record))
                throw new InvalidDataException("待恢复的专注轮次与历史记录冲突。");

        // The cooperating writers share the store mutex. Move without overwrite
        // so a primary created since the missing-file check always wins.
        _beforeReplace?.Invoke(CheckpointPath);
        CheckFileIdentity(StatePath, _stateIdentity);
        CheckFileIdentity(backup, Identity(backupBytes));
        CheckFileIdentity(candidate, Identity(bytes));
        File.Move(candidate, CheckpointPath);
        return bytes;
    }

    private static T ReadProtected<T>(string path, Func<T> fallback, Action<T> validate, List<string> warnings,
        out string? identity, Func<byte[]?>? recoverMissing = null)
    {
        identity = null;
        try
        {
            byte[] bytes;
            try { bytes = File.ReadAllBytes(path); }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                // Attribute/open APIs propagate access-denied rather than treating it
                // as a first run (File.Exists would silently return false).
                if (!ExistsWithAccessCheck(path + ".bak"))
                {
                    var parent = Path.GetDirectoryName(path);
                    while (parent is not null && !ExistsWithAccessCheck(parent)) parent = Path.GetDirectoryName(parent);
                    if (parent is not null) _ = Directory.GetFileSystemEntries(parent);
                    return fallback();
                }
                bytes = recoverMissing?.Invoke() ?? throw new InvalidDataException("主文件缺失但备份仍在。");
            }
            var result = ReadDocument(bytes, validate);
            identity = Identity(bytes);
            return result;
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            warnings.Add(Path.GetFileName(path) + "：" + exception.Message + " 原文件保留，禁止覆盖。");
            return fallback();
        }
    }

    private static T ReadDocument<T>(byte[] bytes, Action<T> validate, JsonSerializerOptions? options = null)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Object ||
                !document.RootElement.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var number) || number != 1)
                throw new InvalidDataException("不支持或缺失的数据版本。");
            string[] required = typeof(T) == typeof(FocusWorkspaceState)
                ? ["Revision", "Tasks", "Presets", "SelectedTaskId", "SelectedPresetId", "FocusMinutes", "RestMinutes", "FocusSound", "RestSound"]
                : typeof(T) == typeof(FocusCheckpoint) ? ["Revision", "Active", "PendingRecords"] : ["Records"];
            if (required.Any(name => !document.RootElement.TryGetProperty(name, out _)))
                throw new InvalidDataException("必要数据字段缺失。");
            var result = JsonSerializer.Deserialize<T>(bytes, options ?? JsonOptions) ?? throw new InvalidDataException("数据为空。");
            validate(result);
            return result;
        }
        catch (JsonException exception) { throw new InvalidDataException("数据格式无效。", exception); }
        catch (ArgumentException exception) { throw new InvalidDataException("数据字段超出有效范围。", exception); }
    }

    private void CheckRevision<T>(string path, long nextRevision, long loadedRevision, string? expectedIdentity, Action<T> validate)
    {
        if (nextRevision <= 0 || nextRevision != loadedRevision + 1)
            throw new InvalidDataException("必须基于当前版本递增一次保存，迟到的旧写入已拒绝。");
        if (!File.Exists(path))
        {
            if (expectedIdentity is not null || Directory.Exists(path) || File.Exists(path + ".bak"))
                throw new IOException("数据文件身份已变化，重新读取后再保存。");
            return;
        }
        var bytes = File.ReadAllBytes(path);
        _ = ReadDocument(bytes, validate);
        if (Identity(bytes) != expectedIdentity)
            throw new IOException("数据已由其他实例或外部程序修改，重新读取后再保存。");
    }

    private static void CheckFileIdentity(string path, string? expectedIdentity)
    {
        byte[]? bytes = null;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { }
        if ((bytes is null ? null : Identity(bytes)) != expectedIdentity ||
            bytes is null && ExistsWithAccessCheck(path + ".bak"))
            throw new IOException("最终替换前数据文件身份已变化，原文件保留；重新读取后再保存。");
    }

    private string WriteAtomic<T>(string path, T value, Action? verifyBeforeReplace = null)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        var replacingCheckpoint = false;
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            _beforeReplace?.Invoke(path);
            // Named mutex excludes cooperating writers. Arbitrary external writers
            // can still race after this last check: Windows File.Replace has no
            // compare-and-swap argument. Keep the checked interval as small as possible.
            verifyBeforeReplace?.Invoke();
            if (File.Exists(path))
            {
                replacingCheckpoint = path == CheckpointPath;
                File.Replace(temporary, path, path + ".bak");
            }
            else File.Move(temporary, path);
            // Keep the identity of OUR bytes, rather than adopting an external write
            // that might arrive immediately after replacement.
            return Identity(bytes);
        }
        finally
        {
            // A partial replacement may already have moved the primary to .bak.
            // Keep the flushed candidate for recovery if the primary disappeared.
            if (File.Exists(temporary) && (!replacingCheckpoint || ExistsWithAccessCheck(path))) File.Delete(temporary);
        }
    }

    private void EnsureWritable()
    {
        if (_loaded is null) _ = Load();
        if (_loaded!.IsWriteProtected) throw new InvalidDataException(_loaded.Warning);
    }

    private T Serialized<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, _mutexName);
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { /* Re-read/identity checks still apply. */ }
        try { return action(); }
        finally { mutex.ReleaseMutex(); }
    }

    private void Serialized(Action action) => Serialized(() => { action(); return true; });
    private static string Identity(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static bool ExistsWithAccessCheck(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) { return false; }
    }
    private static string Month(DateOnly date) => date.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    private static bool IsStorageFailure(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or NotSupportedException;
    private static FocusWorkspaceState Clone(FocusWorkspaceState state) => state with { Tasks = [.. state.Tasks], Presets = [.. state.Presets] };
    private static FocusCheckpoint Clone(FocusCheckpoint checkpoint) => checkpoint with { PendingRecords = [.. checkpoint.PendingRecords] };
    private static FocusWorkspaceLoadResult Clone(FocusWorkspaceLoadResult loaded) => loaded with { State = Clone(loaded.State), Checkpoint = Clone(loaded.Checkpoint) };

    internal sealed record FocusHistoryDocument
    {
        public int Version { get; init; } = 1;
        public FocusSessionRecord[] Records { get; init; } = [];
    }
}

internal sealed class MemoryFocusWorkspaceStore : IFocusWorkspaceStore
{
    private readonly object _gate = new();
    private FocusWorkspaceState _state = FocusWorkspaceState.CreateDefault();
    private FocusCheckpoint _checkpoint = FocusCheckpoint.Empty;
    private readonly Dictionary<string, FocusSessionRecord> _history = new(StringComparer.Ordinal);

    public FocusWorkspaceLoadResult Load()
    {
        lock (_gate) return new(_state with { Tasks = [.. _state.Tasks], Presets = [.. _state.Presets] },
            _checkpoint with { PendingRecords = [.. _checkpoint.PendingRecords] }, false, null);
    }

    public void SaveState(FocusWorkspaceState next)
    {
        lock (_gate)
        {
            FocusWorkspaceValidation.State(next);
            if (next.Revision != _state.Revision + 1) throw new InvalidDataException("状态版本已过期。");
            _state = next with { Tasks = [.. next.Tasks], Presets = [.. next.Presets] };
        }
    }

    public void SaveCheckpoint(FocusCheckpoint next)
    {
        lock (_gate)
        {
            FocusWorkspaceValidation.Checkpoint(next);
            if (next.Revision != _checkpoint.Revision + 1) throw new InvalidDataException("检查点版本已过期。");
            _checkpoint = next with { PendingRecords = [.. next.PendingRecords] };
        }
    }

    public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records)
    {
        lock (_gate)
        {
            var next = new Dictionary<string, FocusSessionRecord>(_history, StringComparer.Ordinal);
            foreach (var record in records)
            {
                FocusWorkspaceValidation.Record(record);
                if (next.TryGetValue(record.Id, out var previous) && previous != record)
                    throw new InvalidDataException("相同专注轮次 ID 的历史内容冲突。");
                next[record.Id] = record;
            }
            foreach (var pair in next) _history[pair.Key] = pair.Value;
        }
    }

    public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50)
    {
        lock (_gate)
        {
            FocusWorkspaceValidation.Range(fromDate, toDate, skip, take);
            var rows = _history.Values.Where(row => (!fromDate.HasValue || row.StartedLocalDate >= fromDate.Value) &&
                (!toDate.HasValue || row.StartedLocalDate <= toDate.Value)).OrderByDescending(row => row.StartedUtc)
                .ThenBy(row => row.Id, StringComparer.Ordinal).ToArray();
            return new(rows.Skip(skip).Take(take).ToArray(), rows.Length);
        }
    }
}

internal static class FocusWorkspaceValidation
{
    public static void State(FocusWorkspaceState state)
    {
        Require(state.Version == 1 && state.Revision >= 0, "状态版本无效。");
        Require(state.Tasks is not null && state.Presets is not null, "任务或方案集合缺失。");
        Unique(state.Tasks!.Select(task => task?.Id));
        foreach (var task in state.Tasks)
        {
            Require(task is not null && !string.IsNullOrWhiteSpace(task.Title), "任务标题无效。");
            Require(task!.Priority is >= 0 and <= 2 && task.EstimatedMinutes is not (< 1 or > 1440), "任务排程信息无效。");
            Require(task!.CreatedUtc != default && task.CreatedUtc.Offset == TimeSpan.Zero &&
                task.IsCompleted == task.CompletedUtc.HasValue && (!task.CompletedUtc.HasValue ||
                    task.CompletedUtc.Value.Offset == TimeSpan.Zero && task.CompletedUtc >= task.CreatedUtc), "任务完成时间无效。");
        }
        Unique(state.Presets!.Select(preset => preset?.Id));
        foreach (var preset in state.Presets)
        {
            Require(preset is not null && !string.IsNullOrWhiteSpace(preset.Name), "方案名称无效。");
            Settings(preset!.FocusMinutes, preset.RestMinutes, preset.FocusSound, preset.RestSound);
        }
        Require(state.SelectedTaskId is null || state.Tasks.Any(task => task.Id == state.SelectedTaskId), "选中任务不存在。");
        Require(state.SelectedPresetId is null || state.Presets.Any(preset => preset.Id == state.SelectedPresetId), "选中方案不存在。");
        Settings(state.FocusMinutes, state.RestMinutes, state.FocusSound, state.RestSound);
    }

    public static void Checkpoint(FocusCheckpoint checkpoint)
    {
        Require(checkpoint.Version == 1 && checkpoint.Revision >= 0 && checkpoint.PendingRecords is not null, "检查点版本或集合无效。");
        Unique(checkpoint.PendingRecords!.Select(record => record?.Id));
        foreach (var record in checkpoint.PendingRecords) Record(record);
        if (checkpoint.Active is not { } active) return;
        Metadata(active.Id, active.TaskId, active.TaskTitle, active.StartedUtc, active.StartedLocalDate, active.StartedOffset,
            active.PlannedMinutes, active.FocusedTicks, active.UpdatedUtc);
        PlanBlock(active.PlanBlockId, active.PlanBlockTitle);
        Require(!checkpoint.PendingRecords.Any(record => record.Id == active.Id), "活动轮次不能同时为待写记录。");
    }

    public static void Record(FocusSessionRecord record)
    {
        Require(record is not null, "历史记录为空。");
        Metadata(record!.Id, record.TaskId, record.TaskTitle, record.StartedUtc, record.StartedLocalDate,
            record.StartedOffset, record.PlannedMinutes, record.FocusedTicks, record.EndedUtc);
        PlanBlock(record.PlanBlockId, record.PlanBlockTitle);
        Require(Enum.IsDefined(record.Outcome), "历史结果无效。");
    }

    public static void History(FocusWorkspaceStore.FocusHistoryDocument document)
    {
        Require(document.Version == 1 && document.Records is not null, "历史版本或集合无效。");
        Unique(document.Records!.Select(record => record?.Id));
        foreach (var record in document.Records) Record(record);
    }

    public static void Range(DateOnly? from, DateOnly? to, int skip, int take)
    {
        if (skip < 0 || take is < 1 or > 50 || from.HasValue && to.HasValue && from > to)
            throw new ArgumentOutOfRangeException(nameof(take), "历史查询范围或分页无效，每页最多 50 条。");
    }

    private static void Metadata(string id, string? taskId, string? title, DateTimeOffset started,
        DateOnly date, TimeSpan offset, int minutes, long ticks, DateTimeOffset ended)
    {
        Require(!string.IsNullOrWhiteSpace(id) && (taskId is null && title is null ||
            !string.IsNullOrWhiteSpace(taskId) && !string.IsNullOrWhiteSpace(title)), "专注轮次或任务快照无效。");
        Require(started != default && started.Offset == TimeSpan.Zero && ended.Offset == TimeSpan.Zero && ended >= started,
            "专注起止时间无效。");
        Require(offset >= TimeSpan.FromHours(-14) && offset <= TimeSpan.FromHours(14) && offset.Ticks % TimeSpan.TicksPerMinute == 0,
            "专注时区偏移无效。");
        Require(DateOnly.FromDateTime(started.ToOffset(offset).DateTime) == date, "专注开始日期与时区不一致。");
        Require(minutes is >= 1 and <= 180 && ticks >= 0 && ticks <= TimeSpan.FromMinutes(minutes).Ticks,
            "专注时长无效。");
    }

    private static void PlanBlock(string? id, string? title) =>
        Require(id is null && title is null || !string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(title),
            "专注轮次的学习计划关联不完整。");

    private static void Settings(int focus, int rest, FocusSoundKind focusSound, FocusSoundKind restSound) =>
        Require(focus is >= 1 and <= 180 && rest is >= 1 and <= 180 && Enum.IsDefined(focusSound) && Enum.IsDefined(restSound), "时长或音色无效。");

    private static void Unique(IEnumerable<string?> ids)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in ids) Require(!string.IsNullOrWhiteSpace(id) && seen.Add(id), "ID 缺失或重复。");
    }

    private static void Require([DoesNotReturnIf(false)] bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
