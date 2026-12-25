// 真实文件任务的 UI 预留、写前登记与后台执行。
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private bool HasPendingFileOperations => _fileOperationCount > 0;

        private static string GetFileOperationPathKey(string path)
        {
            if (path == RecycleBinWidgetLocation) return path;
            try
            {
                return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            }
            catch
            {
                return path;
            }
        }

        private bool IsFileOperationPending(string path) =>
            _pendingFileOperationPaths.Contains(GetFileOperationPathKey(path));

        private bool TryReserveFileOperation(
            IEnumerable<string> paths,
            string busyMessage,
            out HashSet<string> reservedKeys)
        {
            reservedKeys = paths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(GetFileOperationPathKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (_isClosing || reservedKeys.Count == 0)
            {
                return false;
            }

            bool emptying = reservedKeys.Contains(RecycleBinWidgetLocation);
            if (_isRecycleBinEmptying || (emptying && HasPendingFileOperations) ||
                reservedKeys.Any(key => _pendingFileOperationPaths.Contains(key)))
            {
                StatusText.Text = busyMessage;
                return false;
            }

            foreach (string key in reservedKeys)
            {
                _pendingFileOperationPaths.Add(key);
            }

            _fileOperationCount++;
            if (emptying) _isRecycleBinEmptying = true;
            UpdateFileOperationButtons();
            return true;
        }

        private void ReleaseFileOperation(IReadOnlySet<string> reservedKeys)
        {
            foreach (string key in reservedKeys)
            {
                _pendingFileOperationPaths.Remove(key);
            }

            _fileOperationCount = Math.Max(0, _fileOperationCount - 1);
            if (reservedKeys.Contains(RecycleBinWidgetLocation)) _isRecycleBinEmptying = false;
            if (_isClosing || Dispatcher.HasShutdownStarted) return;
            UpdateFileOperationButtons();
            if (!HasPendingFileOperations && _retryDesktopAutomation)
                RequestRefreshAfterFileChange(statusMessage: null);
        }

        private void UpdateFileOperationButtons()
        {
            UpdateUndoFileMoveButton();
            UpdateEmptyRecycleBinCommands();
            UpdateSmartLayoutUndoButton();
            UpdateAutoClassificationControls();
        }

        private string FormatFileOperationStatus(string message) =>
            HasPendingFileOperations
                ? $"{message}（另有 {_fileOperationCount} 个后台文件任务等待或执行）"
                : message;

        // 使用已接纳的桌面路径。位置巡检可能先于 UI 发布新版本，即使目录迁回原处也要重新选择。
        private const string DesktopChangedMessage = "桌面位置已变化，请刷新后重试。";

        private bool IsCurrentDesktop(DesktopPathSnapshot? paths) =>
            paths != null && paths.Revision == _desktopPathResolver.Current.Revision;

        private static bool IsDesktopChild(DesktopPathSnapshot paths, string path)
        {
            string? parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(path));
            return parent != null &&
                ((paths.UserDesktop.IsAvailable && PathsEqual(paths.UserDesktop.Path, parent)) ||
                 (paths.CommonDesktop.IsAvailable && PathsEqual(paths.CommonDesktop.Path, parent)));
        }

        private bool TryCaptureDisplayedItem(string name, string path, out string identity)
        {
            identity = string.Empty;
            if (!_desktopItems.TryGetValue(name, out var displayedPath) || !PathsEqual(path, displayedPath) ||
                !FileOperationIdentityGuard.TryCapture(path, out identity))
                return false;

            return MatchesScannedItem(name, path, identity);
        }

        private bool MatchesScannedItem(string name, string path, string identity) =>
            _appLayout.ItemIdentities.TryGetValue(name, out var scanned) &&
                PathsEqual(scanned.LastKnownPath, path) &&
                string.Equals(scanned.FileId, identity, StringComparison.Ordinal);

        // 确认框会继续处理刷新消息。即使磁盘上的原文件还在，界面也可能已切换到同名项。
        private bool IsCurrentFileConfirmation(
            DesktopPathSnapshot? paths, string name, string path, string identity) =>
            !_isClosing && paths != null && IsCurrentDesktop(paths) && paths.Revision == _desktopPaths?.Revision &&
            IsDesktopChild(paths, path) &&
            _desktopItems.TryGetValue(name, out var displayed) && PathsEqual(path, displayed) &&
            MatchesScannedItem(name, path, identity);

        private void RebuildIconsKeepingFileOperationStatus()
        {
            // 延迟重建时用户可能已执行下一步。保留回调开始时的提示。
            string status = StatusText.Text;
            RebuildDesktopIcons();
            StatusText.Text = status;
        }

        // 返回 null 表示未接收。拖放和撤销同步判断是否排队，菜单命令可等待完整的 UI 收尾。
        private Task? TryQueueFileOperation<T>(
            IReadOnlyList<FileOperationJournalEntry> entries, IEnumerable<string> paths,
            string busyMessage, string description,
            Func<CancellationToken, T> execute, Action<T> complete, Action queued)
        {
            ArgumentNullException.ThrowIfNull(entries);
            return TryStartFileTask(paths, busyMessage, description, execute, complete, queued, entries);
        }

        // 只有 Windows 剪贴板粘贴不写应用账本。它仍需预留、串行执行并在完成前释放占用。
        private Task? TryStartFileTask<T>(
            IEnumerable<string> paths, string busyMessage, string description,
            Func<CancellationToken, T> execute, Action<T> complete, Action queued,
            IReadOnlyList<FileOperationJournalEntry>? entries, Func<CancellationToken, Task>? prepare = null)
        {
            if (!TryReserveFileOperation(paths, busyMessage, out var keys))
                return null;

            if (entries != null && !TryPersistQueuedJournalEntries(entries, out var error))
            {
                ReleaseFileOperation(keys);
                StatusText.Text = $"未执行{description}：操作账本无法安全写入或更新";
                _diagnostics.Log($"{description} queue journal failed error={error}");
                return null;
            }

            return RunFileOperationAsync(entries, keys, description, execute, complete, queued, prepare);
        }

        private async Task RunFileOperationAsync<T>(
            IReadOnlyList<FileOperationJournalEntry>? entries, IReadOnlySet<string> keys, string description,
            Func<CancellationToken, T> execute, Action<T> complete, Action queued,
            Func<CancellationToken, Task>? prepare)
        {
            T result;
            Exception? failure = null;
            try
            {
                if (entries == null) UpdatePasteVisuals(keys, pending: true);
                queued();
                var token = _lifetimeCts.Token;
                if (prepare != null) await prepare(token);
                token.ThrowIfCancellationRequested();
                result = await _fileOperationService.Enqueue(execute, token);
            }
            catch (Exception error)
            {
                failure = error;
                if (entries != null && !_isClosing && !Dispatcher.HasShutdownStarted)
                {
                    // 只收束尚未开始的条目。已经进入 Running 的操作留给只读恢复核验。
                    lock (_fileOperationJournalGate)
                    {
                        if (!_fileOperationJournalProtected)
                            CreateJournalCoordinator().CancelQueued(_fileOperationJournal, entries);
                    }
                }
                return;
            }
            finally
            {
                ReleaseFileOperation(keys);
                if (entries == null && !_isClosing && !Dispatcher.HasShutdownStarted)
                    UpdatePasteVisuals(keys, pending: false);
                if (failure != null && !_isClosing && !Dispatcher.HasShutdownStarted)
                    ReportStoppedFileOperation(entries?[0].Kind, description, failure);
            }

            if (!_isClosing && !Dispatcher.HasShutdownStarted)
                complete(result);
        }

        // 粘贴只更新当前已显示的相关图标。预检期间滚动或重建后，释放时按路径重新找当前控件。
        private void UpdatePasteVisuals(IReadOnlySet<string> keys, bool pending)
        {
            if (pending && _activePhysicalFolderDropPath is { } target && keys.Contains(GetFileOperationPathKey(target)))
                ClearPhysicalFolderDropPreview();
            foreach (var tile in _allIconVisuals.Values)
            {
                if (tile.Tag is IconTag { Kind: DesktopItemKind.FileSystem } tag &&
                    keys.Contains(GetFileOperationPathKey(tag.FullPath)))
                    ApplyFileOperationState(tile, tag.FullPath, pending);
            }
            UpdateAutoClassificationControls();
        }

        private void ReportStoppedFileOperation(FileOperationJournalKind? kind, string description, Exception error)
        {
            _diagnostics.Log($"{description} queue stopped: {error.Message}");
            if (kind == null)
            {
                FinishFileCommand(error is OperationCanceledException ? $"已取消{description}" :
                    $"{description}未完成：{error.Message}", refresh: false, rebuild: false);
                return;
            }

            StatusText.Text = error is OperationCanceledException && !_fileOperationJournalProtected
                ? $"已取消{description}" : $"{description}未完成，请在操作中心核对";
            if (kind == FileOperationJournalKind.MoveIntoFolder)
            {
                // MouseUp 调用栈中的移动必须等到拖放清理完成后再重建。
                _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    if (!_isClosing) RebuildIconsKeepingFileOperationStatus();
                }));
            }
            else if (kind != FileOperationJournalKind.EmptyRecycleBin)
                RebuildIconsKeepingFileOperationStatus();
        }

        private void ShowQueuedFileCommand(string message)
        {
            RebuildDesktopIcons();
            StatusText.Text = message;
        }

        private void FinishFileCommand(string message, bool refresh, bool rebuild = true)
        {
            if (rebuild) RebuildDesktopIcons();
            StatusText.Text = FormatFileOperationStatus(message);
            if (refresh) RequestRefreshAfterFileChange(StatusText.Text);
        }
    }
}
