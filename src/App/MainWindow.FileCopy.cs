namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly record struct CopyItem(string Name, string Path, string? FileId);
    private sealed record CopySelection(long? Revision, CopyItem[] Items);
    private sealed record CompletedCopy(uint Sequence, IReadOnlyDictionary<string, string> Sources);
    private sealed record PendingCopy(CopySelection Selection, uint Sequence)
    {
        public bool PasteRequested { get; set; }
        public CancellationTokenSource? Verification { get; set; }
    }

    // 仅供本窗口核验自己的文件剪贴板，不向系统剪贴板添加私有数据。
    private PendingCopy? _pendingFileCopy;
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

    internal bool CopySelectedDesktopFiles() => StartSelectedFileCopy() != null;

    internal Task? StartSelectedFileCopy(Func<string, string?>? readIdentity = null)
    {
        if (_isClosing || !CanCopySelectedFiles()) return null;
        return CopyDesktopFilesAsync(BeginFileCopy(CaptureCopySelection()), readIdentity);
    }

    private PendingCopy BeginFileCopy(CopySelection selection)
    {
        CancelPendingFileCopy();
        ++_clipboardCopyVersion;
        return _pendingFileCopy = new PendingCopy(selection, _desktopFileClipboard.Sequence);
    }

    private void CancelPendingFileCopy()
    {
        if (_pendingFileCopy is not { } copy) return;
        _pendingFileCopy = null;
        copy.Verification?.Cancel();
        if (copy.Sequence == _desktopFileClipboard.Sequence) _failedCopySequence = copy.Sequence;
    }

    private bool LinkPasteToPendingCopy()
    {
        if (_pendingFileCopy is not { } copy) return false;
        copy.PasteRequested = true;
        return true;
    }

    // 每次读取界面状态都在 Dispatcher 上完成。后台只核验冻结的路径和文件 ID。
    private void CheckCopySelection(PendingCopy copy)
    {
        var selection = copy.Selection;
        if (_desktopPaths is not { } desktop || selection.Revision != desktop.Revision || !IsCurrentDesktop(desktop))
            throw new IOException(DesktopChangedMessage);
        if (_organizerPaused || _selectedItemNames.Count != selection.Items.Length)
            throw new IOException("整理已暂停或选区已变化，请重新选择。");
        foreach (var item in selection.Items)
        {
            if (!_selectedItemNames.Contains(item.Name) || !_desktopItems.TryGetValue(item.Name, out var path) ||
                path != item.Path || IsFileOperationPending(path))
                throw new IOException("选区已变化或项目正在使用，请重新选择。");
            if (item.FileId is not { Length: > 0 } || !IsDesktopChild(desktop, item.Path) ||
                !_appLayout.ItemIdentities.TryGetValue(item.Name, out var scanned) ||
                scanned.LastKnownPath != item.Path || scanned.FileId != item.FileId)
                throw new IOException($"无法确认“{item.Name}”仍是原项目，请刷新后重新选择。");
        }
        if (_desktopFileClipboard.Sequence != copy.Sequence)
            throw new IOException("剪贴板已变化，请重新复制。");
    }

    private async Task CopyDesktopFilesAsync(PendingCopy copy, Func<string, string?>? readIdentity = null)
    {
        uint? pasteSequence = null;
        try
        {
            if (_isClosing) return;
            var items = copy.Selection.Items;
            bool batch = FileClipboardSources.IsBatch(items.Length);
            if (batch)
            {
                copy.Verification = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
                StatusText.Text = $"正在核对 {items.Length} 个复制项目…";
                await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            }
            var token = copy.Verification?.Token ?? _lifetimeCts.Token;
            token.ThrowIfCancellationRequested();
            if (_isClosing || !ReferenceEquals(copy, _pendingFileCopy)) return;
            CheckCopySelection(copy);
            var expected = new Dictionary<string, string>(items.Length, StringComparer.OrdinalIgnoreCase);
            foreach (var item in items) expected[item.Path] = item.FileId!;
            string[] paths = expected.Keys.ToArray();
            var sources = await FileClipboardSources.CaptureAsync(paths, expected, token, readIdentity);
            token.ThrowIfCancellationRequested();
            if (_isClosing || !ReferenceEquals(copy, _pendingFileCopy)) return;
            // 小选区核验期间其他应用同样可能写入剪贴板。
            CheckCopySelection(copy);
            _desktopFileClipboard.CopyFiles(paths);
            if (_isClosing || !ReferenceEquals(copy, _pendingFileCopy)) return;
            _failedCopySequence = null;
            _lastFileCopy = new CompletedCopy(_desktopFileClipboard.Sequence, sources);
            if (copy.PasteRequested) pasteSequence = _lastFileCopy.Sequence;
            StatusText.Text = $"已复制 {paths.Length} 个项目，可粘贴到桌面或资源管理器";
        }
        catch (Exception exception)
        {
            if (_isClosing || !ReferenceEquals(copy, _pendingFileCopy)) return;
            _failedCopySequence = copy.Sequence == _desktopFileClipboard.Sequence ? copy.Sequence : null;
            StatusText.Text = "复制失败：" + exception.Message +
                (_failedCopySequence.HasValue ? " 剪贴板未更新。" : "");
        }
        finally
        {
            if (ReferenceEquals(copy, _pendingFileCopy)) _pendingFileCopy = null;
            copy.Verification?.Dispose();
        }

        if (pasteSequence.HasValue && CanRouteFileClipboardShortcut())
            await PasteDesktopFilesAsync(expectedSequence: pasteSequence);
    }
}
