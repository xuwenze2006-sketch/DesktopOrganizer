namespace DesktopOrganizer;

internal sealed class StudyReminderChoiceStore(string? root)
{
    private sealed record Document(int Version, StudyReminderDecisions Decisions);
    internal const int MaxFileBytes = 4 * 1024 * 1024;
    private static readonly JsonSerializerOptions Options = new() { RespectRequiredConstructorParameters = true };
    private static readonly object Gate = new();
    private readonly string? _path = root is null ? null : Path.Combine(Path.GetFullPath(root), "study-reminder-choices.json");
    private byte[]? _lastBytes;
    private bool _hasSnapshot;

    public StudyReminderDecisions? Load()
    {
        lock (Gate)
        {
            byte[]? bytes = ReadBytes();
            var decisions = Decode(bytes);
            _lastBytes = bytes;
            _hasSnapshot = true;
            return decisions;
        }
    }

    public void Save(StudyReminderDecisions decisions)
    {
        Validate(decisions);
        // Each block has more than 64 bytes of field names and JSON delimiters.
        // Bound the input before allocating the encoded document, then check its exact size.
        long minimumBytes = 0;
        foreach (StudyBlock block in decisions.Dismissed) minimumBytes += MinimumBlockBytes(block);
        if (decisions.Snoozed is { } snoozed) minimumBytes += MinimumBlockBytes(snoozed);
        CheckSize(minimumBytes);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(new Document(1, decisions), Options);
        CheckSize(bytes.LongLength);
        lock (Gate)
        {
            if (_path is not null)
            {
                byte[]? current = ReadBytes();
                if (!_hasSnapshot || (current is null) != (_lastBytes is null) || !current.AsSpan().SequenceEqual(_lastBytes))
                {
                    Decode(current);
                    if (_hasSnapshot) throw new IOException("学习提醒选择已在其他位置更改，请重新读取。");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(bytes);
                        output.Flush(flushToDisk: true);
                    }
                    if (current is null) File.Move(temporary, _path);
                    else File.Replace(temporary, _path, null);
                }
                finally { File.Delete(temporary); }
            }
            _lastBytes = bytes;
            _hasSnapshot = true;
        }
    }

    private byte[]? ReadBytes()
    {
        if (_path is null) return _lastBytes;
        try
        {
            using var input = File.OpenRead(_path);
            long length = input.Length;
            CheckSize(length);
            var bytes = new byte[(int)length];
            input.ReadExactly(bytes);
            return bytes;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static long MinimumBlockBytes(StudyBlock block) =>
        64L + block.Id.Length + block.Title.Length + (block.TaskId?.Length ?? 0);

    private static void CheckSize(long bytes)
    {
        if (bytes > MaxFileBytes) throw new InvalidDataException("学习提醒选择超过 4 MiB，原文件已保留。");
    }

    private static StudyReminderDecisions? Decode(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            var doc = JsonSerializer.Deserialize<Document>(bytes, Options);
            if (doc is not { Version: 1 }) throw new InvalidDataException("无法识别学习提醒选择的版本。");
            Validate(doc.Decisions);
            return doc.Decisions;
        }
        catch (JsonException ex) { throw new InvalidDataException("学习提醒选择文件损坏，原文件已保留。", ex); }
    }

    private static void Validate(StudyReminderDecisions? value)
    {
        if (value is null || value.Date == default || value.Dismissed is null ||
            value.Dismissed.Any(block => !ValidBlock(block)) ||
            (value.Snoozed is null) != (value.SnoozedUntil is null) ||
            (value.Snoozed is { } snoozed && (!ValidBlock(snoozed) || value.Dismissed.Contains(snoozed))) ||
            (value.SnoozedUntil is { } due && DateOnly.FromDateTime(due.DateTime).DayNumber - value.Date.DayNumber is < 0 or > 1))
            throw new InvalidDataException("学习提醒选择内容无效，原文件已保留。");
    }

    private static bool ValidBlock(StudyBlock? block) =>
        block is { HasStarted: false, StartPending: false, Minutes: >= 1 and <= 180, StartMinute: >= 0 } &&
        block.StartMinute <= 1440 - block.Minutes && !string.IsNullOrWhiteSpace(block.Id) &&
        !string.IsNullOrWhiteSpace(block.Title) && (block.TaskId is null || !block.IsBreak && !string.IsNullOrWhiteSpace(block.TaskId));
}
