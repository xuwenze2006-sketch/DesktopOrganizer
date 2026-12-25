namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly record struct SelectedFile(string Name, string Path, string? FileId,
        DesktopItemIdentityInfo? Identity);
    private sealed record FileSelection(long? Revision, string? WorkspaceId, SelectedFile[] Items);

    // 只保留最近打开的菜单快照。Click 可能晚于 Closed，旧菜单不能使用新菜单的选区。
    private (object Owner, FileSelection Selection)? _menuFileSelection;

    private FileSelection CaptureFileSelection(bool includeIdentity = false)
    {
        var items = new SelectedFile[_selectedItemNames.Count];
        int index = 0;
        foreach (string name in _selectedItemNames)
            items[index++] = CaptureSelectedFile(name, includeIdentity);
        return new FileSelection(_desktopPaths?.Revision, _appLayout.ActiveWorkspaceId, items);
    }

    private SelectedFile CaptureSelectedFile(string name, bool includeIdentity)
    {
        string path = _desktopItems.GetValueOrDefault(name) ?? string.Empty;
        var scanned = _appLayout.ItemIdentities.GetValueOrDefault(name);
        // Ctrl+C 只需要 ID。菜单和标签编辑还要识别创建时间变化及 Shell 项目。
        return new SelectedFile(name, path, scanned?.LastKnownPath == path ? scanned.FileId : null,
            includeIdentity ? scanned?.Copy() : null);
    }

    private FileSelection? TakeMenuSelection(object owner)
    {
        if (_menuFileSelection is not { } active || !ReferenceEquals(active.Owner, owner)) return null;
        _menuFileSelection = null;
        return active.Selection;
    }

    private FileSelection CaptureSingleFile(string name) =>
        new(_desktopPaths?.Revision, _appLayout.ActiveWorkspaceId, [CaptureSelectedFile(name, includeIdentity: true)]);

    private FileSelection? TakeIconMenuTarget(object owner, string name, string path, bool single)
    {
        var selection = TakeMenuSelection(owner);
        int index = selection == null ? -1 : Array.FindIndex(selection.Items, item =>
            item.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && PathsEqual(item.Path, path));
        if (selection == null || index < 0 || !_selectedItemNames.Contains(name))
        {
            StatusText.Text = "菜单、选区或项目已变化，请重新选择。";
            return null;
        }
        return single ? selection with { Items = [selection.Items[index]] } : selection;
    }

    private Task<bool> VerifySelectionFilesAsync(FileSelection selection, CancellationToken token = default) =>
        VerifyReviewedDesktopAsync(selection.Revision, (paths, cancellation) =>
        {
            foreach (var item in selection.Items)
            {
                cancellation.ThrowIfCancellationRequested();
                if (item.Identity is not { } expected) return false;
                if (expected.Kind == DesktopItemKind.ShellNamespace) continue;
                if (!TryReadReviewedDesktopFile(paths, item.Name, item.Path, expected, out _, out _)) return false;
            }
            return true;
        }, token);

    private const string SelectionChangedMessage = "选区、工作区或项目已变化，请重新选择项目。";

    private string? ValidateReviewedSelection(FileSelection selection, bool checkSelection, bool single,
        bool allowRename, out string name)
    {
        name = string.Empty;
        if (_isClosing || _organizerPaused || _desktopScanUnavailable ||
            (_desktopPaths != null && !IsCurrentDesktop(_desktopPaths)) ||
            _desktopPaths?.Revision != selection.Revision || _appLayout.ActiveWorkspaceId != selection.WorkspaceId ||
            (!single && _selectedItemNames.Count != selection.Items.Length)) return SelectionChangedMessage;

        foreach (var item in selection.Items)
        {
            name = item.Name;
            if (item.Identity is not { } expected) return SelectionChangedMessage;
            // 只跟随单项编辑中可唯一辨认的改名。批量操作严格对应菜单中审阅的选区。
            if (allowRename && !_desktopItems.ContainsKey(name) && !string.IsNullOrEmpty(expected.FileId))
            {
                var matches = _appLayout.ItemIdentities
                    .Where(pair => _desktopItems.ContainsKey(pair.Key) && ReviewedDesktopIdentityMatches(expected, pair.Value))
                    .Take(2).ToArray();
                if (matches.Length != 1) return SelectionChangedMessage;
                name = matches[0].Key;
            }
            if ((checkSelection && !_selectedItemNames.Contains(name)) ||
                _appLayout.UndoItemsAwaitingScan.Contains(name) ||
                !_desktopItems.TryGetValue(name, out var path) ||
                (name == item.Name && !PathsEqual(item.Path, path)) ||
                !_appLayout.ItemIdentities.TryGetValue(name, out var current) ||
                !PathsEqual(current.LastKnownPath, path) || !ReviewedDesktopIdentityMatches(expected, current) ||
                (current.Kind != DesktopItemKind.ShellNamespace && _desktopPaths != null && !IsDesktopChild(_desktopPaths, path)))
                return SelectionChangedMessage;
            if (IsFileOperationPending(path)) return $"“{name}”正在执行文件任务，请完成后重试。";
        }
        return null;
    }

    private void RecycleFromMenu(object owner, string? singleName, string? singlePath,
        Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> confirm)
    {
        var selection = TakeMenuSelection(owner);
        if (selection == null || _organizerPaused || selection.Revision != _desktopPaths?.Revision ||
            selection.Items.Length != _selectedItemNames.Count)
        {
            StatusText.Text = "菜单或选区已变化，请重新选择";
            return;
        }

        var requests = new List<RecycleRequest>();
        foreach (var item in selection.Items)
        {
            if (!_selectedItemNames.Contains(item.Name) || !_desktopItems.TryGetValue(item.Name, out var path) ||
                path != item.Path)
            {
                StatusText.Text = "选区已变化，请重新选择";
                return;
            }
            if (ShellItemLocation.TryDecode(path, out _, out _) ||
                (singleName != null && item.Name != singleName)) continue;

            if (item.FileId is not { Length: > 0 } identity || IsFileOperationPending(path) ||
                !IsCurrentFileConfirmation(_desktopPaths, item.Name, path, identity) ||
                !FileOperationIdentityGuard.Matches(path, identity))
            {
                StatusText.Text = $"无法确认“{item.Name}”仍是原项目，请刷新后重试";
                return;
            }
            requests.Add(new RecycleRequest(item.Name, path, identity));
        }

        if (singleName != null)
        {
            if (requests.Count == 1 && requests[0].FullPath == singlePath)
                ConfirmSingleRecycle(requests[0], Directory.Exists(singlePath), confirm);
            return;
        }

        if (requests.Count < 2) return;
        ConfirmRecycleOperation(requests,
            $"确定把所选 {requests.Count} 个真实桌面项目移到 Windows 回收站吗？\n\nShell 系统项目不会被删除；此操作通常可以从回收站恢复。",
            "批量删除到回收站", confirm);
    }
}
