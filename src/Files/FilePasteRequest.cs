namespace DesktopOrganizer;

/// <summary>粘贴只记录本次排队的路径与身份。实际复制或剪切以及冲突处理仍由 Windows 决定。</summary>
internal sealed class FilePasteRequest
{
    private readonly string _target;
    private readonly string _targetIdentity;
    private readonly uint _sequence;
    private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);

    public IEnumerable<string> Paths => _sources.Keys.Append(_target);

    private FilePasteRequest(string target, string identity, uint sequence)
    {
        _target = target;
        _targetIdentity = identity;
        _sequence = sequence;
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

        var request = new FilePasteRequest(target, targetIdentity, sequence);
        foreach (string path in sources)
        {
            if (request._sources.ContainsKey(path)) continue;
            // 剪切链接时移动的是链接本身。目标文件夹则按实际写入的目录核对。
            if (!Path.IsPathFullyQualified(path) ||
                !NativeMethods.TryGetFileIdentity(path, out string? id, openReparsePoint: true) || id == null)
                throw new IOException("无法核实剪贴板中的源项目，请重新复制或在资源管理器中粘贴。");
            if (copiedSources != null && (!copiedSources.TryGetValue(path, out string? expected) || expected != id))
                throw new IOException("源项目已变化，请重新复制。");
            request._sources.Add(path, id);
        }
        if (copiedSources != null && request._sources.Count != copiedSources.Count)
            throw new IOException("剪贴板中的项目已变化，请重新复制。");
        return request;
    }

    private const string ClipboardChanged = "剪贴板已变化，请核对后重新粘贴。";

    public string? CheckBeforePaste(IDesktopFileClipboard clipboard, CancellationToken token)
    {
        foreach (var (path, expected) in _sources)
        {
            token.ThrowIfCancellationRequested();
            if (!NativeMethods.TryGetFileIdentity(path, out string? id, openReparsePoint: true) || id != expected)
                return "源项目已变化，请重新复制。";
        }
        if (!FileOperationIdentityGuard.Matches(_target, _targetIdentity))
            return "目标文件夹已变化，请刷新后重试。";
        return _sequence != clipboard.Sequence || !clipboard.ContainsFiles ? ClipboardChanged : null;
    }
}
