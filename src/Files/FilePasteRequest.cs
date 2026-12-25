namespace DesktopOrganizer;

/// <summary>只保存本次粘贴的快照。剪贴板和目标取自界面线程，批量源身份在后台收集。</summary>
internal sealed class FilePasteRequest
{
    // 常见的单项和小选区直接固定身份，批量操作不在界面线程逐项访问磁盘。
    private const int InlineLimit = 4;
    private const string ClipboardChanged = "剪贴板已变化，请核对后重新粘贴。";
    private readonly string _target;
    private readonly string _targetIdentity;
    private readonly uint _sequence;
    private readonly string[] _paths;
    private readonly IReadOnlyDictionary<string, string>? _copiedSources;
    private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);

    public IEnumerable<string> Paths => _paths.Append(_target);
    public int Count => _paths.Length;
    public bool IsBatch => Count > InlineLimit;

    private FilePasteRequest(string target, string identity, uint sequence, string[] paths,
        IReadOnlyDictionary<string, string>? copiedSources)
    {
        _target = target;
        _targetIdentity = identity;
        _sequence = sequence;
        _paths = paths;
        _copiedSources = copiedSources;
    }

    public static FilePasteRequest Capture(IDesktopFileClipboard clipboard, string target, uint sequence,
        string? targetIdentity, IReadOnlyDictionary<string, string>? copiedSources)
    {
        if (targetIdentity == null && !FileOperationIdentityGuard.TryCapture(target, out targetIdentity))
            throw new IOException("无法核实目标文件夹，请刷新或在资源管理器中粘贴。");
        if (sequence != clipboard.Sequence) throw new IOException(ClipboardChanged);
        string[] sources = clipboard.ReadFiles();
        if (sequence != clipboard.Sequence) throw new IOException(ClipboardChanged);
        if (sources.Length == 0) throw new IOException("剪贴板中的文件已不可用，请重新复制。");
        return new FilePasteRequest(target, targetIdentity, sequence, sources.ToArray(), copiedSources);
    }

    public Task PrepareAsync(CancellationToken token, Func<string, string?>? readIdentity = null)
    {
        readIdentity ??= ReadSourceIdentity;
        if (IsBatch) return Task.Run(() => CaptureSources(token, readIdentity), token);
        CaptureSources(token, readIdentity);
        return Task.CompletedTask;
    }

    private static string? ReadSourceIdentity(string path) =>
        NativeMethods.TryGetFileIdentity(path, out string? id, openReparsePoint: true) ? id : null;

    private void CaptureSources(CancellationToken token, Func<string, string?> readIdentity)
    {
        foreach (string path in _paths)
        {
            token.ThrowIfCancellationRequested();
            if (_sources.ContainsKey(path)) continue;
            // 剪切链接时移动的是链接本身。目标文件夹则按实际写入的目录核对。
            if (!Path.IsPathFullyQualified(path) || readIdentity(path) is not { Length: > 0 } id)
                throw new IOException("无法核实剪贴板中的源项目，请重新复制或在资源管理器中粘贴。");
            if (_copiedSources != null && (!_copiedSources.TryGetValue(path, out string? expected) || expected != id))
                throw new IOException("源项目已变化，请重新复制。");
            _sources.Add(path, id);
        }
        if (_copiedSources != null && _sources.Count != _copiedSources.Count)
            throw new IOException("剪贴板中的项目已变化，请重新复制。");
    }

    public string? CheckBeforePaste(IDesktopFileClipboard clipboard, CancellationToken token)
    {
        if (_sources.Count == 0 || _sequence != clipboard.Sequence || !clipboard.ContainsFiles) return ClipboardChanged;
        foreach (var (path, expected) in _sources)
        {
            token.ThrowIfCancellationRequested();
            if (ReadSourceIdentity(path) != expected)
                return "源项目已变化，请重新复制。";
        }
        if (!FileOperationIdentityGuard.Matches(_target, _targetIdentity))
            return "目标文件夹已变化，请刷新后重试。";
        return _sequence != clipboard.Sequence || !clipboard.ContainsFiles ? ClipboardChanged : null;
    }
}
