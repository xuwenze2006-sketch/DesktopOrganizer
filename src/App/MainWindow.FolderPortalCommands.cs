namespace DesktopOrganizer;

public partial class MainWindow
{
    private const string ChangedPortalEntry = "入口内容已变化或暂时无法确认，请刷新后重新选择";
    private long _clipboardCopyVersion;

    private void OpenFolderPortalEntry(FolderPortalInfo portal, ListBoxItem row, PortalDirectoryEntry entry) =>
        RunFolderPortalCommand(portal, row, entry, () =>
        {
            if (entry.CanNavigate)
                QueueFolderPortalRead(portal, Path.GetRelativePath(portal.RootPath, entry.FullPath));
            else
                OpenPath(entry.FullPath); // 重解析目录只交给 Shell，不进入入口内部。
        });

    private void RevealFolderPortalEntry(FolderPortalInfo portal, ListBoxItem row, PortalDirectoryEntry entry) =>
        RunFolderPortalCommand(portal, row, entry, () => RevealInExplorer(entry.FullPath, entry.IsDirectory));

    private void CopyFolderPortalPath(FolderPortalInfo portal, ListBoxItem row, PortalDirectoryEntry entry) =>
        RunFolderPortalCommand(portal, row, entry, () =>
        {
            try
            {
                _writeClipboardText(entry.FullPath);
                StatusText.Text = "已复制真实路径";
            }
            catch (Exception exception)
            {
                MessageBox.Show($"无法复制路径：{exception.Message}", "复制失败",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }, copyPath: true);

    // 折叠后重新创建的列表可能仍使用原条目，必须同时核对行控件本身。
    private static bool HasCurrentRow(FolderPortalRuntimeState state, ListBoxItem? row, PortalDirectoryEntry entry) =>
        state is { IsStale: false, IsLoading: false, CurrentList: { } list } &&
        row != null && ReferenceEquals(row.Tag, entry) && list.Items.Contains(row);

    // 根目录菜单没有条目。先在 UI 线程排除旧菜单，再用独立的配置快照做磁盘核验。
    private void RunFolderPortalCommand(FolderPortalInfo portal, ListBoxItem? row,
        PortalDirectoryEntry? entry, Action execute, bool copyPath = false)
    {
        if (!IsCurrentFolderPortal(portal) || _lifetimeCts.IsCancellationRequested ||
            !FolderPortalService.IsPathWithinRoot(portal.RootPath, entry?.FullPath ?? portal.RootPath))
        {
            StatusText.Text = "入口项目已不属于当前真实文件夹，未执行操作";
            return;
        }

        if (FindFolderPortalState(portal) is not { } state || entry != null && !HasCurrentRow(state, row, entry))
        {
            StatusText.Text = ChangedPortalEntry;
            return;
        }

        _ = ObserveFolderPortalOperationAsync(VerifyAndExecuteAsync());

        async Task VerifyAndExecuteAsync()
        {
            state.CancelCommand();
            using var source = CancellationTokenSource.CreateLinkedTokenSource(_lifetimeCts.Token);
            state.PendingCommand = source;
            var snapshot = FolderPortalLayoutPolicy.Clone(portal);
            var token = source.Token;
            try
            {
                // 剪贴板由所有入口和其他程序共享。较早的核验不能抢在新请求前写入，也不能覆盖新内容。
                if (copyPath) CancelPendingFileCopy();
                long copyVersion = copyPath ? ++_clipboardCopyVersion : 0;
                uint clipboardSequence = copyPath ? _desktopFileClipboard.Sequence : 0;
                string? error = await Task.Run(() =>
                {
                    if (!FileOperationIdentityGuard.Matches(snapshot.RootPath, snapshot.RootIdentity))
                        return "入口根目录身份已改变，为避免打开错误目录，操作已停止";
                    token.ThrowIfCancellationRequested();
                    return entry != null && !_folderPortalService.IsCurrentEntry(snapshot, entry, token)
                        ? ChangedPortalEntry : null;
                }, token);

                // 核验通过后，刷新、折叠、切换工作区或新命令仍可能先于此回调发生。
                if (token.IsCancellationRequested || !IsCurrentFolderPortal(portal) ||
                    !ReferenceEquals(FindFolderPortalState(portal), state) ||
                    portal.CurrentRelativePath != snapshot.CurrentRelativePath ||
                    entry != null && !HasCurrentRow(state, row, entry))
                    return;

                if (copyPath && (copyVersion != _clipboardCopyVersion || clipboardSequence != _desktopFileClipboard.Sequence))
                    return;

                if (error != null) StatusText.Text = error;
                else execute();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally
            {
                if (ReferenceEquals(state.PendingCommand, source)) state.PendingCommand = null;
            }
        }
    }
}
