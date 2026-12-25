namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly IDesktopFileClipboard _desktopFileClipboard;
    private long _clipboardCopyVersion;

    // 文件复制、文件夹入口和搜索共用剪贴板。等待核验期间新发起的复制或外部写入优先。
    internal readonly record struct ClipboardRequest(long Version, uint Sequence);

    internal ClipboardRequest BeginTextCopy()
    {
        CancelPendingFileCopy();
        return new(++_clipboardCopyVersion, _desktopFileClipboard.Sequence);
    }

    internal bool CanCompleteTextCopy(ClipboardRequest request) =>
        request.Version == _clipboardCopyVersion && request.Sequence == _desktopFileClipboard.Sequence;

    private bool CanRouteFileClipboardShortcut() => !_isClosing && !_organizerPaused && !_isSafeModeActive &&
        !HasPendingFileOperations &&
        !IsFolderPortalListFocused &&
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

    internal static string? GetClipboardDesktopTarget(DesktopPathSnapshot? paths) =>
        paths?.UserDesktop is { IsAvailable: true, Path: { Length: > 0 } path } ? path : null;

    internal async Task PasteDesktopFilesAsync(
        string? targetFolder = null, uint? expectedSequence = null, string? targetIdentity = null)
    {
        if (_isClosing || HasPendingFileOperations) return;
        if (_pendingFileCopy != null)
        {
            StatusText.Text = "正在核对复制项目，请完成后再粘贴";
            return;
        }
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
            // 上次复制失败，旧内容可能仍带有剪切标志。只拦截同一版本的第一次独立粘贴。
            if (sequence == _failedCopySequence && sequence == _desktopFileClipboard.Sequence)
            {
                _failedCopySequence = null;
                StatusText.Text = "上次复制失败，请重新复制。若要粘贴旧内容，请再次粘贴。";
                return;
            }
            if (_lastFileCopy?.Sequence != sequence) _lastFileCopy = null;
            var request = FilePasteRequest.Capture(_desktopFileClipboard, target, sequence, targetIdentity, _lastFileCopy?.Sources);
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
                message => FinishFileCommand(message, refresh: true, rebuild: false),
                () => StatusText.Text = request.IsBatch
                    ? $"正在核对 {request.Count} 个粘贴项目…" : "已排队：正在调用 Windows 粘贴文件…",
                entries: null, prepare: async token =>
                {
                    var preparation = request.PrepareAsync(token);
                    if (request.IsBatch)
                        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                    await preparation;
                    if (!request.IsBatch) return;
                    token.ThrowIfCancellationRequested();
                    if (!IsCurrentDesktop(paths)) throw new IOException(DesktopChangedMessage);
                    if (_desktopFileClipboard.Sequence != sequence)
                        throw new IOException("剪贴板已变化，请重新执行粘贴。");
                    StatusText.Text = $"已核对 {request.Count} 个项目，正在调用 Windows 粘贴…";
                });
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
        if (expectedSequence == null && LinkPasteToPendingCopy()) return true;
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
            paste.IsEnabled = _pendingFileCopy == null && !HasPendingFileOperations && _desktopFileClipboard.ContainsFiles;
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
