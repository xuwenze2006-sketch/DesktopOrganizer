using System.Globalization;
using System.Security.Cryptography;

namespace DesktopOrganizer;

internal sealed class DailyStudyPlanStore
{
    private sealed record Document(int Version, DailyStudyPlan Plan);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        RespectRequiredConstructorParameters = true
    };
    private readonly string? _root;
    private readonly string? _mutexName;
    private readonly object _gate = new();
    private readonly Dictionary<DateOnly, DailyStudyPlan> _memory = [];
    private readonly Dictionary<DateOnly, string?> _readIdentity = [];

    public DailyStudyPlanStore(string? root)
    {
        if (root is null) return;
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        _mutexName = "Local\\DesktopOrganizer.StudyPlan." + Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(_root).ToUpperInvariant())));
    }

    public DailyStudyPlan Load(DateOnly date) => Serialized(() =>
    {
        if (date == default) throw new InvalidDataException("学习计划的日期无效。");
        if (_root is null) return _memory.TryGetValue(date, out var cached) ? Copy(cached) : DailyStudyPlan.Empty(date);
        var snapshot = Read(date);
        _readIdentity[date] = snapshot.Identity;
        return snapshot.Plan;
    });

    public DailyStudyPlan Save(DailyStudyPlan next, long expectedRevision) => Serialized(() =>
    {
        DailyStudyPlanner.Validate(next);
        if (expectedRevision != next.Revision || expectedRevision == long.MaxValue)
            throw new InvalidDataException("草稿版本无效，请重新打开今日计划。");
        var saved = Copy(next) with { Revision = expectedRevision + 1 };
        string? identity = null;
        DailyStudyPlan current;
        if (_root is null)
            current = _memory.GetValueOrDefault(next.Date) ?? DailyStudyPlan.Empty(next.Date);
        else
        {
            var snapshot = Read(next.Date);
            current = snapshot.Plan;
            identity = snapshot.Identity;
            if (_readIdentity.TryGetValue(next.Date, out var previous) && previous != identity)
                throw new InvalidDataException("学习计划已更改，请重新读取后再采用草稿。");
        }
        if (current.Revision != expectedRevision)
            throw new InvalidDataException("学习计划已更新，这份草稿已过期。");

        if (_root is null) _memory[next.Date] = saved;
        else _readIdentity[next.Date] = WriteAtomic(saved, identity);
        return Copy(saved);
    });

    private string FilePath(DateOnly date) =>
        Path.Combine(_root!, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".json");

    private (DailyStudyPlan Plan, string? Identity) Read(DateOnly date)
    {
        string path = FilePath(date);
        byte[]? bytes = ReadPrimary(path);
        if (bytes is null) return (DailyStudyPlan.Empty(date), null);
        try
        {
            var document = JsonSerializer.Deserialize<Document>(bytes, JsonOptions);
            if (document is not { Version: 1 } || document.Plan is null || document.Plan.Date != date ||
                document.Plan.Revision <= 0) throw new InvalidDataException("日期或文件版本无效。");
            DailyStudyPlanner.Validate(document.Plan);
            return (document.Plan, Hash(bytes));
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException)
        {
            throw new InvalidDataException("当日学习计划损坏，原文件已保留。" + ex.Message, ex);
        }
    }

    private static byte[]? ReadPrimary(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            try { _ = File.GetAttributes(path + ".bak"); }
            catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException) { return null; }
            throw new InvalidDataException("当日学习计划缺失但备份仍在，原备份已保留。", error);
        }
    }

    private string WriteAtomic(DailyStudyPlan saved, string? expectedIdentity)
    {
        string path = FilePath(saved.Date);
        Directory.CreateDirectory(_root!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, saved), JsonOptions);
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(true);
            }
            byte[]? current = ReadPrimary(path);
            if ((current is null ? null : Hash(current)) != expectedIdentity)
                throw new IOException("写入前学习计划发生变化，原文件已保留。");
            if (current is null) File.Move(temporary, path);
            else File.Replace(temporary, path, path + ".bak");
            return Hash(bytes);
        }
        finally
        {
            // Keep a flushed candidate if Windows moved the previous primary to its backup before failing.
            if (File.Exists(temporary) && (!File.Exists(path + ".bak") || File.Exists(path))) File.Delete(temporary);
        }
    }

    private T Serialized<T>(Func<T> action)
    {
        lock (_gate)
        {
            if (_mutexName is null) return action();
            using var mutex = new Mutex(false, _mutexName);
            try { mutex.WaitOne(); }
            catch (AbandonedMutexException) { /* The caller revalidates the primary before writing. */ }
            try { return action(); }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static DailyStudyPlan Copy(DailyStudyPlan plan) => plan with
    {
        Windows = plan.Windows.OrderBy(window => window.StartMinute).ToArray(),
        Blocks = plan.Blocks.OrderBy(block => block.StartMinute).ToArray(),
        Unscheduled = [.. plan.Unscheduled]
    };
}
