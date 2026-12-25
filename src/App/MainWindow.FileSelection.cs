namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly record struct SelectedFile(string Name, string Path, string? FileId);
    private sealed record FileSelection(long? Revision, SelectedFile[] Items);

    // 只保留最近打开的菜单快照。Click 可能晚于 Closed，旧菜单不能使用新菜单的选区。
    private (object Owner, FileSelection Selection)? _menuFileSelection;

    private FileSelection CaptureFileSelection()
    {
        var items = new SelectedFile[_selectedItemNames.Count];
        int index = 0;
        foreach (string name in _selectedItemNames)
        {
            string path = _desktopItems.GetValueOrDefault(name) ?? string.Empty;
            var scanned = _appLayout.ItemIdentities.GetValueOrDefault(name);
            items[index++] = new SelectedFile(name, path,
                scanned?.LastKnownPath == path ? scanned.FileId : null);
        }
        return new FileSelection(_desktopPaths?.Revision, items);
    }

    private FileSelection? TakeMenuSelection(object owner)
    {
        if (_menuFileSelection is not { } active || !ReferenceEquals(active.Owner, owner)) return null;
        _menuFileSelection = null;
        return active.Selection;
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
