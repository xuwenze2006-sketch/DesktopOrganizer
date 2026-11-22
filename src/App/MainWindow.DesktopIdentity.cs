// 桌面项目稳定身份与重命名布局迁移
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        internal sealed record DesktopItemRenameCandidate(
            string OldName,
            string NewName,
            string OldFullPath,
            string NewFullPath,
            string Source);

        private static DesktopItemIdentityInfo CreateDesktopItemIdentity(string fullPath, out FileAttributes? knownAttributes)
        {
            knownAttributes = null;
            string normalizedPath = NormalizePersistedPath(fullPath);
            bool isDirectory = false;
            long? creationTimeUtcTicks = null;
            long? lastWriteTimeUtcTicks = null;

            try
            {
                // 只缓存本次调用的元数据，避免类型和两个时间分别查询文件系统。
                var metadata = new FileInfo(fullPath);
                metadata.Refresh();
                FileAttributes attributes = metadata.Attributes;
                // FileInfo 对缺失路径返回 -1；其中包含 Directory 位，不能当作已知目录。
                if (attributes != (FileAttributes)(-1))
                {
                    isDirectory = attributes.HasFlag(FileAttributes.Directory);
                    knownAttributes = attributes;
                    DateTime creationTimeUtc = metadata.CreationTimeUtc;
                    if (creationTimeUtc > DateTime.UnixEpoch)
                    {
                        creationTimeUtcTicks = creationTimeUtc.Ticks;
                    }
                    DateTime lastWriteTimeUtc = metadata.LastWriteTimeUtc;
                    if (lastWriteTimeUtc > DateTime.UnixEpoch)
                    {
                        lastWriteTimeUtcTicks = lastWriteTimeUtc.Ticks;
                    }
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Shell 可能正在替换文件；FileId 仍可独立尝试，下一次刷新会补齐元数据。
            }

            _ = NativeMethods.TryGetFileIdentity(fullPath, out string? fileId);
            return new DesktopItemIdentityInfo
            {
                Kind = DesktopItemKind.FileSystem,
                LastKnownPath = normalizedPath,
                FileId = fileId,
                CreationTimeUtcTicks = creationTimeUtcTicks,
                LastWriteTimeUtcTicks = lastWriteTimeUtcTicks,
                IsDirectory = isDirectory
            };
        }


        private static DesktopItemIdentityInfo CreateShellDesktopItemIdentity(
            string encodedLocation,
            string parsingName,
            bool isFolder)
        {
            return new DesktopItemIdentityInfo
            {
                Kind = DesktopItemKind.ShellNamespace,
                LastKnownPath = encodedLocation,
                ShellParsingName = parsingName,
                IsDirectory = isFolder
            };
        }

        private static string NormalizePersistedPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            string trimmed = path.Trim();
            if (ShellItemLocation.TryDecode(trimmed, out _, out _))
            {
                return trimmed;
            }

            try
            {
                return Path.GetFullPath(trimmed);
            }
            catch (Exception exception) when (
                exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return trimmed;
            }
        }

        private static bool PathsEqual(string? first, string? second)
        {
            if (string.Equals(first, second, StringComparison.Ordinal))
                return true;
            string normalizedFirst = NormalizePersistedPath(first);
            string normalizedSecond = NormalizePersistedPath(second);
            return ShellItemLocation.AreEquivalent(normalizedFirst, normalizedSecond);
        }

        private void QueueDesktopRename(string? oldFullPath, string? newFullPath)
        {
            string oldPath = NormalizePersistedPath(oldFullPath);
            string newPath = NormalizePersistedPath(newFullPath);
            if (string.IsNullOrWhiteSpace(oldPath) ||
                string.IsNullOrWhiteSpace(newPath) ||
                string.Equals(oldPath, newPath, StringComparison.Ordinal))
            {
                return;
            }

            lock (_desktopRenameLock)
            {
                // 合并同一防抖窗口内的连续重命名：A -> B -> C 最终记录为 A -> C。
                int chainedIndex = _pendingDesktopRenames.FindLastIndex(operation =>
                    PathsEqual(operation.NewFullPath, oldPath));
                if (chainedIndex >= 0)
                {
                    DesktopRenameOperation chained = _pendingDesktopRenames[chainedIndex];
                    _pendingDesktopRenames[chainedIndex] = chained with { NewFullPath = newPath };
                }
                else
                {
                    _pendingDesktopRenames.Add(new DesktopRenameOperation(oldPath, newPath));
                }

                // FileSystemWatcher 缓冲区异常时仍有 FileId 对账兜底，不允许事件队列无限增长。
                if (_pendingDesktopRenames.Count > 64)
                {
                    _pendingDesktopRenames.RemoveRange(0, _pendingDesktopRenames.Count - 64);
                }
            }
        }

        private List<DesktopRenameOperation> DrainDesktopRenames()
        {
            lock (_desktopRenameLock)
            {
                if (_pendingDesktopRenames.Count == 0)
                {
                    return new List<DesktopRenameOperation>();
                }

                var operations = new List<DesktopRenameOperation>(_pendingDesktopRenames);
                _pendingDesktopRenames.Clear();
                return operations;
            }
        }

        private bool ReconcileDesktopItemIdentities(
            DesktopScanSnapshot snapshot,
            out Dictionary<string, string> confirmedRenames)
        {
            var renameMap = new Dictionary<string, DesktopItemRenameCandidate>(StringComparer.OrdinalIgnoreCase);

            foreach (DesktopRenameOperation operation in DrainDesktopRenames())
            {
                if (TryCreateWatcherRenameCandidate(
                        operation,
                        snapshot,
                        out DesktopItemRenameCandidate? candidate) &&
                    candidate is not null)
                {
                    renameMap[candidate.OldName] = candidate;
                }
            }

            ReconcileDesktopIdentityRenames(_appLayout.ItemIdentities, snapshot.Identities, renameMap);
            confirmedRenames = renameMap.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.NewName,
                StringComparer.OrdinalIgnoreCase);
            bool changed = ApplyDesktopRenameBatch(renameMap.Values.ToList());
            changed |= ReplacePersistedDesktopIdentities(snapshot.Identities);
            return changed;
        }

        internal static void ReconcileDesktopIdentityRenames(
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> previous,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> next,
            Dictionary<string, DesktopItemRenameCandidate> renameMap)
        {
            // 同名项目只索引一次，同时保留实际大小写供布局迁移使用。
            // TryAdd 保持原线性查找的首次匹配语义，不依赖输入字典的比较器。
            var nextByName = new Dictionary<string, KeyValuePair<string, DesktopItemIdentityInfo>>(
                next.Count, StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, DesktopItemIdentityInfo> entry in next)
            {
                nextByName.TryAdd(entry.Key, entry);
            }

            // Shell 虚拟项目的显示名称会随系统语言、命名空间扩展或冲突消解变化。
            // parsing name 是稳定身份，因此用它迁移布局，而不是把显示名称当作永久主键。
            Dictionary<string, List<KeyValuePair<string, DesktopItemIdentityInfo>>> nextByShellParsingName = next
                .Where(pair => pair.Value.Kind == DesktopItemKind.ShellNamespace &&
                               !string.IsNullOrWhiteSpace(pair.Value.ShellParsingName))
                .GroupBy(pair => pair.Value.ShellParsingName!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

            // Watcher 在程序未运行、缓冲区溢出或文件系统不完整上报时可能没有事件。
            // 使用上次保存的卷序列号 + 文件 ID 与本次扫描结果进行二次对账。
            Dictionary<string, List<KeyValuePair<string, DesktopItemIdentityInfo>>> nextByFileId = next
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Value.FileId))
                .GroupBy(pair => pair.Value.FileId!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.OrdinalIgnoreCase);

            foreach ((string oldName, DesktopItemIdentityInfo oldIdentity) in previous)
            {
                if (renameMap.ContainsKey(oldName))
                {
                    continue;
                }

                if (oldIdentity.Kind == DesktopItemKind.ShellNamespace)
                {
                    if (nextByName.TryGetValue(oldName, out KeyValuePair<string, DesktopItemIdentityInfo> shellSameName) &&
                        ShellIdentityMatches(oldIdentity, shellSameName.Value))
                    {
                        if (!string.Equals(oldName, shellSameName.Key, StringComparison.Ordinal))
                        {
                            renameMap[oldName] = new DesktopItemRenameCandidate(
                                oldName,
                                shellSameName.Key,
                                oldIdentity.LastKnownPath,
                                shellSameName.Value.LastKnownPath,
                                "shell-case");
                        }
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(oldIdentity.ShellParsingName) ||
                        !nextByShellParsingName.TryGetValue(
                            oldIdentity.ShellParsingName,
                            out List<KeyValuePair<string, DesktopItemIdentityInfo>>? shellCandidates))
                    {
                        continue;
                    }

                    List<KeyValuePair<string, DesktopItemIdentityInfo>> shellMatches = shellCandidates
                        .Where(candidate => ShellIdentityMatches(oldIdentity, candidate.Value))
                        .ToList();
                    if (shellMatches.Count == 1 &&
                        !string.Equals(oldName, shellMatches[0].Key, StringComparison.Ordinal))
                    {
                        KeyValuePair<string, DesktopItemIdentityInfo> shellMatch = shellMatches[0];
                        renameMap[oldName] = new DesktopItemRenameCandidate(
                            oldName,
                            shellMatch.Key,
                            oldIdentity.LastKnownPath,
                            shellMatch.Value.LastKnownPath,
                            "shell-parsing-name");
                    }
                    continue;
                }

                if (nextByName.TryGetValue(oldName, out KeyValuePair<string, DesktopItemIdentityInfo> sameName) &&
                    PhysicalIdentityMatches(oldIdentity, sameName.Value))
                {
                    if (!string.Equals(oldName, sameName.Key, StringComparison.Ordinal))
                    {
                        renameMap[oldName] = new DesktopItemRenameCandidate(
                            oldName,
                            sameName.Key,
                            oldIdentity.LastKnownPath,
                            sameName.Value.LastKnownPath,
                            "file-id-case");
                    }
                    continue;
                }

                if (string.IsNullOrWhiteSpace(oldIdentity.FileId) ||
                    !nextByFileId.TryGetValue(oldIdentity.FileId, out List<KeyValuePair<string, DesktopItemIdentityInfo>>? candidates))
                {
                    continue;
                }

                List<KeyValuePair<string, DesktopItemIdentityInfo>> matchingCandidates = candidates
                    .Where(candidate => PhysicalIdentityMatches(oldIdentity, candidate.Value))
                    .ToList();

                // 硬链接等场景可能让多个名称共享文件 ID；存在歧义时不自动迁移。
                if (matchingCandidates.Count != 1)
                {
                    continue;
                }

                KeyValuePair<string, DesktopItemIdentityInfo> fileMatch = matchingCandidates[0];
                if (!string.Equals(oldName, fileMatch.Key, StringComparison.Ordinal))
                {
                    renameMap[oldName] = new DesktopItemRenameCandidate(
                        oldName,
                        fileMatch.Key,
                        oldIdentity.LastKnownPath,
                        fileMatch.Value.LastKnownPath,
                        "file-id");
                }
            }

            // 两个旧项目不应同时迁移到同一名称；这种情况通常来自硬链接或不完整事件。
            HashSet<string> ambiguousTargets = renameMap.Values
                .GroupBy(candidate => candidate.NewName, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Select(candidate => candidate.OldName)
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string oldName in renameMap
                         .Where(pair => ambiguousTargets.Contains(pair.Value.NewName))
                         .Select(pair => pair.Key)
                         .ToList())
            {
                renameMap.Remove(oldName);
            }
        }

        private bool TryCreateWatcherRenameCandidate(
            DesktopRenameOperation operation,
            DesktopScanSnapshot snapshot,
            out DesktopItemRenameCandidate? candidate)
        {
            candidate = null;
            string oldName = Path.GetFileName(operation.OldFullPath);
            string newName = Path.GetFileName(operation.NewFullPath);
            if (string.IsNullOrWhiteSpace(oldName) ||
                string.IsNullOrWhiteSpace(newName) ||
                oldName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                newName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) ||
                !snapshot.Items.TryGetValue(newName, out string? scannedNewPath) ||
                !PathsEqual(scannedNewPath, operation.NewFullPath))
            {
                return false;
            }

            _appLayout.ItemIdentities.TryGetValue(
                oldName,
                out DesktopItemIdentityInfo? storedIdentity);
            bool oldPathKnown =
                (_desktopItems.TryGetValue(oldName, out string? currentOldPath) &&
                 PathsEqual(currentOldPath, operation.OldFullPath)) ||
                (storedIdentity != null &&
                 PathsEqual(storedIdentity.LastKnownPath, operation.OldFullPath));

            snapshot.Identities.TryGetValue(
                newName,
                out DesktopItemIdentityInfo? scannedIdentity);
            if (!oldPathKnown ||
                !WatcherRenameIdentitiesAreCompatible(storedIdentity, scannedIdentity))
            {
                return false;
            }

            candidate = new DesktopItemRenameCandidate(
                oldName,
                newName,
                operation.OldFullPath,
                operation.NewFullPath,
                "watcher");
            return true;
        }

        internal static bool WatcherRenameIdentitiesAreCompatible(
            DesktopItemIdentityInfo? storedIdentity,
            DesktopItemIdentityInfo? scannedIdentity)
        {
            bool bothHaveStablePhysicalIdentities =
                storedIdentity?.Kind == DesktopItemKind.FileSystem &&
                scannedIdentity?.Kind == DesktopItemKind.FileSystem &&
                !string.IsNullOrWhiteSpace(storedIdentity.FileId) &&
                !string.IsNullOrWhiteSpace(scannedIdentity.FileId);
            return !bothHaveStablePhysicalIdentities ||
                PhysicalIdentityMatches(storedIdentity!, scannedIdentity!);
        }

        private bool ApplyDesktopRenameBatch(IReadOnlyCollection<DesktopItemRenameCandidate> renames)
        {
            if (renames.Count == 0)
            {
                return false;
            }

            var renameMap = renames.ToDictionary(
                candidate => candidate.OldName,
                candidate => candidate,
                StringComparer.OrdinalIgnoreCase);
            var targetNames = renames
                .Select(candidate => candidate.NewName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            TransformDictionaryKeys(_appLayout.FreeIcons, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.AutoClassificationOriginalPositions, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.ItemIdentities, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.InboxItems, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.ItemTags, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.ItemFirstSeenUtcTicks, renameMap, targetNames);
            TransformDictionaryKeys(_appLayout.ItemLastMovedUtcTicks, renameMap, targetNames);
            foreach (WorkspaceProfileInfo workspace in _appLayout.Workspaces)
            {
                TransformDictionaryKeys(workspace.Layout.FreeIcons, renameMap, targetNames);
                TransformDictionaryKeys(
                    workspace.Layout.AutoClassificationOriginalPositions,
                    renameMap,
                    targetNames);
                foreach (GroupInfo group in workspace.Layout.Groups)
                {
                    group.ItemNames = TransformNameList(group.ItemNames, renameMap, targetNames);
                    group.ManuallyAssignedItemNames = TransformNameList(
                        group.ManuallyAssignedItemNames,
                        renameMap,
                        targetNames);
                }
            }
            if (_pushPreviewOriginalPositions != null)
            {
                TransformDictionaryKeys(_pushPreviewOriginalPositions, renameMap, targetNames);
            }
            if (_pushPreviewPositions != null)
            {
                TransformDictionaryKeys(_pushPreviewPositions, renameMap, targetNames);
            }

            foreach (GroupInfo group in _appLayout.Groups)
            {
                group.ItemNames = TransformNameList(group.ItemNames, renameMap, targetNames);
                group.ManuallyAssignedItemNames = TransformNameList(
                    group.ManuallyAssignedItemNames,
                    renameMap,
                    targetNames);
            }

            List<string> selectedNames = TransformNameList(
                _selectedItemNames.ToList(),
                renameMap,
                targetNames);
            _selectedItemNames.Clear();
            foreach (string selectedName in selectedNames)
            {
                _selectedItemNames.Add(selectedName);
            }

            if (_groupRangeSelectionAnchor != null)
            {
                string? transformedAnchorName = TransformSingleName(
                    _groupRangeSelectionAnchor.ItemName,
                    renameMap,
                    targetNames);
                _groupRangeSelectionAnchor = string.IsNullOrWhiteSpace(transformedAnchorName)
                    ? null
                    : _groupRangeSelectionAnchor with { ItemName = transformedAnchorName };
            }

            _pushPreviewDraggedName = TransformSingleName(_pushPreviewDraggedName, renameMap, targetNames);
            _pushPreviewTargetName = TransformSingleName(_pushPreviewTargetName, renameMap, targetNames);
            UpdateFileMoveHistoryAfterRenames(renames, renameMap, targetNames);

            // 保留逐条诊断，一批改名只打开一次日志文件。
            _diagnostics.LogBatch(renames.Select(rename =>
                $"LAYOUT_RENAME source={rename.Source}, old={rename.OldName}, new={rename.NewName}, oldPath={rename.OldFullPath}, newPath={rename.NewFullPath}"));

            return true;
        }

        private static void TransformDictionaryKeys<T>(
            Dictionary<string, T> dictionary,
            IReadOnlyDictionary<string, DesktopItemRenameCandidate> renameMap,
            IReadOnlySet<string> targetNames)
        {
            List<KeyValuePair<string, T>> entries = dictionary.ToList();
            dictionary.Clear();

            // 先写入被迁移项目，确保旧目标名称的过期状态不能覆盖新状态。
            foreach ((string name, T value) in entries)
            {
                if (renameMap.TryGetValue(name, out DesktopItemRenameCandidate? rename))
                {
                    dictionary[rename.NewName] = value;
                }
            }

            foreach ((string name, T value) in entries)
            {
                if (renameMap.ContainsKey(name) || targetNames.Contains(name) || dictionary.ContainsKey(name))
                {
                    continue;
                }

                dictionary[name] = value;
            }
        }

        private static List<string> TransformNameList(
            IEnumerable<string> names,
            IReadOnlyDictionary<string, DesktopItemRenameCandidate> renameMap,
            IReadOnlySet<string> targetNames)
        {
            var transformed = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names)
            {
                string? transformedName = TransformSingleName(name, renameMap, targetNames);
                if (!string.IsNullOrWhiteSpace(transformedName) && seen.Add(transformedName))
                {
                    transformed.Add(transformedName);
                }
            }

            return transformed;
        }

        private static string? TransformSingleName(
            string? name,
            IReadOnlyDictionary<string, DesktopItemRenameCandidate> renameMap,
            IReadOnlySet<string> targetNames)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return name;
            }

            if (renameMap.TryGetValue(name, out DesktopItemRenameCandidate? rename))
            {
                return rename.NewName;
            }

            return targetNames.Contains(name) ? null : name;
        }

        private void UpdateFileMoveHistoryAfterRenames(
            IReadOnlyCollection<DesktopItemRenameCandidate> renames,
            IReadOnlyDictionary<string, DesktopItemRenameCandidate> renameMap,
            IReadOnlySet<string> targetNames)
        {
            for (LinkedListNode<FileMoveUndoRecord>? node = _fileMoveHistory.First;
                 node != null;
                 node = node.Next)
            {
                FileMoveUndoRecord record = node.Value;
                string displayName = TransformSingleName(record.DisplayName, renameMap, targetNames)
                    ?? record.DisplayName;
                string sourcePath = TransformPath(record.SourcePath, renames);
                string destinationPath = TransformPath(record.DestinationPath, renames);

                if (record.SourceGroupSnapshot != null)
                {
                    record.SourceGroupSnapshot.ItemNames = TransformNameList(
                        record.SourceGroupSnapshot.ItemNames,
                        renameMap,
                        targetNames);
                    record.SourceGroupSnapshot.ManuallyAssignedItemNames = TransformNameList(
                        record.SourceGroupSnapshot.ManuallyAssignedItemNames,
                        renameMap,
                        targetNames);
                }

                if (!displayName.Equals(record.DisplayName, StringComparison.Ordinal) ||
                    !sourcePath.Equals(record.SourcePath, StringComparison.Ordinal) ||
                    !destinationPath.Equals(record.DestinationPath, StringComparison.Ordinal))
                {
                    node.Value = record with
                    {
                        DisplayName = displayName,
                        SourcePath = sourcePath,
                        DestinationPath = destinationPath
                    };
                }
            }
        }

        private static string TransformPath(
            string path,
            IReadOnlyCollection<DesktopItemRenameCandidate> renames)
        {
            DesktopItemRenameCandidate? rename = renames.FirstOrDefault(candidate =>
                PathsEqual(path, candidate.OldFullPath));
            return rename?.NewFullPath ?? path;
        }

        private static bool ShellIdentityMatches(
            DesktopItemIdentityInfo first,
            DesktopItemIdentityInfo second)
        {
            return first.Kind == DesktopItemKind.ShellNamespace &&
                   second.Kind == DesktopItemKind.ShellNamespace &&
                   !string.IsNullOrWhiteSpace(first.ShellParsingName) &&
                   !string.IsNullOrWhiteSpace(second.ShellParsingName) &&
                   string.Equals(
                       first.ShellParsingName,
                       second.ShellParsingName,
                       StringComparison.OrdinalIgnoreCase);
        }

        private static bool PhysicalIdentityMatches(
            DesktopItemIdentityInfo first,
            DesktopItemIdentityInfo second)
        {
            if (first.Kind != DesktopItemKind.FileSystem ||
                second.Kind != DesktopItemKind.FileSystem ||
                string.IsNullOrWhiteSpace(first.FileId) ||
                string.IsNullOrWhiteSpace(second.FileId) ||
                !first.FileId.Equals(second.FileId, StringComparison.OrdinalIgnoreCase) ||
                first.IsDirectory != second.IsDirectory)
            {
                return false;
            }

            return !first.CreationTimeUtcTicks.HasValue ||
                   !second.CreationTimeUtcTicks.HasValue ||
                   first.CreationTimeUtcTicks.Value == second.CreationTimeUtcTicks.Value;
        }

        private static bool DesktopIdentityMapsEqual(
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> current,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> next)
        {
            if (current.Count != next.Count)
            {
                return false;
            }

            var currentByName = GetSnapshotNameLookup(current);
            foreach ((string name, DesktopItemIdentityInfo nextIdentity) in next)
            {
                if (!currentByName.TryGetValue(name, out string? originalName, out var currentIdentity) ||
                    !string.Equals(originalName, name, StringComparison.Ordinal) ||
                    !IdentityMetadataEquals(currentIdentity, nextIdentity))
                {
                    return false;
                }
            }

            return true;
        }

        // 忽略大小写查找时也取回键的原始拼写，避免漏掉仅大小写变化的重命名。
        private static Dictionary<string, TValue>.AlternateLookup<ReadOnlySpan<char>> GetSnapshotNameLookup<TValue>(
            IReadOnlyDictionary<string, TValue> source)
        {
            if (source is Dictionary<string, TValue> dictionary && dictionary.Comparer == StringComparer.OrdinalIgnoreCase)
                return dictionary.GetAlternateLookup<ReadOnlySpan<char>>();

            // 其他比较器和只读集合沿用首次匹配的语义，并保留原键和值。
            var byName = new Dictionary<string, TValue>(source.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var entry in source)
                byName.TryAdd(entry.Key, entry.Value);
            return byName.GetAlternateLookup<ReadOnlySpan<char>>();
        }

        private static bool IdentityMetadataEquals(
            DesktopItemIdentityInfo first,
            DesktopItemIdentityInfo second)
        {
            return first.Kind == second.Kind &&
                   PathsEqual(first.LastKnownPath, second.LastKnownPath) &&
                   string.Equals(first.FileId, second.FileId, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(first.ShellParsingName, second.ShellParsingName, StringComparison.OrdinalIgnoreCase) &&
                   first.CreationTimeUtcTicks == second.CreationTimeUtcTicks &&
                   first.LastWriteTimeUtcTicks == second.LastWriteTimeUtcTicks &&
                   first.IsDirectory == second.IsDirectory;
        }

        private bool HasUnreadableKnownDesktopIdentity(
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> identities)
        {
            foreach ((string name, DesktopItemIdentityInfo identity) in identities)
            {
                if (identity.Kind == DesktopItemKind.FileSystem &&
                    string.IsNullOrWhiteSpace(identity.FileId) &&
                    _appLayout.ItemIdentities.TryGetValue(name, out DesktopItemIdentityInfo? previous) &&
                    previous is { Kind: DesktopItemKind.FileSystem } &&
                    !string.IsNullOrWhiteSpace(previous.FileId) &&
                    PathsEqual(previous.LastKnownPath, identity.LastKnownPath))
                {
                    // A replacement can remain enumerable while its identity cannot be read.
                    // Accepting old ID -> no ID -> new ID would bridge two different files by path.
                    return true;
                }
            }

            return false;
        }

        private bool ReplacePersistedDesktopIdentities(
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> identities)
        {
            if (DesktopIdentityMapsEqual(_appLayout.ItemIdentities, identities))
            {
                return false;
            }

            var replacement = new Dictionary<string, DesktopItemIdentityInfo>(StringComparer.OrdinalIgnoreCase);
            foreach ((string name, DesktopItemIdentityInfo identity) in identities)
            {
                replacement[name] = new DesktopItemIdentityInfo
                {
                    Kind = identity.Kind,
                    LastKnownPath = identity.LastKnownPath,
                    FileId = identity.FileId,
                    ShellParsingName = identity.ShellParsingName,
                    CreationTimeUtcTicks = identity.CreationTimeUtcTicks,
                    LastWriteTimeUtcTicks = identity.LastWriteTimeUtcTicks,
                    IsDirectory = identity.IsDirectory
                };
            }

            _appLayout.ItemIdentities = replacement;
            return true;
        }
    }
}
