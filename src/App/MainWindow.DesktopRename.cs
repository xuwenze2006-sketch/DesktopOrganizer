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
        var paths = _desktopPaths;
        if (paths is not { IsAvailable: true } || !IsCurrentDesktop(paths) || !IsDesktopChild(paths, fullPath))
        {
            StatusText.Text = DesktopChangedMessage;
            return;
        }
        if (!_appLayout.ItemIdentities.TryGetValue(displayName, out var item) ||
            !PathsEqual(item.LastKnownPath, fullPath) ||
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
        if (!IsCurrentDesktop(paths))
        {
            StatusText.Text = DesktopChangedMessage;
            return;
        }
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
        var operation = TryQueueFileOperation(
            [entry], [fullPath, destination, parent], "相关项目正在使用，请稍后重试。", "重命名",
            token => DispatchJournaledOperation(entry, () =>
            {
                token.ThrowIfCancellationRequested();
                if (_desktopPathResolver.Refresh().Revision != paths.Revision)
                    return new FileOperationExecutionOutcome(FileOperationJournalState.Canceled,
                        ErrorCode: "desktop_changed", ErrorMessage: DesktopChangedMessage);
                token.ThrowIfCancellationRequested();
                if (OtherDesktopContainsName(otherDesktops, oldName, newName))
                    return FileOperationExecutionOutcome.Failure("name_occupied", "桌面已有同名项目，请换一个名称。");
                DesktopItemRename.Execute(fullPath, newName, identity);
                return DesktopItemRename.MatchesIdentity(destination, identity)
                    ? FileOperationExecutionOutcome.Success(destination, identity)
                    : new FileOperationExecutionOutcome(FileOperationJournalState.Uncertain, destination,
                        ErrorCode: "result_identity_unverified", ErrorMessage: "改名后无法核对项目身份。");
            }),
            result => CompleteDesktopRename(result, fullPath, destination, newName),
            () => ShowQueuedFileCommand($"已排队：正在重命名“{oldName}”…"));
        if (operation != null) await operation;
    }

    private void CompleteDesktopRename(
        FileOperationDispatchResult result, string source, string destination, string newName)
    {
        string message;
        if (!result.Executed)
            message = $"未执行重命名：操作账本未能放行。{result.ErrorMessage}";
        else if (result.Entry.State == FileOperationJournalState.Succeeded)
        {
            QueueDesktopRename(source, destination);
            message = $"已重命名为“{newName}”";
        }
        else
            message = result.Entry.State switch
            {
                FileOperationJournalState.Canceled => result.Entry.ErrorCode == "desktop_changed"
                    ? $"已取消重命名。{DesktopChangedMessage}" : "已取消重命名",
                FileOperationJournalState.Uncertain => "无法确认重命名结果，请核对原位置和新名称",
                _ => $"重命名未完成：{result.Entry.ErrorMessage ?? result.ErrorMessage}"
            };

        if (result.Executed && !result.JournalPersisted)
            message += "，结果未写入账本，请人工核对";
        FinishFileCommand(message, refresh: result.Executed);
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
