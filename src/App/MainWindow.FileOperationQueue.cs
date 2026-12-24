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
            out List<string> reservedKeys)
        {
            reservedKeys = paths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(GetFileOperationPathKey)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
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

        private void ReleaseFileOperation(IReadOnlyList<string> reservedKeys)
        {
            foreach (string key in reservedKeys)
            {
                _pendingFileOperationPaths.Remove(key);
            }

            _fileOperationCount = Math.Max(0, _fileOperationCount - 1);
            if (reservedKeys.Contains(RecycleBinWidgetLocation)) _isRecycleBinEmptying = false;
            if (!_isClosing && !Dispatcher.HasShutdownStarted) UpdateFileOperationButtons();
        }

        private void UpdateFileOperationButtons()
        {
            UpdateUndoFileMoveButton();
            UpdateEmptyRecycleBinCommands();
        }

        private string FormatFileOperationStatus(string message) =>
            HasPendingFileOperations
                ? $"{message}（另有 {_fileOperationCount} 个后台文件任务等待或执行）"
                : message;

        // 输入事件和工作线程只传入已捕获的路径、身份和账本记录。预留与释放均在 UI 线程。
        private bool TryCaptureDisplayedItem(string name, string path, out string identity)
        {
            identity = string.Empty;
            if (!_desktopItems.TryGetValue(name, out var displayedPath) || !PathsEqual(path, displayedPath) ||
                !FileOperationIdentityGuard.TryCapture(path, out identity))
                return false;

            return _appLayout.ItemIdentities.TryGetValue(name, out var scanned) &&
                PathsEqual(scanned.LastKnownPath, path) &&
                string.Equals(scanned.FileId, identity, StringComparison.Ordinal);
        }

        private void RebuildIconsKeepingFileOperationStatus()
        {
            // 延迟重建时用户可能已执行下一步。保留回调开始时的提示。
            string status = StatusText.Text;
            RebuildDesktopIcons();
            StatusText.Text = status;
        }

        private bool TryQueueFileOperation<T>(
            IReadOnlyList<FileOperationJournalEntry> entries, IEnumerable<string> paths,
            string busyMessage, string description,
            Func<CancellationToken, T> execute, Action<T> complete, Action queued)
        {
            if (!TryReserveFileOperation(paths, busyMessage, out var keys))
                return false;

            if (!TryPersistQueuedJournalEntries(entries, out var error))
            {
                ReleaseFileOperation(keys);
                StatusText.Text = $"未排队{description}：操作账本无法安全写入或更新";
                _diagnostics.Log($"{entries[0].Kind} queue journal failed error={error}");
                return false;
            }

            _ = RunFileOperationAsync(entries, keys, description, execute, complete, queued);
            return true;
        }

        private async Task RunFileOperationAsync<T>(
            IReadOnlyList<FileOperationJournalEntry> entries, IReadOnlyList<string> keys, string description,
            Func<CancellationToken, T> execute, Action<T> complete, Action queued)
        {
            T result;
            bool received = false;
            try
            {
                queued();
                result = await _fileOperationService.Enqueue(execute, _lifetimeCts.Token);
                received = true;
            }
            catch (Exception error)
            {
                if (!_isClosing && !Dispatcher.HasShutdownStarted)
                {
                    // 只收束尚未开始的条目。已经进入 Running 的操作留给只读恢复核验。
                    lock (_fileOperationJournalGate)
                    {
                        if (!_fileOperationJournalProtected)
                            CreateJournalCoordinator().CancelQueued(_fileOperationJournal, entries);
                    }
                    _diagnostics.Log($"{entries[0].Kind} queue stopped: {error.Message}");
                    StatusText.Text = error is OperationCanceledException
                        ? $"已取消{description}" : $"{description}未完成，请在操作中心核对";
                }
                return;
            }
            finally
            {
                ReleaseFileOperation(keys);
                if (!received && entries[0].Kind != FileOperationJournalKind.EmptyRecycleBin &&
                    !_isClosing && !Dispatcher.HasShutdownStarted)
                    _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                    {
                        if (!_isClosing) RebuildIconsKeepingFileOperationStatus();
                    }));
            }

            if (!_isClosing && !Dispatcher.HasShutdownStarted)
                complete(result);
        }
    }
}
