// 后台真实文件操作队列、完成回填与布局同步
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private sealed record PendingPhysicalMove(
            string DisplayName,
            string SourcePath,
            string TargetFolderPath,
            bool AllowAutoRename,
            string? SourceGroupId,
            GroupInfo? SourceGroupSnapshot,
            int SourceGroupItemIndex,
            IconPosition? FreePosition,
            IconPosition? AutoClassificationOriginalPosition,
            string SourceIdentity,
            string TargetFolderIdentity);

        private sealed record PhysicalMoveCompletion(
            bool Success,
            bool Canceled,
            string SourcePath,
            string? DestinationPath,
            string? ErrorMessage);

        private sealed record JournaledPhysicalMoveCompletion(
            PhysicalMoveCompletion Operation,
            FileOperationJournalEntry? JournalEntry,
            bool JournalPersisted,
            string? JournalError);

        private sealed record RecycleRequest(
            string DisplayName,
            string FullPath,
            string ExpectedIdentity);

        private sealed record JournaledUndoMoveCompletion(
            UndoMoveCompletion Operation,
            FileOperationJournalEntry? JournalEntry,
            bool JournalPersisted,
            string? JournalError);

        private bool RemoveDesktopItemAfterPhysicalOperation(
            string displayName, string fullPath, string expectedIdentity)
        {
            // 工作线程完成前扫描可能已接纳同名的新文件，旧操作不能清理新项目的布局。
            if (_desktopItems.TryGetValue(displayName, out var currentPath) &&
                (!PathsEqual(currentPath, fullPath) ||
                 !_appLayout.ItemIdentities.TryGetValue(displayName, out var current) ||
                 !PathsEqual(current.LastKnownPath, fullPath) ||
                 !string.Equals(current.FileId, expectedIdentity, StringComparison.Ordinal)))
                return false;

            _undoItemsAwaitingScan.Remove(displayName);
            WorkspaceLayoutManager.RemoveItemPlacements(_appLayout, displayName);
            _appLayout.InboxItems.Remove(displayName);
            _appLayout.ItemTags.Remove(displayName);
            _appLayout.ItemFirstSeenUtcTicks.Remove(displayName);
            _appLayout.ItemLastMovedUtcTicks.Remove(displayName);
            _desktopItems.Remove(displayName);
            _desktopCategories.Remove(displayName);
            InvalidateIconCacheLocations([fullPath]);
            return true;
        }

        internal static void RemoveCompletedRecycleItemsFromSelection(
            ISet<string> selectedItemNames,
            IEnumerable<string> succeededItemNames)
        {
            foreach (string itemName in succeededItemNames)
            {
                selectedItemNames.Remove(itemName);
            }
        }

        private PhysicalFolderMoveResult QueuePhysicalFolderMove(
            PendingPhysicalMove pending)
        {
            if (!EnsureFileOperationJournalAvailable("真实文件移动"))
            {
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!FileOperationIdentityGuard.Matches(
                    pending.SourcePath,
                    pending.SourceIdentity))
            {
                StatusText.Text = $"无法确认“{pending.DisplayName}”仍是当前项目，未排队移动";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!TryPlanPhysicalFolderMove(
                    pending,
                    out string destinationPath,
                    out string planningError))
            {
                StatusText.Text = $"未能移动“{pending.DisplayName}”：{planningError}";
                return PhysicalFolderMoveResult.Rejected;
            }

            FileOperationLayoutSnapshot snapshot = CreateJournalLayoutSnapshot(pending);
            AttachWorkspacePlacementsToSnapshot(snapshot, pending);
            var journalEntry = new FileOperationJournalEntry
            {
                Kind = FileOperationJournalKind.MoveIntoFolder,
                DisplayName = pending.DisplayName,
                SourcePath = pending.SourcePath,
                DestinationPath = destinationPath,
                ExpectedIdentity = pending.SourceIdentity,
                LayoutSnapshot = snapshot
            };

            if (!FileOperationIdentityGuard.Matches(
                    pending.TargetFolderPath,
                    pending.TargetFolderIdentity))
            {
                StatusText.Text = "无法确认目标文件夹身份，未排队移动";
                return PhysicalFolderMoveResult.Rejected;
            }

            return TryQueueFileOperation(
                [journalEntry], [pending.SourcePath, pending.TargetFolderPath, destinationPath],
                $"“{pending.DisplayName}”或目标文件夹已有文件操作正在进行", $"移动“{pending.DisplayName}”",
                token => ExecuteJournaledPhysicalFolderMove(pending, journalEntry, token),
                result => CompletePhysicalFolderMove(pending, result),
                () => ShowQueuedPhysicalMove(pending, journalEntry)) is not null
                ? PhysicalFolderMoveResult.Queued : PhysicalFolderMoveResult.Rejected;
        }

        private void ShowQueuedPhysicalMove(PendingPhysicalMove pending, FileOperationJournalEntry entry)
        {
            StatusText.Text = $"已排队：正在把“{pending.DisplayName}”移入“{Path.GetFileName(pending.TargetFolderPath)}”…";
            // 在 MouseUp 清理完成后再重建。沿用同一路径的新任务不应被旧提示覆盖。
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_isClosing && IsFileOperationPending(pending.SourcePath) &&
                    _fileMoveHistory.Entries.Any(item => item.Id == entry.Id &&
                        item.State is FileOperationJournalState.Queued or FileOperationJournalState.Running))
                    RebuildIconsKeepingFileOperationStatus();
            }));
        }

        private void CompletePhysicalFolderMove(
            PendingPhysicalMove pending, JournaledPhysicalMoveCompletion completion)
        {
            PhysicalMoveCompletion operation = completion.Operation;
            if (operation.Success && operation.DestinationPath != null)
            {
                bool recorded = completion.JournalPersisted && completion.JournalEntry is { } move &&
                    _fileMoveHistory.StatusOf(move.Id) == FileMoveUndoStatus.Candidate;
                if (RemoveDesktopItemAfterPhysicalOperation(pending.DisplayName, pending.SourcePath, pending.SourceIdentity))
                {
                    _selectedItemNames.Remove(pending.DisplayName);
                    RebuildDesktopIconsAndSaveLayout();
                }
                else
                    RebuildDesktopIcons();
                StatusText.Text = FormatFileOperationStatus(
                    recorded
                        ? $"已将“{pending.DisplayName}”移入真实文件夹“{Path.GetFileName(pending.TargetFolderPath)}”，已记入撤销历史"
                        : $"已移动“{pending.DisplayName}”，但账本终态未能可靠确认；不可自动撤销，请在操作中心核对");
                _diagnostics.Log($"MOVE success source={pending.SourcePath}, destination={operation.DestinationPath}, journalPersisted={completion.JournalPersisted}");
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
                return;
            }

            RebuildDesktopIcons();
            if (operation.Canceled)
            {
                StatusText.Text = FormatFileOperationStatus($"已取消移动“{pending.DisplayName}”");
                return;
            }

            string error = string.IsNullOrWhiteSpace(operation.ErrorMessage)
                ? "文件或目标文件夹的状态已经改变"
                : operation.ErrorMessage;
            StatusText.Text = FormatFileOperationStatus($"未能移动“{pending.DisplayName}”");
            _diagnostics.Log($"MOVE failed source={pending.SourcePath}, target={pending.TargetFolderPath}, error={error}");
            MessageBox.Show(
                $"无法移动该项目：{error}",
                "移动失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
        }

        private JournaledPhysicalMoveCompletion ExecuteJournaledPhysicalFolderMove(
            PendingPhysicalMove pending,
            FileOperationJournalEntry journalEntry,
            CancellationToken cancellationToken)
        {
            PhysicalMoveCompletion? operationCompletion = null;
            FileOperationDispatchResult dispatch = DispatchJournaledOperation(
                journalEntry,
                () =>
                {
                    operationCompletion = ExecutePhysicalFolderMove(
                        pending,
                        journalEntry.DestinationPath!,
                        cancellationToken);
                    if (operationCompletion.Canceled)
                    {
                        return new FileOperationExecutionOutcome(
                            FileOperationJournalState.Canceled,
                            ErrorCode: "canceled",
                            ErrorMessage: operationCompletion.ErrorMessage);
                    }
                    if (!operationCompletion.Success)
                    {
                        return FileOperationExecutionOutcome.Failure(
                            "move_failed",
                            operationCompletion.ErrorMessage ?? "文件移动失败。");
                    }

                    if (!FileOperationIdentityGuard.TryCapture(
                            operationCompletion.DestinationPath!,
                            out string resultIdentity) ||
                        !string.Equals(
                            pending.SourceIdentity,
                            resultIdentity,
                            StringComparison.Ordinal))
                    {
                        return new FileOperationExecutionOutcome(
                            FileOperationJournalState.Uncertain,
                            operationCompletion.DestinationPath,
                            ResultIdentity: resultIdentity,
                            ErrorCode: "result_identity_unverified",
                            ErrorMessage: "真实移动已发生，但无法核验移动后项目身份。");
                    }

                    return FileOperationExecutionOutcome.Success(
                        operationCompletion.DestinationPath,
                        resultIdentity);
                });

            operationCompletion ??= new PhysicalMoveCompletion(
                Success: false,
                Canceled: dispatch.Entry.State == FileOperationJournalState.Canceled,
                SourcePath: pending.SourcePath,
                DestinationPath: null,
                ErrorMessage: dispatch.ErrorMessage ?? "操作账本未能写入，真实移动没有执行。");
            return new JournaledPhysicalMoveCompletion(
                operationCompletion,
                dispatch.Entry,
                dispatch.JournalPersisted,
                dispatch.ErrorMessage);
        }

        private static bool TryPlanPhysicalFolderMove(
            PendingPhysicalMove pending,
            out string destinationPath,
            out string errorMessage)
        {
            destinationPath = string.Empty;
            errorMessage = string.Empty;
            bool sourceIsDirectory = Directory.Exists(pending.SourcePath);
            bool sourceIsFile = File.Exists(pending.SourcePath);
            if (!sourceIsDirectory && !sourceIsFile)
            {
                errorMessage = "源项目已不存在";
                return false;
            }

            if (!FileOperationIdentityGuard.Matches(pending.SourcePath, pending.SourceIdentity))
            {
                errorMessage = "源项目已被替换，未执行移动";
                return false;
            }

            if (!Directory.Exists(pending.TargetFolderPath))
            {
                errorMessage = "目标文件夹已不存在";
                return false;
            }

            if (!FileOperationIdentityGuard.Matches(
                    pending.TargetFolderPath,
                    pending.TargetFolderIdentity))
            {
                errorMessage = "目标文件夹已被替换，未执行移动";
                return false;
            }

            string sourceName = Path.GetFileName(Path.TrimEndingDirectorySeparator(pending.SourcePath));
            destinationPath = Path.Combine(pending.TargetFolderPath, sourceName);
            if (File.Exists(destinationPath) || Directory.Exists(destinationPath))
            {
                if (!pending.AllowAutoRename)
                {
                    errorMessage = "目标文件夹中已存在同名项目";
                    return false;
                }

                destinationPath = GetUniqueDestinationPath(
                    pending.TargetFolderPath,
                    sourceName,
                    sourceIsDirectory);
            }

            return true;
        }

        private static PhysicalMoveCompletion ExecutePhysicalFolderMove(
            PendingPhysicalMove pending,
            string destinationPath,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool sourceIsDirectory = Directory.Exists(pending.SourcePath);
            bool sourceIsFile = File.Exists(pending.SourcePath);
            if (!sourceIsDirectory && !sourceIsFile)
            {
                return new PhysicalMoveCompletion(false, false, pending.SourcePath, null, "源项目已不存在");
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!FileOperationIdentityGuard.Matches(pending.SourcePath, pending.SourceIdentity))
            {
                return new PhysicalMoveCompletion(false, false, pending.SourcePath, null, "源项目已被替换，未执行移动");
            }

            if (!FileOperationIdentityGuard.Matches(
                    pending.TargetFolderPath,
                    pending.TargetFolderIdentity))
            {
                return new PhysicalMoveCompletion(false, false, pending.SourcePath, null, "目标文件夹已被替换，未执行移动");
            }

            if (File.Exists(destinationPath) || Directory.Exists(destinationPath))
            {
                return new PhysicalMoveCompletion(false, false, pending.SourcePath, null, "预定目标位置已被占用，未执行移动");
            }

            if (sourceIsDirectory)
            {
                Directory.Move(pending.SourcePath, destinationPath);
            }
            else
            {
                File.Move(pending.SourcePath, destinationPath);
            }

            return new PhysicalMoveCompletion(true, false, pending.SourcePath, destinationPath, null);
        }

        private void QueueRecycleOperation(IReadOnlyList<RecycleRequest> requests)
        {
            if (requests.Count == 0)
            {
                return;
            }

            if (!EnsureFileOperationJournalAvailable("移到回收站"))
            {
                return;
            }

            foreach (RecycleRequest request in requests)
            {
                if (!FileOperationIdentityGuard.Matches(
                        request.FullPath,
                        request.ExpectedIdentity))
                {
                    StatusText.Text = $"无法确认“{request.DisplayName}”仍是当前项目，未排队删除";
                    return;
                }
            }

            string batchId = Guid.NewGuid().ToString("N");
            var entries = requests.Select(request => new FileOperationJournalEntry
            {
                BatchId = batchId,
                Kind = FileOperationJournalKind.MoveToRecycleBin,
                DisplayName = request.DisplayName,
                SourcePath = request.FullPath,
                ExpectedIdentity = request.ExpectedIdentity
            }).ToArray();

            TryQueueFileOperation(
                entries,
                requests.Select(request => request.FullPath),
                "所选项目中已有文件操作正在进行", "回收站操作",
                token => ExecuteJournaledRecycleOperation(entries, token),
                CompleteRecycleOperation,
                () =>
                {
                    RebuildDesktopIcons();
                    StatusText.Text = requests.Count == 1
                        ? $"已排队：正在把“{requests[0].DisplayName}”移到回收站…"
                        : $"已排队：正在把 {requests.Count} 个项目移到回收站…";
                });
        }

        private void CompleteRecycleOperation(RecycleBatchCompletion completion)
        {
            var removed = new List<string>();
            foreach (var entry in completion.ToRemove)
            {
                if (RemoveDesktopItemAfterPhysicalOperation(entry.DisplayName, entry.SourcePath!, entry.ExpectedIdentity!))
                    removed.Add(entry.DisplayName);
                _diagnostics.Log($"RECYCLE success path={entry.SourcePath}");
            }
            RemoveCompletedRecycleItemsFromSelection(_selectedItemNames, removed);
            if (removed.Count > 0)
                RebuildDesktopIconsAndSaveLayout();
            else
                RebuildDesktopIcons();
            RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
            RequestRecycleBinStatusRefresh(changed: true);

            StatusText.Text = FormatFileOperationStatus(completion.Message);
            if (completion.Details != null)
                MessageBox.Show(completion.Details, "回收站操作需要核对", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private RecycleBatchCompletion ExecuteJournaledRecycleOperation(
            IReadOnlyList<FileOperationJournalEntry> entries, CancellationToken token)
        {
            var results = new List<FileOperationDispatchResult>(entries.Count);
            foreach (var entry in entries)
                results.Add(DispatchJournaledOperation(entry, () => RecycleBinOperations.Recycle(
                    entry.SourcePath!, entry.ExpectedIdentity!, RecycleBinOperations.SendToRecycleBin, token)));
            return RecycleBatchCompletion.Summarize(results);
        }

        private bool QueueUndoLastFileMove()
        {
            var availability = CurrentUndoAvailability;
            if (!availability.CanUndo || availability.History.Next is not { } move ||
                CreateUndoRecordFromJournalEntry(move) is not { } record)
            {
                UpdateUndoFileMoveButton();
                StatusText.Text = availability.Hint;
                return false;
            }

            var journalEntry = new FileOperationJournalEntry
            {
                Kind = FileOperationJournalKind.UndoMove,
                DisplayName = record.DisplayName,
                SourcePath = record.DestinationPath,
                DestinationPath = record.SourcePath,
                ExpectedIdentity = record.ItemIdentity,
                UndoOfEntryId = record.JournalEntryId,
                UndoLayoutReplayVersion = 1
            };

            return TryQueueFileOperation(
                [journalEntry], [record.DestinationPath, record.SourcePath],
                "已有文件操作正在进行，请完成后再撤销", "撤销文件移动",
                token => ExecuteJournaledUndoFileMove(record, journalEntry, token),
                result => CompleteUndoFileMove(record, result),
                () => StatusText.Text = $"已排队：正在撤销“{record.DisplayName}”的文件移动…") is not null;
        }

        private void CompleteUndoFileMove(FileMoveUndoRecord record, JournaledUndoMoveCompletion completion)
        {
            UndoMoveCompletion operation = completion.Operation;
            if (operation.Kind == UndoMoveCompletionKind.Success)
            {
                // A scan taken before undo can still be waiting to apply and remove the restored group item.
                CancelActiveDesktopRefresh();
                if (completion.JournalEntry != null)
                {
                    TryProcessUndoLayout(completion.JournalEntry);
                }
                SaveLayout();
                string status = completion.JournalPersisted &&
                                completion.JournalEntry?.State == FileOperationJournalState.Succeeded
                    ? $"已撤销“{record.DisplayName}”的文件移动"
                    : $"“{record.DisplayName}”已移回原位置，但账本终态未能可靠保存；请在操作中心核对";
                RequestDesktopRefresh(clearIconCache: true, statusMessage: status);
                _diagnostics.Log($"UNDO_MOVE success source={record.SourcePath}, destination={record.DestinationPath}, journalPersisted={completion.JournalPersisted}");
                return;
            }

            RebuildDesktopIcons();
            if (operation.Kind is UndoMoveCompletionKind.DestinationMissing or UndoMoveCompletionKind.DestinationChanged
                or UndoMoveCompletionKind.DestinationUnverified or UndoMoveCompletionKind.SourceParentUnavailable)
            {
                StatusText.Text = FormatFileOperationStatus($"未撤销“{record.DisplayName}”：{operation.FailureMessage}");
                _diagnostics.Log($"UNDO_MOVE {operation.Kind} destination={record.DestinationPath}");
                return;
            }

            if (operation.Kind == UndoMoveCompletionKind.SourceOccupied)
            {
                StatusText.Text = FormatFileOperationStatus("撤销失败：原位置存在同名项目");
                MessageBox.Show(
                    $"原位置已经存在同名项目，无法撤销：\n\n{record.SourcePath}",
                    "无法撤销文件移动",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            if (operation.Kind == UndoMoveCompletionKind.Canceled)
            {
                StatusText.Text = FormatFileOperationStatus("撤销操作已取消");
                return;
            }

            string error = operation.ErrorMessage ?? "未知错误";
            StatusText.Text = FormatFileOperationStatus("无法撤销文件移动");
            _diagnostics.Log($"UNDO_MOVE failed error={error}");
            MessageBox.Show(
                $"无法撤销文件移动：{error}",
                "撤销失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        private JournaledUndoMoveCompletion ExecuteJournaledUndoFileMove(
            FileMoveUndoRecord record,
            FileOperationJournalEntry journalEntry,
            CancellationToken cancellationToken)
        {
            UndoMoveCompletion? operationCompletion = null;
            FileOperationDispatchResult dispatch = DispatchJournaledOperation(
                journalEntry,
                () =>
                {
                    operationCompletion = FileMoveUndoExecutor.Execute(
                        record.DestinationPath, record.SourcePath, record.ItemIdentity, cancellationToken);
                    if (operationCompletion.Kind == UndoMoveCompletionKind.Success)
                    {
                        if (!FileOperationIdentityGuard.TryCapture(
                                record.SourcePath,
                                out string resultIdentity) ||
                            !string.Equals(
                                record.ItemIdentity,
                                resultIdentity,
                                StringComparison.Ordinal))
                        {
                            return new FileOperationExecutionOutcome(
                                FileOperationJournalState.Uncertain,
                                record.SourcePath,
                                ResultIdentity: resultIdentity,
                                ErrorCode: "undo_result_identity_unverified",
                                ErrorMessage: "撤销移动已发生，但无法核验移回后项目身份。");
                        }
                        return FileOperationExecutionOutcome.Success(
                            record.SourcePath,
                            resultIdentity);
                    }
                    if (operationCompletion.Kind == UndoMoveCompletionKind.Canceled)
                    {
                        return new FileOperationExecutionOutcome(
                            FileOperationJournalState.Canceled,
                            ErrorCode: "canceled",
                            ErrorMessage: operationCompletion.ErrorMessage);
                    }

                    return FileOperationExecutionOutcome.Failure(
                        operationCompletion.Kind.ToString(),
                        operationCompletion.FailureMessage);
                });

            operationCompletion ??= new UndoMoveCompletion(
                dispatch.Entry.State == FileOperationJournalState.Canceled
                    ? UndoMoveCompletionKind.Canceled
                    : UndoMoveCompletionKind.Failed,
                dispatch.ErrorMessage ?? "操作账本未能写入，真实撤销没有执行。");
            return new JournaledUndoMoveCompletion(
                operationCompletion,
                dispatch.Entry,
                dispatch.JournalPersisted,
                dispatch.ErrorMessage);
        }

        private bool RestoreLayoutAfterUndo(FileMoveUndoRecord record) =>
            RestoreLayoutAfterUndoCore(record, out _);

        private bool RestoreLayoutAfterUndoCore(FileMoveUndoRecord record, out bool handled)
        {
            handled = false;
            DesktopItemIdentityInfo restoredIdentity = CreateDesktopItemIdentity(
                record.SourcePath, out FileAttributes? knownAttributes);
            if (!knownAttributes.HasValue || string.IsNullOrWhiteSpace(restoredIdentity.FileId) ||
                !string.Equals(restoredIdentity.FileId, record.ItemIdentity, StringComparison.Ordinal))
            {
                // A verified replacement is a final safe skip; an unavailable identity can be checked next startup.
                handled = knownAttributes.HasValue && !string.IsNullOrWhiteSpace(restoredIdentity.FileId);
                _diagnostics.Log($"UNDO_MOVE layout restore skipped: source identity changed or unavailable path={record.SourcePath}");
                return false;
            }

            handled = true;
            if (record.Snapshot == null)
                return false;
            _undoItemsAwaitingScan[record.DisplayName] = restoredIdentity;
            if (!FileMoveUndoLayout.Restore(_appLayout, record.DisplayName, restoredIdentity, record.Snapshot,
                    _canceledAutoCategoryGroupIds, CreatePlacementFallbackPosition))
                return false;

            if (_appLayout.FreeIcons.TryGetValue(record.DisplayName, out var position))
            {
                ClampIconPosition(position);
                if (_appLayout.SnapToGrid)
                    _appLayout.FreeIcons[record.DisplayName] =
                        FindAlignedIconPosition(record.DisplayName, position) ?? position;
            }
            else if (_appLayout.Groups.FirstOrDefault(group =>
                         group.ItemNames.Contains(record.DisplayName, StringComparer.OrdinalIgnoreCase)) is { } restored)
            {
                ClampGroupToCanvas(restored);
            }
            SetSmartLayoutUndoSnapshot(null);
            return true;
        }

        private static IconPosition CreatePlacementFallbackPosition(
            FileOperationWorkspacePlacementSnapshot placement)
        {
            FileOperationGroupSnapshot? group = placement.SourceGroup;
            if (group == null)
            {
                return new IconPosition { X = GridOriginX, Y = GridOriginY };
            }

            int index = Math.Max(0, placement.SourceGroupItemIndex);
            return new IconPosition
            {
                X = group.X + (index % 3) * IconCellWidth,
                Y = group.Y + 36 + (index / 3) * IconCellHeight
            };
        }
    }
}
