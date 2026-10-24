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
                _appLayout.ProcessedUndoLayoutEntryIds ?? new(), StringComparer.OrdinalIgnoreCase);
            foreach (FileOperationJournalEntry undo in _fileOperationJournal.Entries.Where(entry =>
                         entry.Kind == FileOperationJournalKind.UndoMove &&
                         entry.State == FileOperationJournalState.Succeeded &&
                         entry.UndoLayoutReplayVersion == 1))
            {
                processedUndoLayout |= TryProcessUndoLayout(undo, processedIds);
            }

            RebuildFileMoveHistoryFromJournal();
            PublishFileOperationJournalSnapshot();
            if (processedUndoLayout)
            {
                SaveLayout();
                SaveLayoutNow();
            }
        }

        private bool TryProcessUndoLayout(
            FileOperationJournalEntry undo,
            HashSet<string>? processedIds = null)
        {
            _appLayout.ProcessedUndoLayoutEntryIds ??= new();
            processedIds ??= new HashSet<string>(
                _appLayout.ProcessedUndoLayoutEntryIds, StringComparer.OrdinalIgnoreCase);
            if (processedIds.Contains(undo.Id))
            {
                return false;
            }

            FileOperationJournalEntry? original = FindOriginalMoveEntry(undo.UndoOfEntryId);
            if (original?.State != FileOperationJournalState.Succeeded ||
                original.LayoutSnapshot == null ||
                !PathsEqual(undo.SourcePath, original.DestinationPath) ||
                !PathsEqual(undo.DestinationPath, original.SourcePath) ||
                !string.Equals(undo.ExpectedIdentity,
                    original.ResultIdentity ?? original.ExpectedIdentity, StringComparison.Ordinal) ||
                (!string.IsNullOrWhiteSpace(undo.ResultIdentity) &&
                 !string.Equals(undo.ResultIdentity, undo.ExpectedIdentity, StringComparison.Ordinal)))
            {
                _diagnostics.Log($"UNDO_MOVE layout restore skipped: original move evidence mismatch entry={undo.Id}");
                return false;
            }

            FileMoveUndoRecord? record = CreateUndoRecordFromJournalEntry(original);
            if (record == null)
            {
                return false;
            }
            RestoreLayoutAfterUndoCore(record, out bool handled);
            if (!handled)
            {
                return false;
            }

            // No separate journal acknowledgement: restored state and receipt enter the same atomic layout JSON.
            processedIds.Add(undo.Id);
            _appLayout.ProcessedUndoLayoutEntryIds.Add(undo.Id);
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
            if (string.IsNullOrWhiteSpace(entry.SourcePath) ||
                string.IsNullOrWhiteSpace(entry.DestinationPath) ||
                string.IsNullOrWhiteSpace(entry.ExpectedIdentity))
            {
                return null;
            }

            FileOperationLayoutSnapshot snapshot = entry.LayoutSnapshot ?? new();
            return new FileMoveUndoRecord(
                string.IsNullOrWhiteSpace(entry.DisplayName)
                    ? Path.GetFileName(entry.SourcePath)
                    : entry.DisplayName,
                entry.SourcePath,
                entry.DestinationPath,
                snapshot.SourceWorkspaceId,
                snapshot.SourceGroupId,
                FromJournalGroupSnapshot(snapshot.SourceGroup),
                snapshot.SourceGroupItemIndex,
                FromJournalPosition(snapshot.FreePosition),
                FromJournalPosition(snapshot.AutoClassificationOriginalPosition),
                entry.ResultIdentity ?? entry.ExpectedIdentity,
                entry.CompletedUtc ?? entry.RequestedUtc,
                entry.Id);
        }

        private FileOperationLayoutSnapshot CreateJournalLayoutSnapshot(
            PendingPhysicalMove pending) => new()
        {
            SourceWorkspaceId = null,
            SourceGroupId = pending.SourceGroupId,
            SourceGroup = ToJournalGroupSnapshot(pending.SourceGroupSnapshot),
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
                    ? CloneJournalInboxItem(inboxItem)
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
                snapshot.WorkspacePlacements.Add(new FileOperationWorkspacePlacementSnapshot
                {
                    WorkspaceId = _appLayout.ActiveWorkspaceId,
                    SourceGroupId = snapshot.SourceGroupId,
                    SourceGroup = snapshot.SourceGroup,
                    SourceGroupItemIndex = snapshot.SourceGroupItemIndex,
                    FreePosition = snapshot.FreePosition,
                    AutoClassificationOriginalPosition =
                        snapshot.AutoClassificationOriginalPosition
                });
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
                SourceGroup = ToJournalGroupSnapshot(group, displayName),
                SourceGroupItemIndex = groupIndex,
                FreePosition = ToJournalPosition(freePosition),
                AutoClassificationOriginalPosition = ToJournalPosition(autoPosition)
            };
        }

        private static FileOperationPositionSnapshot? ToJournalPosition(IconPosition? position) =>
            position == null
                ? null
                : new FileOperationPositionSnapshot { X = position.X, Y = position.Y };

        private static IconPosition? FromJournalPosition(FileOperationPositionSnapshot? position) =>
            position == null ? null : new IconPosition { X = position.X, Y = position.Y };

        private static FileOperationGroupSnapshot? ToJournalGroupSnapshot(
            GroupInfo? group,
            string? itemName = null) =>
            group == null
                ? null
                : new FileOperationGroupSnapshot
                {
                    Id = group.Id,
                    Name = group.Name,
                    X = group.X,
                    Y = group.Y,
                    Width = group.Width,
                    Height = group.Height,
                    IsCollapsed = group.IsCollapsed,
                    IsAutoCategory = group.IsAutoCategory,
                    AutoCategoryKey = group.AutoCategoryKey,
                    UserRuleId = group.UserRuleId,
                    IsSizeLocked = group.IsSizeLocked,
                    UseUniformTrackWidth = group.UseUniformTrackWidth,
                    DesktopRole = group.DesktopRole,
                    SortMode = group.SortMode.ToString(),
                    ManuallyAssignedItemNames = string.IsNullOrWhiteSpace(itemName)
                        ? group.ManuallyAssignedItemNames.ToList()
                        : group.ManuallyAssignedItemNames
                            .Where(name => name.Equals(itemName, StringComparison.OrdinalIgnoreCase))
                            .ToList()
                };

        private static GroupInfo? FromJournalGroupSnapshot(FileOperationGroupSnapshot? group)
        {
            if (group == null)
            {
                return null;
            }

            _ = Enum.TryParse(group.SortMode, ignoreCase: true, out GroupSortMode sortMode);
            return new GroupInfo
            {
                Id = group.Id,
                Name = group.Name,
                X = group.X,
                Y = group.Y,
                Width = group.Width,
                Height = group.Height,
                IsCollapsed = group.IsCollapsed,
                IsAutoCategory = group.IsAutoCategory,
                AutoCategoryKey = group.AutoCategoryKey,
                UserRuleId = group.UserRuleId,
                IsSizeLocked = group.IsSizeLocked,
                UseUniformTrackWidth = group.UseUniformTrackWidth,
                DesktopRole = group.DesktopRole,
                SortMode = Enum.IsDefined(sortMode) ? sortMode : GroupSortMode.Custom,
                ItemNames = new List<string>(),
                ManuallyAssignedItemNames = (group.ManuallyAssignedItemNames ?? new List<string>())
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList()
            };
        }

        /// <summary>
        /// 恢复真实移动前项目在全部命名工作区中的位置。返回 true 表示不应再应用
        /// 顶部来源快照；currentWorkspaceRestored 仅表示当前根布局也已成功恢复。
        /// </summary>
        private bool RestoreWorkspacePlacementsAfterUndo(
            FileMoveUndoRecord record,
            out bool currentWorkspaceRestored)
        {
            currentWorkspaceRestored = false;
            FileOperationLayoutSnapshot? snapshot =
                FindOriginalMoveEntry(record.JournalEntryId)?.LayoutSnapshot;
            if (snapshot?.WorkspacePlacements == null ||
                snapshot.WorkspacePlacements.Count == 0)
            {
                // 未命名来源的顶部快照不能导入当前命名工作区，旧空列表同样适用。
                return string.IsNullOrWhiteSpace(record.SourceWorkspaceId) &&
                       !string.IsNullOrWhiteSpace(_appLayout.ActiveWorkspaceId);
            }

            foreach (FileOperationWorkspacePlacementSnapshot placement in
                     snapshot.WorkspacePlacements)
            {
                WorkspaceProfileInfo? workspace = _appLayout.Workspaces.FirstOrDefault(candidate =>
                    candidate.Id.Equals(
                        placement.WorkspaceId,
                        StringComparison.OrdinalIgnoreCase));
                if (workspace != null)
                {
                    RestoreWorkspacePlacement(
                        record.DisplayName,
                        placement,
                        workspace.Layout);
                }
            }

            FileOperationWorkspacePlacementSnapshot? activePlacement =
                snapshot.WorkspacePlacements.FirstOrDefault(placement =>
                    placement.WorkspaceId.Equals(
                        _appLayout.ActiveWorkspaceId,
                        StringComparison.OrdinalIgnoreCase));
            if (activePlacement != null)
            {
                RestoreCurrentWorkspacePlacement(record.DisplayName, activePlacement);
                currentWorkspaceRestored = true;
            }
            // 只有来源和当前布局都未命名时，才继续用顶部快照恢复根布局。
            return !string.IsNullOrWhiteSpace(snapshot.SourceWorkspaceId) ||
                   !string.IsNullOrWhiteSpace(_appLayout.ActiveWorkspaceId);
        }

        private void RestoreWorkspacePlacement(
            string displayName,
            FileOperationWorkspacePlacementSnapshot placement,
            WorkspaceLayoutState layout)
        {
            foreach (GroupInfo group in layout.Groups)
            {
                group.ItemNames.RemoveAll(item =>
                    item.Equals(displayName, StringComparison.OrdinalIgnoreCase));
                group.ManuallyAssignedItemNames.RemoveAll(item =>
                    item.Equals(displayName, StringComparison.OrdinalIgnoreCase));
            }
            layout.FreeIcons.Remove(displayName);

            bool canceledAutoCategory = placement.SourceGroup?.IsAutoCategory == true &&
                !string.IsNullOrWhiteSpace(placement.SourceGroupId) &&
                _canceledAutoCategoryGroupIds.Contains(placement.SourceGroupId);
            GroupInfo? originalGroup = !canceledAutoCategory &&
                                       !string.IsNullOrWhiteSpace(placement.SourceGroupId)
                ? layout.Groups.FirstOrDefault(group =>
                    group.Id.Equals(
                        placement.SourceGroupId,
                        StringComparison.OrdinalIgnoreCase))
                : null;
            if (originalGroup == null &&
                placement.SourceGroup != null &&
                !canceledAutoCategory)
            {
                originalGroup = FromJournalGroupSnapshot(placement.SourceGroup);
                if (originalGroup != null)
                {
                    layout.Groups.Add(originalGroup);
                }
            }

            if (originalGroup != null)
            {
                int restoreIndex = Math.Clamp(
                    placement.SourceGroupItemIndex,
                    0,
                    originalGroup.ItemNames.Count);
                originalGroup.ItemNames.Insert(restoreIndex, displayName);
                if (placement.SourceGroup?.ManuallyAssignedItemNames.Contains(
                        displayName,
                        StringComparer.OrdinalIgnoreCase) == true &&
                    !originalGroup.ManuallyAssignedItemNames.Contains(
                        displayName,
                        StringComparer.OrdinalIgnoreCase))
                {
                    originalGroup.ManuallyAssignedItemNames.Add(displayName);
                }
            }
            else
            {
                IconPosition requestedPosition = FromJournalPosition(placement.FreePosition) ??
                    FromJournalPosition(placement.AutoClassificationOriginalPosition) ??
                    CreatePlacementFallbackPosition(placement);
                layout.FreeIcons[displayName] = requestedPosition;
            }

            if (!canceledAutoCategory &&
                placement.AutoClassificationOriginalPosition != null)
            {
                layout.AutoClassificationOriginalPositions[displayName] =
                    FromJournalPosition(placement.AutoClassificationOriginalPosition)!;
            }
        }

        private void RestoreCurrentWorkspacePlacement(
            string displayName,
            FileOperationWorkspacePlacementSnapshot placement)
        {
            var current = new WorkspaceLayoutState
            {
                Groups = _appLayout.Groups,
                FreeIcons = _appLayout.FreeIcons,
                AutoClassificationOriginalPositions =
                    _appLayout.AutoClassificationOriginalPositions
            };
            RestoreWorkspacePlacement(
                displayName,
                placement,
                current);

            GroupInfo? restoredGroup = !string.IsNullOrWhiteSpace(placement.SourceGroupId)
                ? _appLayout.Groups.FirstOrDefault(group =>
                    group.Id.Equals(
                        placement.SourceGroupId,
                        StringComparison.OrdinalIgnoreCase))
                : null;
            if (restoredGroup != null)
            {
                ClampGroupToCanvas(restoredGroup);
                return;
            }

            if (_appLayout.FreeIcons.TryGetValue(displayName, out IconPosition? position))
            {
                ClampIconPosition(position);
                _appLayout.FreeIcons[displayName] = _appLayout.SnapToGrid
                    ? FindAlignedIconPosition(displayName, position) ?? position
                    : position;
            }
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

        private void RestoreItemMetadataAfterUndo(
            FileMoveUndoRecord record,
            DesktopItemIdentityInfo restoredIdentity)
        {
            FileOperationJournalEntry? original = FindOriginalMoveEntry(record.JournalEntryId);
            FileOperationLayoutSnapshot? snapshot = original?.LayoutSnapshot;
            if (snapshot == null)
            {
                return;
            }

            // The next scan must recognize a verified undo as the original item, not a new arrival.
            _appLayout.ItemIdentities[record.DisplayName] = restoredIdentity;

            if (snapshot.ItemTags.Count > 0)
            {
                _appLayout.ItemTags[record.DisplayName] = snapshot.ItemTags
                    .Where(tag => !string.IsNullOrWhiteSpace(tag))
                    .Select(tag => tag.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            else
            {
                _appLayout.ItemTags.Remove(record.DisplayName);
            }

            RestoreOptionalItemTime(
                _appLayout.ItemFirstSeenUtcTicks,
                record.DisplayName,
                snapshot.FirstSeenUtcTicks);
            RestoreOptionalItemTime(
                _appLayout.ItemLastMovedUtcTicks,
                record.DisplayName,
                snapshot.LastMovedUtcTicks);

            if (snapshot.InboxItem != null)
            {
                _appLayout.InboxItems[record.DisplayName] =
                    CloneJournalInboxItem(snapshot.InboxItem);
            }
            else
            {
                _appLayout.InboxItems.Remove(record.DisplayName);
            }
        }

        private static void RestoreOptionalItemTime(
            Dictionary<string, long> destination,
            string displayName,
            long? value)
        {
            if (value.HasValue)
            {
                destination[displayName] = value.Value;
            }
            else
            {
                destination.Remove(displayName);
            }
        }

        private static InboxItemInfo CloneJournalInboxItem(InboxItemInfo item) => new()
        {
            Identity = new DesktopItemIdentityInfo
            {
                Kind = item.Identity.Kind,
                LastKnownPath = item.Identity.LastKnownPath,
                FileId = item.Identity.FileId,
                ShellParsingName = item.Identity.ShellParsingName,
                CreationTimeUtcTicks = item.Identity.CreationTimeUtcTicks,
                LastWriteTimeUtcTicks = item.Identity.LastWriteTimeUtcTicks,
                IsDirectory = item.Identity.IsDirectory
            },
            DetectedUtc = item.DetectedUtc,
            UpdatedUtc = item.UpdatedUtc,
            SuggestedCategoryKey = item.SuggestedCategoryKey,
            SuggestedCategoryName = item.SuggestedCategoryName,
            SuggestedCategoryOrder = item.SuggestedCategoryOrder,
            MatchReason = item.MatchReason,
            Reliability = item.Reliability,
            ReviewState = item.ReviewState
        };

        private void OperationCenterButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OperationCenterWindow(
                CreateOperationCenterJournalSnapshot,
                () => _fileOperationJournalProtected ? _fileOperationJournalError : null,
                () => _fileMoveHistory
                    .Select(record => record.JournalEntryId)
                    .OfType<string>()
                    .ToHashSet(StringComparer.OrdinalIgnoreCase));
            if (_isAttachedToDesktop)
            {
                dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else
            {
                dialog.Owner = this;
            }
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
