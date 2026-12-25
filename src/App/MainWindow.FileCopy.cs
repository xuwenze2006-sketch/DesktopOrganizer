namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly record struct CopyItem(string Name, string Path, string? FileId);
    private sealed record CopySelection(long? Revision, CopyItem[] Items);
    private sealed record CompletedCopy(CopySelection Selection, uint Sequence, IReadOnlyDictionary<string, string> Sources);

    // 仅供本窗口核验自己的文件剪贴板，不向系统剪贴板添加私有数据。
    private CopySelection? _pendingKeyboardCopy;
    private CompletedCopy? _lastFileCopy;
    private uint? _failedCopySequence;
    // 缓存的菜单只保留一个轻量标识。即使 Click 晚于 Closed，也只使用最近打开的菜单快照。
    private (object Owner, CopySelection Selection)? _menuCopy;

    private bool CanCopySelectedFiles() => _selectedItemNames.Count > 0 &&
        _selectedItemNames.All(name => _desktopItems.TryGetValue(name, out string? path) &&
            !ShellItemLocation.TryDecode(path, out _, out _) && !IsFileOperationPending(path));

    // 钩子和菜单只取已接纳的内存快照。复制时按名称核对整个集合，选中顺序不影响结果。
    private CopySelection CaptureCopySelection()
    {
        var items = new CopyItem[_selectedItemNames.Count];
        int index = 0;
        foreach (string name in _selectedItemNames)
        {
            string path = _desktopItems[name];
            var scanned = _appLayout.ItemIdentities.GetValueOrDefault(name);
            items[index++] = new CopyItem(name, path,
                scanned?.LastKnownPath == path ? scanned.FileId : null);
        }
        return new CopySelection(_desktopPaths?.Revision, items);
    }

    internal bool CopySelectedDesktopFiles()
    {
        if (_isClosing || !CanCopySelectedFiles()) return false;
        return CopyDesktopFiles(CaptureCopySelection(), _desktopFileClipboard.Sequence);
    }

    private bool CopyDesktopFiles(CopySelection selection, uint sequence)
    {
        if (_isClosing) return false;
        _pendingKeyboardCopy = null;
        try
        {
            if (_desktopPaths is not { } desktop || selection.Revision != desktop.Revision || !IsCurrentDesktop(desktop))
                throw new IOException(DesktopChangedMessage);
            if (_selectedItemNames.Count != selection.Items.Length || !CanCopySelectedFiles())
                throw new IOException("选区已变化或项目正在使用，请重新选择。");
            var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in selection.Items)
            {
                if (!_selectedItemNames.Contains(item.Name) || _desktopItems[item.Name] != item.Path)
                    throw new IOException("选区已变化，请重新选择。");
                if (item.FileId is not { Length: > 0 } || !IsDesktopChild(desktop, item.Path) ||
                    !_appLayout.ItemIdentities.TryGetValue(item.Name, out var scanned) ||
                    scanned.LastKnownPath != item.Path || scanned.FileId != item.FileId ||
                    !NativeMethods.TryGetFileIdentity(item.Path, out var current, openReparsePoint: true) ||
                    current != item.FileId)
                    throw new IOException($"无法确认“{item.Name}”仍是原项目，请刷新后重新选择。");
                sources[item.Path] = item.FileId;
            }
            string[] paths = sources.Keys.ToArray();
            if (_desktopFileClipboard.Sequence != sequence)
                throw new IOException("剪贴板已变化，请重新复制。");
            _desktopFileClipboard.CopyFiles(paths);
            _failedCopySequence = null;
            _lastFileCopy = new CompletedCopy(selection, _desktopFileClipboard.Sequence, sources);
            StatusText.Text = $"已复制 {paths.Length} 个项目，可粘贴到桌面或资源管理器";
        }
        catch (Exception exception)
        {
            _failedCopySequence = sequence == _desktopFileClipboard.Sequence ? sequence : null;
            StatusText.Text = "复制失败：" + exception.Message +
                (_failedCopySequence.HasValue ? " 剪贴板未更新。" : "");
        }
        return true;
    }
}
