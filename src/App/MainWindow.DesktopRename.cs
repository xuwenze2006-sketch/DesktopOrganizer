namespace DesktopOrganizer;

public partial class MainWindow
{
    private bool _renameDialogOpen;

    // 低级键盘钩子也使用此判断，只读取当前选区和已扫描的数据。
    private bool CanRenameSelectedDesktopItem()
    {
        if (_isClosing || _organizerPaused || _renameDialogOpen || HasPendingFileOperations ||
            _selectedItemNames.Count != 1) return false;
        string name = _selectedItemNames.Single();
        return _desktopItems.TryGetValue(name, out string? path) &&
            !ShellItemLocation.TryDecode(path, out _, out _);
    }

    internal async Task RenameDesktopItemAsync(string displayName, string fullPath,
        Func<SimpleInputDialog, bool?>? confirm = null, string? expectedIdentity = null)
    {
        if (!CanRenameSelectedDesktopItem() || !_selectedItemNames.Contains(displayName) ||
            !PathsEqual(_desktopItems[displayName], fullPath)) return;
        if (!_appLayout.ItemIdentities.TryGetValue(displayName, out var item) ||
            item.FileId is not { Length: > 0 } identity ||
            (expectedIdentity != null && expectedIdentity != identity) ||
            !DesktopItemRename.MatchesIdentity(fullPath, identity))
        {
            StatusText.Text = "无法确认所选项目的身份，请刷新后重试。";
            return;
        }
        if (!EnsureFileOperationJournalAvailable("重命名")) return;

        string oldName = Path.GetFileName(fullPath);
        string parent = Path.GetDirectoryName(fullPath)!;
        string[] otherDesktops = GetDesktopWatcherPaths().Where(path => !PathsEqual(path, parent)).ToArray();
        string newName;
        _renameDialogOpen = true;
        try
        {
            var dialog = CreateInputDialog(item.IsDirectory ? "文件夹的新名称" : "文件的新名称", oldName);
            dialog.Title = "重命名";
            dialog.PreserveInputWhitespace = true;
            int extensionStart = oldName.LastIndexOf('.');
            if (!item.IsDirectory && extensionStart > 0)
                dialog.Loaded += (_, _) => dialog.InputBox.Select(0, extensionStart);
            dialog.ConfigureSubmission(name => ValidateDesktopRenameInput(name, oldName, parent, otherDesktops));
            if ((confirm == null ? dialog.ShowDialog() : confirm(dialog)) != true) return;
            newName = dialog.ResultText;
        }
        finally { _renameDialogOpen = false; }

        if (string.Equals(oldName, newName, StringComparison.Ordinal)) return;
        if (!CanRenameSelectedDesktopItem() || !_selectedItemNames.Contains(displayName) ||
            !PathsEqual(_desktopItems[displayName], fullPath) ||
            !DesktopItemRename.MatchesIdentity(fullPath, identity))
        {
            StatusText.Text = "所选项目已发生变化，请重新选择后改名。";
            return;
        }

        string destination = Path.Combine(parent, newName);
        var entry = new FileOperationJournalEntry
        {
            Kind = FileOperationJournalKind.Rename,
            DisplayName = oldName,
            SourcePath = fullPath,
            DestinationPath = destination,
            ExpectedIdentity = identity
        };
        if (!TryReserveFileOperation([fullPath, destination, parent], "相关项目正在使用，请稍后重试。", out var keys)) return;
        string message;
        try
        {
            if (!TryPersistQueuedJournalEntries([entry], out string queueError))
            {
                StatusText.Text = $"无法记录此次重命名：{queueError}";
                return;
            }
            StatusText.Text = $"正在重命名“{oldName}”…";
            var result = await _fileOperationService.Enqueue(token => DispatchJournaledOperation(entry, () =>
            {
                token.ThrowIfCancellationRequested();
                if (OtherDesktopContainsName(otherDesktops, oldName, newName))
                    return FileOperationExecutionOutcome.Failure("name_occupied", "桌面已有同名项目，请换一个名称。");
                DesktopItemRename.Execute(fullPath, newName, identity);
                return DesktopItemRename.MatchesIdentity(destination, identity)
                    ? FileOperationExecutionOutcome.Success(destination, identity)
                    : new FileOperationExecutionOutcome(FileOperationJournalState.Uncertain, destination,
                        ErrorCode: "result_identity_unverified", ErrorMessage: "改名后无法核对项目身份。");
            }), _lifetimeCts.Token);
            if (_isClosing || Dispatcher.HasShutdownStarted) return;
            if (result.Entry.State == FileOperationJournalState.Succeeded)
            {
                QueueDesktopRename(fullPath, destination);
                message = result.JournalPersisted ? $"已重命名为“{newName}”" : $"已重命名为“{newName}”，操作记录保存失败";
            }
            else
            {
                message = $"重命名未完成：{result.ErrorMessage ?? result.Entry.ErrorMessage}";
            }
        }
        catch (OperationCanceledException) when (_isClosing) { return; }
        catch (Exception error) { message = $"重命名未完成：{error.Message}"; }
        finally { ReleaseFileOperation(keys); }
        if (_isClosing || Dispatcher.HasShutdownStarted) return;
        RebuildDesktopIcons();
        StatusText.Text = message;
        RequestDesktopRefresh(clearIconCache: false, statusMessage: message);
    }

    private string? ValidateDesktopRenameInput(string name, string oldName, string parent, string[] otherDesktops)
    {
        if (DesktopItemRename.ValidateName(name) is string error) return error;
        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) return "此名称用于桌面设置，请换一个名称。";
        if (string.Equals(name, oldName, StringComparison.OrdinalIgnoreCase)) return null;
        if (_desktopItems.ContainsKey(name) || Path.Exists(Path.Combine(parent, name)) ||
            OtherDesktopContainsName(otherDesktops, oldName, name))
            return "桌面已有同名项目，请换一个名称。";
        return null;
    }

    private static bool OtherDesktopContainsName(string[] directories, string oldName, string newName) =>
        !oldName.Equals(newName, StringComparison.OrdinalIgnoreCase) &&
        directories.Any(path => Path.Exists(Path.Combine(path, newName)));
}
