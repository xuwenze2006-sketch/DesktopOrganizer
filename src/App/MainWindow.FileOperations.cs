// 后台真实文件操作队列、完成回填与布局同步
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private sealed record PendingPhysicalMove(
            string DisplayName,
            PhysicalFolderMoveRequest Move,
            string? SourceGroupId,
            GroupInfo? SourceGroupSnapshot,
            int SourceGroupItemIndex,
            IconPosition? FreePosition,
            IconPosition? AutoClassificationOriginalPosition);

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

            _appLayout.UndoItemsAwaitingScan.Remove(displayName);
            WorkspaceLayoutManager.RemoveItemPlacements(_appLayout, displayName);
            RemoveFileOrganizationMetadata(displayName);
            _appLayout.ItemIdentities.Remove(displayName);
            _desktopItems.Remove(displayName);
            _desktopCategories.Remove(displayName);
            _reliableDesktopCategoryNames.Remove(displayName);
            _pendingAutoClassificationCandidates.Remove(displayName);
            if (string.Equals(_groupRangeSelectionAnchor?.ItemName, displayName, StringComparison.OrdinalIgnoreCase))
                _groupRangeSelectionAnchor = null;
            if (string.Equals(_lastIconMenuAnchor, displayName, StringComparison.OrdinalIgnoreCase))
                _lastIconMenuAnchor = null;
            InvalidateIconCacheLocations([fullPath]);
            return true;
        }

        private void RemoveFileOrganizationMetadata(string name)
        {
            _appLayout.InboxItems.Remove(name);
            _appLayout.ItemTags.Remove(name);
            _appLayout.ItemFirstSeenUtcTicks.Remove(name);
            _appLayout.ItemLastMovedUtcTicks.Remove(name);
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
                    pending.Move.SourcePath,
                    pending.Move.SourceIdentity))
            {
                StatusText.Text = $"无法确认“{pending.DisplayName}”仍是当前项目，未排队移动";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!pending.Move.TryPlan(out string destinationPath, out string planningError))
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
                SourcePath = pending.Move.SourcePath,
                DestinationPath = destinationPath,
                ExpectedIdentity = pending.Move.SourceIdentity,
                LayoutSnapshot = snapshot
            };

            if (!FileOperationIdentityGuard.Matches(
                    pending.Move.TargetFolderPath,
                    pending.Move.TargetFolderIdentity))
            {
                StatusText.Text = "无法确认目标文件夹身份，未排队移动";
                return PhysicalFolderMoveResult.Rejected;
            }

            return TryQueueFileOperation(
                [journalEntry], [pending.Move.SourcePath, pending.Move.TargetFolderPath, destinationPath],
                $"“{pending.DisplayName}”或目标文件夹已有文件操作正在进行", $"移动“{pending.DisplayName}”",
                token => ExecuteJournaledPhysicalFolderMove(pending.Move, journalEntry, token),
                result => CompletePhysicalFolderMove(pending, result),
                () => ShowQueuedPhysicalMove(pending, journalEntry)) is not null
                ? PhysicalFolderMoveResult.Queued : PhysicalFolderMoveResult.Rejected;
        }

        private void ShowQueuedPhysicalMove(PendingPhysicalMove pending, FileOperationJournalEntry entry)
        {
            StatusText.Text = $"已排队：正在把“{pending.DisplayName}”移入“{Path.GetFileName(pending.Move.TargetFolderPath)}”…";
            // 在 MouseUp 清理完成后再重建。沿用同一路径的新任务不应被旧提示覆盖。
            _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_isClosing && IsFileOperationPending(pending.Move.SourcePath) &&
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
                if (RemoveDesktopItemAfterPhysicalOperation(pending.DisplayName, pending.Move.SourcePath, pending.Move.SourceIdentity))
                {
                    _selectedItemNames.Remove(pending.DisplayName);
                    RebuildDesktopIconsAndSaveLayout();
                }
                else
                    RebuildDesktopIcons();
                StatusText.Text = FormatFileOperationStatus(
                    recorded
                        ? $"已将“{pending.DisplayName}”移入真实文件夹“{Path.GetFileName(pending.Move.TargetFolderPath)}”，已记入撤销历史"
                        : $"已移动“{pending.DisplayName}”，但账本终态未能可靠确认；不可自动撤销，请在操作中心核对");
                _diagnostics.Log($"MOVE success source={pending.Move.SourcePath}, destination={operation.DestinationPath}, journalPersisted={completion.JournalPersisted}");
                RequestRefreshAfterFileChange(StatusText.Text);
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
            _diagnostics.Log($"MOVE failed source={pending.Move.SourcePath}, target={pending.Move.TargetFolderPath}, error={error}");
            MessageBox.Show(
                $"无法移动该项目：{error}",
                "移动失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            RequestRefreshAfterFileChange(StatusText.Text);
        }

        private JournaledPhysicalMoveCompletion ExecuteJournaledPhysicalFolderMove(
            PhysicalFolderMoveRequest move,
            FileOperationJournalEntry journalEntry,
            CancellationToken cancellationToken)
        {
            PhysicalMoveCompletion? operationCompletion = null;
            FileOperationDispatchResult dispatch = DispatchJournaledOperation(
                journalEntry,
                () =>
                {
                    operationCompletion = ExecutePhysicalFolderMove(
                        move,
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
                            move.SourceIdentity,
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
                SourcePath: move.SourcePath,
                DestinationPath: null,
                ErrorMessage: dispatch.ErrorMessage ?? "操作账本未能写入，真实移动没有执行。");
            return new JournaledPhysicalMoveCompletion(
                operationCompletion,
                dispatch.Entry,
                dispatch.JournalPersisted,
                dispatch.ErrorMessage);
        }

        private static PhysicalMoveCompletion ExecutePhysicalFolderMove(
            PhysicalFolderMoveRequest move,
            string destinationPath,
            CancellationToken cancellationToken)
        {
            if (move.CheckBeforeMove(destinationPath, cancellationToken, out bool sourceIsDirectory) is { } error)
                return new PhysicalMoveCompletion(false, false, move.SourcePath, null, error);

            if (sourceIsDirectory)
            {
                Directory.Move(move.SourcePath, destinationPath);
            }
            else
            {
                File.Move(move.SourcePath, destinationPath);
            }

            return new PhysicalMoveCompletion(true, false, move.SourcePath, destinationPath, null);
        }

        private void ConfirmSingleRecycle(RecycleRequest request, bool isDirectory,
            Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> confirm)
        {
            string itemType = isDirectory ? "文件夹" : "文件";
            ConfirmRecycleOperation([request],
                $"确定把这个{itemType}移到 Windows 回收站吗？\n\n{request.DisplayName}\n{request.FullPath}\n\n这会删除真实桌面项目，但通常可以从回收站恢复。",
                "删除到回收站", confirm);
        }

        private void ConfirmRecycleOperation(IReadOnlyList<RecycleRequest> requests, string message, string title,
            Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> confirm)
        {
            var paths = _desktopPaths;
            if (requests.Count == 0 ||
                confirm(message, title, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                return;
            }

            if (requests.Any(r => !IsCurrentFileConfirmation(paths, r.DisplayName, r.FullPath, r.ExpectedIdentity)))
            {
                StatusText.Text = "桌面位置或项目已变化，未排队删除，请刷新后重试";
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
            RequestRecycleBinStatusRefresh(changed: true);

            StatusText.Text = FormatFileOperationStatus(completion.Message);
            RequestRefreshAfterFileChange(StatusText.Text);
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
                if (completion.JournalEntry != null)
                {
                    TryProcessUndoLayout(completion.JournalEntry);
                }
                SaveLayout();
                string status = completion.JournalPersisted &&
                                completion.JournalEntry?.State == FileOperationJournalState.Succeeded
                    ? $"已撤销“{record.DisplayName}”的文件移动"
                    : $"“{record.DisplayName}”已移回原位置，但账本终态未能可靠保存；请在操作中心核对";
                RequestRefreshAfterFileChange(status, clearIconCache: true);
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
            DesktopItemIdentityInfo restoredIdentity = DesktopItemIdentityReader.ReadFile(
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
            _appLayout.UndoItemsAwaitingScan.Add(record.DisplayName);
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
