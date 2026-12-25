namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly IDesktopFileClipboard _desktopFileClipboard;

    private bool CanRouteFileClipboardShortcut() => !_isClosing && !_organizerPaused && !_isSafeModeActive &&
        !HasPendingFileOperations &&
        !_folderPortalRuntimeStates.Values.Any(state => state.CurrentList?.IsKeyboardFocusWithin == true) &&
        !IsTextClipboardTarget(Keyboard.FocusedElement as DependencyObject);

    internal static bool IsTextClipboardTarget(DependencyObject? element)
    {
        while (element != null)
        {
            if (element is TextBoxBase or PasswordBox or ComboBox) return true;
            element = element is Visual || element is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element);
        }
        return false;
    }

    private bool CanCopySelectedFiles() => _selectedItemNames.Count > 0 &&
        _selectedItemNames.All(name => _desktopItems.TryGetValue(name, out string? path) &&
            !ShellItemLocation.TryDecode(path, out _, out _) && !IsFileOperationPending(path));

    internal bool CopySelectedDesktopFiles()
    {
        if (_isClosing || !CanCopySelectedFiles()) return false;
        try
        {
            string[] paths = _selectedItemNames.Select(name => _desktopItems[name])
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Any(path => !File.Exists(path) && !Directory.Exists(path)))
                throw new IOException("所选文件已移动或删除，请刷新后重试。");
            _desktopFileClipboard.CopyFiles(paths);
            StatusText.Text = $"已复制 {paths.Length} 个项目，可粘贴到桌面或资源管理器";
        }
        catch (Exception exception)
        {
            StatusText.Text = "复制失败：" + exception.Message;
        }
        return true;
    }

    internal static string? GetClipboardDesktopTarget(DesktopPathSnapshot? paths) =>
        paths?.UserDesktop is { IsAvailable: true, Path: { Length: > 0 } path } ? path : null;

    internal async Task PasteDesktopFilesAsync(
        string? targetFolder = null, uint? expectedSequence = null, string? targetIdentity = null)
    {
        if (_isClosing || HasPendingFileOperations) return;
        Task? operation;
        try
        {
            if (!_desktopFileClipboard.ContainsFiles)
            {
                StatusText.Text = "剪贴板中没有可粘贴的文件";
                return;
            }
            var paths = _desktopPaths;
            string? target = targetFolder ?? GetClipboardDesktopTarget(paths);
            if (string.IsNullOrEmpty(target) || !Directory.Exists(target))
                throw new IOException("当前桌面或目标文件夹不可用，请刷新后重试。");
            if (paths == null || !IsCurrentDesktop(paths) ||
                (targetFolder != null && !IsDesktopChild(paths, targetFolder)))
                throw new IOException(DesktopChangedMessage);
            uint sequence = expectedSequence ?? _desktopFileClipboard.Sequence;
            var request = FilePasteRequest.Capture(_desktopFileClipboard, target, sequence, targetIdentity);
            IntPtr owner = new WindowInteropHelper(this).Handle;
            operation = TryStartFileTask(
                request.Paths, "相关文件正在操作中，请稍后重试。", "粘贴",
                token =>
                {
                    token.ThrowIfCancellationRequested();
                    if (request.CheckBeforePaste(_desktopFileClipboard, token) is { } reason)
                        return $"已取消粘贴。{reason}";
                    if (_desktopPathResolver.Refresh().Revision != paths.Revision)
                        return $"已取消粘贴。{DesktopChangedMessage}";
                    token.ThrowIfCancellationRequested();
                    return InvokeShellPaste(target, owner, sequence);
                },
                message => FinishFileCommand(message, refresh: true),
                () => ShowQueuedFileCommand("已排队：正在调用 Windows 粘贴文件…"),
                entries: null);
        }
        catch (Exception error)
        {
            if (!_isClosing) StatusText.Text = $"粘贴未完成：{error.Message}";
            return;
        }
        if (operation != null) await operation;
    }

    // Shell 即使报告取消或失败，也可能已经处理了部分项目。返回后统一重新扫描。
    private string InvokeShellPaste(string target, IntPtr owner, uint sequence)
    {
        try
        {
            _desktopFileClipboard.Paste(target, owner, sequence);
            return "已交由 Windows 处理粘贴，重名或权限问题请按系统提示选择";
        }
        catch (Exception error) when (error is OperationCanceledException || error.HResult == unchecked((int)0x800704C7))
        {
            return "已取消粘贴，请核对已处理的项目";
        }
        catch (Exception error)
        {
            return $"粘贴未完成：{error.Message} 请核对已处理的项目。";
        }
    }

    private bool PasteFilesFromKeyboard(uint? expectedSequence)
    {
        _ = PasteDesktopFilesAsync(expectedSequence: expectedSequence);
        return true;
    }

    private MenuItem CreatePasteFilesMenuItem(ContextMenu menu, (string Name, string Path)? folder = null)
    {
        var paste = DesktopContextMenuAppearance.CreateItem(
            folder is null ? "粘贴到桌面" : "粘贴到此文件夹", "\uE77F");
        paste.InputGestureText = folder is null ? "Ctrl+V" : "";
        paste.Tag = "paste-files";
        string? identity = null;
        long? revision = null;
        menu.Opened += (_, _) =>
        {
            revision = _desktopPaths?.Revision;
            if (folder is { } target)
                identity = _appLayout.ItemIdentities.GetValueOrDefault(target.Name)?.FileId;
            paste.IsEnabled = !HasPendingFileOperations && _desktopFileClipboard.ContainsFiles;
        };
        paste.Click += async (_, _) =>
        {
            if (revision != _desktopPaths?.Revision)
            {
                StatusText.Text = DesktopChangedMessage;
                return;
            }
            if (folder is { } target &&
                (!TryCaptureDisplayedItem(target.Name, target.Path, out string current) || current != identity))
            {
                StatusText.Text = "目标文件夹已变化，请刷新后重试。";
                return;
            }
            await PasteDesktopFilesAsync(folder?.Path, targetIdentity: identity);
        };
        return paste;
    }
}
