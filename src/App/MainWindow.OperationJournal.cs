// 跨会话真实文件操作账本、只读恢复核验与历史重建
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private sealed record FileOperationRecoveryBackup(
            FileOperationJournalEntry Entry,
            FileOperationJournalState State,
            DateTime? CompletedUtc,
            string? ErrorCode,
            string? ErrorMessage,
            string? ResultIdentity,
            int UndoLayoutReplayVersion);

        private void InitializeFileOperationJournal()
        {
            FileOperationJournalLoadResult loaded = _fileOperationJournalStore.Load();
            if (loaded.IsProtected || loaded.Journal == null)
            {
                ProtectFileOperationJournal(
                    loaded.ErrorMessage ?? "操作账本无法安全读取。");
                _fileOperationJournal = new FileOperationJournalData();
                PublishFileOperationJournalSnapshot();
                return;
            }

            _fileOperationJournal = loaded.Journal;
            List<FileOperationRecoveryBackup> recoveryBackups = _fileOperationJournal.Entries
                .Where(entry => !FileOperationJournalStateMachine.IsTerminal(entry.State))
                .Select(entry => new FileOperationRecoveryBackup(
                    entry,
                    entry.State,
                    entry.CompletedUtc,
                    entry.ErrorCode,
                    entry.ErrorMessage,
                    entry.ResultIdentity,
                    entry.UndoLayoutReplayVersion))
                .ToList();
            var recoveryEvaluator = new FileOperationRecoveryEvaluator();
            IReadOnlyList<FileOperationJournalRecoveryChange> recoveryChanges =
                FileOperationJournalRecovery.Apply(
                    _fileOperationJournal,
                    recoveryEvaluator,
                    DateTime.UtcNow);
            // Persist the replay contract with the recovered terminal state, before touching layout.
            // A second crash can then resume even though recovery no longer changes that terminal entry.
            foreach (FileOperationRecoveryBackup backup in recoveryBackups.Where(backup =>
                         backup.Entry.Kind == FileOperationJournalKind.UndoMove &&
                         backup.Entry.State == FileOperationJournalState.Succeeded))
            {
                backup.Entry.UndoLayoutReplayVersion = 1;
            }
            if (recoveryChanges.Count > 0 && !_fileOperationJournalStore.TrySave(
                    _fileOperationJournal,
                    out string? recoverySaveError))
            {
                foreach (FileOperationRecoveryBackup backup in recoveryBackups)
                {
                    backup.Entry.State = backup.State;
                    backup.Entry.CompletedUtc = backup.CompletedUtc;
                    backup.Entry.ErrorCode = backup.ErrorCode;
                    backup.Entry.ErrorMessage = backup.ErrorMessage;
                    backup.Entry.ResultIdentity = backup.ResultIdentity;
                    backup.Entry.UndoLayoutReplayVersion = backup.UndoLayoutReplayVersion;
                }
                ProtectFileOperationJournal(
                    recoverySaveError ?? "恢复核验结果无法写入操作账本。");
            }

            bool processedUndoLayout = false;
            var processedIds = new HashSet<string>(
                _appLayout.ProcessedUndoLayoutEntryIds ??= new(), StringComparer.OrdinalIgnoreCase);
            foreach (var request in FileMoveUndoReplay.Pending(_fileOperationJournal.Entries, processedIds))
            {
                processedUndoLayout |= ApplyUndoLayout(request);
            }

            RebuildFileMoveHistoryFromJournal();
            PublishFileOperationJournalSnapshot();
            if (processedUndoLayout)
            {
                SaveLayout();
                SaveLayoutNow();
            }
        }

        private void TryProcessUndoLayout(FileOperationJournalEntry undo)
        {
            var original = FindOriginalMoveEntry(undo.UndoOfEntryId);
            if (original?.LayoutSnapshot == null || !FileMoveUndoReplay.Matches(undo, original) ||
                _appLayout.ProcessedUndoLayoutEntryIds.Contains(undo.Id, StringComparer.OrdinalIgnoreCase))
                return;

            ApplyUndoLayout(new(undo, original, Superseded: false));
        }

        private bool ApplyUndoLayout(FileMoveUndoReplay.Request request)
        {
            if (!request.Superseded)
            {
                var record = CreateUndoRecordFromJournalEntry(request.Move);
                if (record == null)
                    return false;

                RestoreLayoutAfterUndoCore(record, out bool handled);
                if (!handled)
                    return false;
            }

            // 回执与布局原子保存。已被后续撤销取代的记录只写回执，不再触碰当前布局。
            _appLayout.ProcessedUndoLayoutEntryIds.Add(request.Undo.Id);
            return true;
        }

        private bool EnsureFileOperationJournalAvailable(string operationDescription)
        {
            if (!_fileOperationJournalProtected)
            {
                return true;
            }

            string detail = string.IsNullOrWhiteSpace(_fileOperationJournalError)
                ? "操作账本当前不可用。"
                : _fileOperationJournalError;
            StatusText.Text = $"未执行{operationDescription}：操作账本处于保护状态";
            MessageBox.Show(
                $"为避免产生无法追踪的真实文件变化，本次操作没有执行。\n\n{detail}\n\n" +
                "请先保留并检查 operation-journal.json；程序不会自动重试。",
                "真实文件操作已阻止",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return false;
        }

        private void ProtectFileOperationJournal(string errorMessage)
        {
            lock (_fileOperationJournalGate)
            {
                _fileOperationJournalError = string.IsNullOrWhiteSpace(errorMessage)
                    ? "操作账本不可用。"
                    : errorMessage;
                _fileOperationJournalProtected = true;
                _diagnostics.Log($"JOURNAL protected error={_fileOperationJournalError}");
            }
        }

        private FileOperationDispatchResult DispatchJournaledOperation(
            FileOperationJournalEntry entry,
            Func<FileOperationExecutionOutcome> operation)
        {
            if (_fileOperationJournalProtected)
            {
                return new FileOperationDispatchResult(
                    Executed: false,
                    JournalPersisted: false,
                    Entry: entry,
                    ErrorMessage: _fileOperationJournalError ?? "操作账本处于保护状态。");
            }

            var coordinator = new FileOperationWriteAheadCoordinator(
                _fileOperationJournalStore,
                afterPersisted: _ => PublishFileOperationJournalSnapshot(),
                journalGate: _fileOperationJournalGate);
            FileOperationDispatchResult result = coordinator.DispatchQueued(
                _fileOperationJournal,
                entry,
                operation,
                canStart: () => !_fileOperationJournalProtected);
            if (!result.JournalPersisted)
            {
                ProtectFileOperationJournal(
                    result.ErrorMessage ?? "操作账本写入失败。");
            }
            return result;
        }

        private bool TryPersistQueuedJournalEntries(
            IReadOnlyList<FileOperationJournalEntry> entries,
            out string errorMessage)
        {
            lock (_fileOperationJournalGate)
            {
                errorMessage = string.Empty;
                if (_fileOperationJournalProtected)
                {
                    errorMessage = _fileOperationJournalError ?? "操作账本处于保护状态。";
                    return false;
                }

                var coordinator = new FileOperationWriteAheadCoordinator(
                    _fileOperationJournalStore,
                    afterPersisted: _ => PublishFileOperationJournalSnapshot(),
                    journalGate: _fileOperationJournalGate);
                if (coordinator.TryQueue(
                        _fileOperationJournal,
                        entries,
                        out string? queueError))
                {
                    return true;
                }

                errorMessage = queueError ?? "Queued 状态未能落盘。";
                ProtectFileOperationJournal(errorMessage);
                return false;
            }
        }

        private void PublishFileOperationJournalSnapshot()
        {
            _fileOperationJournalDisplayEntries = _fileOperationJournal.Entries
                .Select(CloneJournalEntryForDisplay)
                .OrderByDescending(entry => entry.RequestedUtc)
                .ToList();
        }

        private static FileOperationJournalEntry CloneJournalEntryForDisplay(
            FileOperationJournalEntry entry) => new()
        {
            Id = entry.Id,
            BatchId = entry.BatchId,
            Kind = entry.Kind,
            State = entry.State,
            DisplayName = entry.DisplayName,
            SourcePath = entry.SourcePath,
            DestinationPath = entry.DestinationPath,
            ExpectedIdentity = entry.ExpectedIdentity,
            ResultIdentity = entry.ResultIdentity,
            RequestedUtc = entry.RequestedUtc,
            StartedUtc = entry.StartedUtc,
            CompletedUtc = entry.CompletedUtc,
            ErrorCode = entry.ErrorCode,
            ErrorMessage = entry.ErrorMessage,
            UndoOfEntryId = entry.UndoOfEntryId,
            UndoLayoutReplayVersion = entry.UndoLayoutReplayVersion,
            IsAggregate = entry.IsAggregate
        };

        private FileOperationJournalEntry? FindOriginalMoveEntry(string? entryId) =>
            string.IsNullOrWhiteSpace(entryId)
                ? null
                : _fileOperationJournal.Entries.FirstOrDefault(entry =>
                    entry.Id.Equals(entryId, StringComparison.OrdinalIgnoreCase) &&
                    entry.Kind == FileOperationJournalKind.MoveIntoFolder);

        private void RebuildFileMoveHistoryFromJournal()
        {
            _fileMoveHistory.Clear();
            var successfullyUndone = new HashSet<string>(
                _fileOperationJournal.Entries
                    .Where(entry =>
                        entry.Kind == FileOperationJournalKind.UndoMove &&
                        entry.State == FileOperationJournalState.Succeeded &&
                        !string.IsNullOrWhiteSpace(entry.UndoOfEntryId))
                    .Select(entry => entry.UndoOfEntryId!),
                StringComparer.OrdinalIgnoreCase);

            foreach (FileOperationJournalEntry entry in _fileOperationJournal.Entries
                         .Where(entry =>
                             entry.Kind == FileOperationJournalKind.MoveIntoFolder &&
                             entry.State == FileOperationJournalState.Succeeded &&
                             !successfullyUndone.Contains(entry.Id))
                         .OrderByDescending(entry => entry.CompletedUtc ?? entry.RequestedUtc)
                         .Take(20)
                         .Reverse())
            {
                FileMoveUndoRecord? record = CreateUndoRecordFromJournalEntry(entry);
                if (record != null)
                {
                    PushFileMoveHistory(record);
                }
            }
            UpdateUndoFileMoveButton();
        }

        private static FileMoveUndoRecord? CreateUndoRecordFromJournalEntry(
            FileOperationJournalEntry entry)
        {
            if (!FileMoveUndoReplay.IsValidMove(entry))
                return null;

            return new FileMoveUndoRecord(
                Path.GetFileName(entry.SourcePath!), entry.SourcePath!, entry.DestinationPath!,
                entry.ExpectedIdentity!, entry.Id, entry.LayoutSnapshot);
        }

        private FileOperationLayoutSnapshot CreateJournalLayoutSnapshot(
            PendingPhysicalMove pending) => new()
        {
            SourceWorkspaceId = null,
            SourceGroupId = pending.SourceGroupId,
            SourceGroup = FileMoveUndoLayout.ToJournalGroupSnapshot(pending.SourceGroupSnapshot),
            SourceGroupItemIndex = pending.SourceGroupItemIndex,
            FreePosition = ToJournalPosition(pending.FreePosition),
            AutoClassificationOriginalPosition = ToJournalPosition(
                pending.AutoClassificationOriginalPosition),
            ItemTags = _appLayout.ItemTags.TryGetValue(
                pending.DisplayName,
                out List<string>? tags)
                    ? tags.ToList()
                    : new List<string>(),
            FirstSeenUtcTicks = _appLayout.ItemFirstSeenUtcTicks.TryGetValue(
                pending.DisplayName,
                out long firstSeen)
                    ? firstSeen
                    : null,
            LastMovedUtcTicks = _appLayout.ItemLastMovedUtcTicks.TryGetValue(
                pending.DisplayName,
                out long lastMoved)
                    ? lastMoved
                    : null,
            InboxItem = _appLayout.InboxItems.TryGetValue(
                pending.DisplayName,
                out InboxItemInfo? inboxItem)
                    ? inboxItem.Copy()
                    : null
        };

        private void AttachWorkspacePlacementsToSnapshot(
            FileOperationLayoutSnapshot snapshot,
            PendingPhysicalMove pending)
        {
            snapshot.SourceWorkspaceId = _appLayout.ActiveWorkspaceId;
            snapshot.WorkspacePlacements.Clear();
            if (!string.IsNullOrWhiteSpace(_appLayout.ActiveWorkspaceId))
            {
                snapshot.WorkspacePlacements.Add(FileMoveUndoLayout.SourcePlacement(snapshot));
            }

            foreach (WorkspaceProfileInfo workspace in _appLayout.Workspaces)
            {
                if (workspace.Id.Equals(
                        _appLayout.ActiveWorkspaceId,
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FileOperationWorkspacePlacementSnapshot? placement =
                    CaptureWorkspacePlacement(
                        workspace.Id,
                        workspace.Layout,
                        pending.DisplayName);
                if (placement != null)
                {
                    snapshot.WorkspacePlacements.Add(placement);
                }
            }
        }

        private static FileOperationWorkspacePlacementSnapshot? CaptureWorkspacePlacement(
            string workspaceId,
            WorkspaceLayoutState layout,
            string displayName)
        {
            GroupInfo? group = layout.Groups.FirstOrDefault(candidate =>
                candidate.ItemNames.Contains(displayName, StringComparer.OrdinalIgnoreCase));
            int groupIndex = group?.ItemNames.FindIndex(item =>
                item.Equals(displayName, StringComparison.OrdinalIgnoreCase)) ?? -1;
            layout.FreeIcons.TryGetValue(displayName, out IconPosition? freePosition);
            layout.AutoClassificationOriginalPositions.TryGetValue(
                displayName,
                out IconPosition? autoPosition);
            if (group == null && freePosition == null && autoPosition == null)
            {
                return null;
            }

            return new FileOperationWorkspacePlacementSnapshot
            {
                WorkspaceId = workspaceId,
                SourceGroupId = group?.Id,
                SourceGroup = FileMoveUndoLayout.ToJournalGroupSnapshot(group, displayName),
                SourceGroupItemIndex = groupIndex,
                FreePosition = ToJournalPosition(freePosition),
                AutoClassificationOriginalPosition = ToJournalPosition(autoPosition)
            };
        }

        private static FileOperationPositionSnapshot? ToJournalPosition(IconPosition? position) =>
            position == null
                ? null
                : new FileOperationPositionSnapshot { X = position.X, Y = position.Y };

        private void OperationCenterButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OperationCenterWindow(
                CreateOperationCenterJournalSnapshot,
                () => _fileOperationJournalProtected ? _fileOperationJournalError : null,
                () => _fileMoveHistory
                    .Select(record => record.JournalEntryId)
                    .OfType<string>()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));
            ConfigureModalDialogOwner(dialog);
            dialog.ShowDialog();
        }

        private FileOperationJournalData CreateOperationCenterJournalSnapshot()
        {
            IReadOnlyList<FileOperationJournalEntry> entries =
                _fileOperationJournalDisplayEntries;
            return new FileOperationJournalData
            {
                Entries = entries
                    .Select(CloneJournalEntryForDisplay)
                    .ToList()
            };
        }
    }
}
