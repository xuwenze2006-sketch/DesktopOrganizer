namespace DesktopOrganizer
{
    /// <summary>待整理项目当前所处的人工审阅状态。</summary>
    internal enum InboxReviewState
    {
        Pending,
        Deferred
    }

    /// <summary>
    /// 分类建议的证据可靠性。Conservative 只能用于展示，不能触发接受或自动归组。
    /// </summary>
    internal enum ClassificationReliability
    {
        Conservative,
        Reliable
    }

    /// <summary>一个待整理项目及最近一次完整扫描提供的分类建议。</summary>
    internal sealed class InboxItemInfo
    {
        public DesktopItemIdentityInfo Identity { get; set; } = new();
        public DateTime DetectedUtc { get; set; }
        public DateTime UpdatedUtc { get; set; }
        public string SuggestedCategoryKey { get; set; } = string.Empty;
        public string SuggestedCategoryName { get; set; } = string.Empty;
        public int SuggestedCategoryOrder { get; set; }
        public string MatchReason { get; set; } = string.Empty;
        public ClassificationReliability Reliability { get; set; }
        public InboxReviewState ReviewState { get; set; }

        internal InboxItemInfo Copy() => CopyWithIdentity(Identity);

        internal InboxItemInfo CopyWithIdentity(DesktopItemIdentityInfo identity) => new()
        {
            Identity = identity.Copy(),
            DetectedUtc = DetectedUtc,
            UpdatedUtc = UpdatedUtc,
            SuggestedCategoryKey = SuggestedCategoryKey,
            SuggestedCategoryName = SuggestedCategoryName,
            SuggestedCategoryOrder = SuggestedCategoryOrder,
            MatchReason = MatchReason,
            Reliability = Reliability,
            ReviewState = ReviewState
        };
    }

    /// <summary>扫描阶段交给收件箱的分类建议；不包含任何文件系统操作。</summary>
    internal sealed record InboxClassificationSuggestion(
        DesktopCategoryDefinition Category,
        ClassificationReliability Reliability,
        string MatchReason);

    internal sealed record InboxReconcileResult(
        bool BaselineEstablished,
        bool BaselineChanged,
        bool Changed,
        int Added,
        int Updated,
        int Removed);

    internal sealed record InboxAcceptancePlan(
        string DisplayName,
        DesktopCategoryDefinition TargetCategory,
        DesktopItemIdentityInfo ExpectedIdentity);

    internal enum InboxActionOutcome
    {
        Planned,
        Applied,
        NoChange,
        NotFound,
        StaleIdentity,
        Unreliable,
        ManualGroupProtected,
        InvalidManualGroup
    }

    internal sealed record InboxActionResult(
        InboxActionOutcome Outcome,
        bool Changed)
    {
        public bool Succeeded => Outcome is
            InboxActionOutcome.Planned or
            InboxActionOutcome.Applied or
            InboxActionOutcome.NoChange;
    }

    /// <summary>
    /// 待整理收件箱的纯内存模型服务。调用方负责提供已经完成的桌面扫描、分类建议和当前布局；
    /// 本类型不枚举目录、不读取文件，也不执行移动、重命名或删除。
    /// </summary>
    internal static class InboxQueueManager
    {
        private const string MissingEvidenceReason = "当前完整扫描未提供分类证据";

        public static InboxReconcileResult Reconcile(
            Dictionary<string, InboxItemInfo> inbox,
            bool baselineEstablished,
            bool completeScan,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> previousIdentities,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            IReadOnlyDictionary<string, InboxClassificationSuggestion> suggestions,
            DateTime utcNow,
            IReadOnlyDictionary<string, string>? confirmedRenames = null)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(previousIdentities);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            ArgumentNullException.ThrowIfNull(suggestions);

            bool reconcileConfirmedRenamesOnly = !completeScan && confirmedRenames?.Count > 0;
            if (!completeScan && !reconcileConfirmedRenamesOnly)
            {
                return new InboxReconcileResult(
                    baselineEstablished,
                    BaselineChanged: false,
                    Changed: false,
                    Added: 0,
                    Updated: 0,
                    Removed: 0);
            }

            Dictionary<string, InboxItemInfo> working = CloneInbox(inbox);
            HashSet<string>? confirmedRenameSources = confirmedRenames?.Keys
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            HashSet<string>? confirmedRenameTargets = confirmedRenames?.Values
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            int added = 0;
            int updated = 0;
            int removed = 0;
            ReconciliationIdentityLookup? currentLookup = null;
            ReconciliationIdentityLookup? previousLookup = null;

            foreach ((string oldName, InboxItemInfo oldEntry) in working.ToList())
            {
                bool confirmedRenameTarget = confirmedRenameTargets?.Contains(oldName) == true;
                if (reconcileConfirmedRenamesOnly && !confirmedRenameTarget)
                {
                    continue;
                }

                currentLookup ??= new ReconciliationIdentityLookup(currentIdentities);
                string? currentName = confirmedRenameTarget
                    ? currentLookup.FindActualName(oldName)
                    : currentLookup.FindUniqueCurrentName(oldName, oldEntry.Identity);
                if (currentName == null)
                {
                    working.Remove(oldName);
                    removed++;
                    continue;
                }

                InboxItemInfo refreshed = oldEntry.CopyWithIdentity(currentIdentities[currentName]);
                if (TryGetActualEntry(
                        suggestions,
                        currentName,
                        out InboxClassificationSuggestion? suggestion) &&
                    suggestion is not null)
                {
                    ApplySuggestion(refreshed, suggestion);
                }
                else
                {
                    refreshed.Reliability = ClassificationReliability.Conservative;
                    refreshed.MatchReason = MissingEvidenceReason;
                }

                bool keyChanged = !string.Equals(oldName, currentName, StringComparison.Ordinal);
                bool valueChanged = !InboxEntriesEqual(oldEntry, refreshed);
                if (keyChanged || valueChanged)
                {
                    refreshed.UpdatedUtc = utcNow;
                }

                if (keyChanged)
                {
                    working.Remove(oldName);
                }
                working[currentName] = refreshed;

                if (keyChanged || valueChanged)
                {
                    updated++;
                }
            }

            if (baselineEstablished)
            {
                foreach ((string currentName, DesktopItemIdentityInfo currentIdentity) in currentIdentities)
                {
                    bool confirmedRenameSource = confirmedRenameSources?.Contains(currentName) == true;
                    if (reconcileConfirmedRenamesOnly && !confirmedRenameSource)
                    {
                        continue;
                    }

                    if (confirmedRenameTargets?.Contains(currentName) == true)
                    {
                        continue;
                    }

                    if ((!confirmedRenameSource &&
                         (previousLookup ??= new ReconciliationIdentityLookup(previousIdentities))
                             .IsKnownIdentity(currentName, currentIdentity)) ||
                        !TryGetActualEntry(
                            suggestions,
                            currentName,
                            out InboxClassificationSuggestion? suggestion) ||
                        suggestion is null)
                    {
                        continue;
                    }

                    working.Remove(currentName);

                    var entry = new InboxItemInfo
                    {
                        Identity = currentIdentity.Copy(),
                        DetectedUtc = utcNow,
                        UpdatedUtc = utcNow,
                        ReviewState = InboxReviewState.Pending
                    };
                    ApplySuggestion(entry, suggestion);
                    working[currentName] = entry;
                    added++;
                }
            }

            bool changed = !InboxDictionariesEqual(inbox, working);
            if (changed)
            {
                // All entries in working already own copies of their identity data.
                inbox.Clear();
                foreach ((string name, InboxItemInfo entry) in working)
                {
                    inbox[name] = entry;
                }
            }

            return new InboxReconcileResult(
                BaselineEstablished: completeScan || baselineEstablished,
                BaselineChanged: completeScan && !baselineEstablished,
                Changed: changed,
                Added: added,
                Updated: updated,
                Removed: removed);
        }

        public static InboxActionResult TryCreateAcceptancePlan(
            IReadOnlyDictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            IEnumerable<GroupInfo> groups,
            string displayName,
            out InboxAcceptancePlan? plan)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            ArgumentNullException.ThrowIfNull(groups);
            return PlanAcceptance(inbox, currentIdentities, ManualGroupMembership.Index(groups), displayName, out plan);
        }

        private static InboxActionResult PlanAcceptance(
            IReadOnlyDictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            IReadOnlyDictionary<string, GroupInfo> protectedItems,
            string displayName,
            out InboxAcceptancePlan? plan)
        {
            plan = null;

            if (!TryGetCurrentEntry(
                    inbox,
                    currentIdentities,
                    displayName,
                    out string? actualName,
                    out InboxItemInfo? entry,
                    out DesktopItemIdentityInfo? currentIdentity,
                    out InboxActionResult rejection))
            {
                return rejection;
            }

            if (entry!.Reliability != ClassificationReliability.Reliable)
            {
                return new InboxActionResult(InboxActionOutcome.Unreliable, Changed: false);
            }

            if (protectedItems.ContainsKey(actualName!))
            {
                return new InboxActionResult(
                    InboxActionOutcome.ManualGroupProtected,
                    Changed: false);
            }

            plan = new InboxAcceptancePlan(
                actualName!,
                new DesktopCategoryDefinition(
                    entry.SuggestedCategoryKey,
                    entry.SuggestedCategoryName,
                    entry.SuggestedCategoryOrder),
                currentIdentity!.Copy());
            return new InboxActionResult(InboxActionOutcome.Planned, Changed: false);
        }

        public static IReadOnlyList<InboxAcceptancePlan> PlanAutomaticAcceptances(
            IReadOnlyDictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            IEnumerable<GroupInfo> groups,
            bool paused,
            IReadOnlySet<string>? candidates = null)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            ArgumentNullException.ThrowIfNull(groups);
            if (paused)
            {
                return Array.Empty<InboxAcceptancePlan>();
            }

            var protectedItems = ManualGroupMembership.Index(groups);
            var plans = new List<InboxAcceptancePlan>();
            foreach ((string displayName, InboxItemInfo entry) in inbox
                         .Where(pair => candidates == null || candidates.Contains(pair.Key))
                         .OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                if (entry is null || entry.ReviewState != InboxReviewState.Pending)
                {
                    continue;
                }

                InboxActionResult result = PlanAcceptance(
                    inbox,
                    currentIdentities,
                    protectedItems,
                    displayName,
                    out InboxAcceptancePlan? plan);
                if (result.Outcome == InboxActionOutcome.Planned && plan is not null)
                {
                    plans.Add(plan);
                }
            }

            return plans;
        }

        public static InboxActionResult CompleteAcceptance(
            Dictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            InboxAcceptancePlan plan)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            ArgumentNullException.ThrowIfNull(plan);

            if (!TryGetCurrentEntry(
                    inbox,
                    currentIdentities,
                    plan.DisplayName,
                    out string? actualName,
                    out InboxItemInfo? entry,
                    out DesktopItemIdentityInfo? currentIdentity,
                    out InboxActionResult rejection))
            {
                return rejection;
            }

            if (!IdentitiesMatch(entry!.Identity, plan.ExpectedIdentity) ||
                !IdentitiesMatch(currentIdentity!, plan.ExpectedIdentity))
            {
                return new InboxActionResult(InboxActionOutcome.StaleIdentity, Changed: false);
            }

            inbox.Remove(FindActualKey(inbox, actualName!)!);
            return new InboxActionResult(InboxActionOutcome.Applied, Changed: true);
        }

        public static InboxActionResult Defer(
            Dictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            string displayName,
            DateTime utcNow)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            if (!TryGetCurrentEntry(
                    inbox,
                    currentIdentities,
                    displayName,
                    out string? actualName,
                    out InboxItemInfo? entry,
                    out _,
                    out InboxActionResult rejection))
            {
                return rejection;
            }

            if (entry!.ReviewState == InboxReviewState.Deferred)
            {
                return new InboxActionResult(InboxActionOutcome.NoChange, Changed: false);
            }

            entry.ReviewState = InboxReviewState.Deferred;
            entry.UpdatedUtc = utcNow;
            inbox[FindActualKey(inbox, actualName!)!] = entry;
            return new InboxActionResult(InboxActionOutcome.Applied, Changed: true);
        }

        public static InboxActionResult LeaveOnDesktop(
            Dictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            string displayName)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            if (!TryGetCurrentEntry(
                    inbox,
                    currentIdentities,
                    displayName,
                    out string? actualName,
                    out _,
                    out _,
                    out InboxActionResult rejection))
            {
                return rejection;
            }

            inbox.Remove(FindActualKey(inbox, actualName!)!);
            return new InboxActionResult(InboxActionOutcome.Applied, Changed: true);
        }

        public static InboxActionResult TryMoveToManualGroup(
            Dictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            List<GroupInfo> groups,
            Dictionary<string, IconPosition> freeIcons,
            Dictionary<string, IconPosition> autoClassificationOriginalPositions,
            string displayName,
            string targetGroupId)
        {
            ArgumentNullException.ThrowIfNull(inbox);
            ArgumentNullException.ThrowIfNull(currentIdentities);
            ArgumentNullException.ThrowIfNull(groups);
            ArgumentNullException.ThrowIfNull(freeIcons);
            ArgumentNullException.ThrowIfNull(autoClassificationOriginalPositions);

            if (!TryGetCurrentEntry(
                    inbox,
                    currentIdentities,
                    displayName,
                    out string? actualName,
                    out _,
                    out _,
                    out InboxActionResult rejection))
            {
                return rejection;
            }

            GroupInfo? target = groups.FirstOrDefault(group =>
                group is not null &&
                !string.IsNullOrWhiteSpace(group.Id) &&
                group.Id.Equals(targetGroupId, StringComparison.OrdinalIgnoreCase));
            if (target == null || target.IsAutoCategory ||
                !string.IsNullOrWhiteSpace(target.UserRuleId) || target.ItemNames == null ||
                groups.Any(group => group is null || group.ItemNames == null))
            {
                return new InboxActionResult(
                    InboxActionOutcome.InvalidManualGroup,
                    Changed: false);
            }

            foreach (GroupInfo group in groups)
            {
                group.ItemNames.RemoveAll(item =>
                    item.Equals(actualName, StringComparison.OrdinalIgnoreCase));
                group.ManuallyAssignedItemNames ??= new List<string>();
                group.ManuallyAssignedItemNames.RemoveAll(item =>
                    item.Equals(actualName, StringComparison.OrdinalIgnoreCase));
            }
            if (!target.ItemNames.Contains(actualName!, StringComparer.OrdinalIgnoreCase))
            {
                target.ItemNames.Add(actualName!);
            }
            target.ManuallyAssignedItemNames.Add(actualName!);
            target.SortMode = GroupSortMode.Custom;

            freeIcons.Remove(FindActualKey(freeIcons, actualName!) ?? actualName!);
            autoClassificationOriginalPositions.Remove(
                FindActualKey(autoClassificationOriginalPositions, actualName!) ?? actualName!);
            inbox.Remove(FindActualKey(inbox, actualName!)!);
            return new InboxActionResult(InboxActionOutcome.Applied, Changed: true);
        }

        internal static bool IdentitiesMatch(
            DesktopItemIdentityInfo first,
            DesktopItemIdentityInfo second)
        {
            if (first is null || second is null ||
                first.Kind != second.Kind ||
                first.IsDirectory != second.IsDirectory)
            {
                return false;
            }

            if (first.Kind == DesktopItemKind.ShellNamespace)
            {
                if (!string.IsNullOrWhiteSpace(first.ShellParsingName) &&
                    !string.IsNullOrWhiteSpace(second.ShellParsingName))
                {
                    return first.ShellParsingName.Equals(
                        second.ShellParsingName,
                        StringComparison.OrdinalIgnoreCase);
                }

                return PersistedPathsEqual(first.LastKnownPath, second.LastKnownPath);
            }

            bool firstHasFileId = !string.IsNullOrWhiteSpace(first.FileId);
            bool secondHasFileId = !string.IsNullOrWhiteSpace(second.FileId);
            if (firstHasFileId && secondHasFileId)
            {
                return first.FileId!.Equals(second.FileId, StringComparison.OrdinalIgnoreCase) &&
                    (!first.CreationTimeUtcTicks.HasValue ||
                     !second.CreationTimeUtcTicks.HasValue ||
                     first.CreationTimeUtcTicks.Value == second.CreationTimeUtcTicks.Value);
            }

            return PersistedPathsEqual(first.LastKnownPath, second.LastKnownPath);
        }

        private static bool TryGetCurrentEntry(
            IReadOnlyDictionary<string, InboxItemInfo> inbox,
            IReadOnlyDictionary<string, DesktopItemIdentityInfo> currentIdentities,
            string displayName,
            out string? actualName,
            out InboxItemInfo? entry,
            out DesktopItemIdentityInfo? currentIdentity,
            out InboxActionResult rejection)
        {
            actualName = FindActualKey(inbox, displayName);
            entry = null;
            currentIdentity = null;
            if (actualName == null || !inbox.TryGetValue(actualName, out entry) || entry is null)
            {
                rejection = new InboxActionResult(InboxActionOutcome.NotFound, Changed: false);
                return false;
            }

            string? currentName = FindActualKey(currentIdentities, actualName);
            if (currentName == null ||
                !currentIdentities.TryGetValue(currentName, out currentIdentity) ||
                currentIdentity is null ||
                !IdentitiesMatch(entry.Identity, currentIdentity))
            {
                rejection = new InboxActionResult(InboxActionOutcome.StaleIdentity, Changed: false);
                return false;
            }

            actualName = currentName;
            rejection = new InboxActionResult(InboxActionOutcome.NoChange, Changed: false);
            return true;
        }

        // 每轮核对按需建索引。身份匹配在缺失 ID 或创建时间时并不传递，
        // 因而索引只缩小候选范围，最终仍使用原有身份匹配规则。
        private sealed class ReconciliationIdentityLookup
        {
            private readonly Dictionary<string, KeyValuePair<string, DesktopItemIdentityInfo>> _byName =
                new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, List<KeyValuePair<string, DesktopItemIdentityInfo>>> _byStableId =
                new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, List<KeyValuePair<string, DesktopItemIdentityInfo>>> _byPath =
                new(StringComparer.OrdinalIgnoreCase);

            public ReconciliationIdentityLookup(IReadOnlyDictionary<string, DesktopItemIdentityInfo> identities)
            {
                foreach (KeyValuePair<string, DesktopItemIdentityInfo> entry in identities)
                {
                    // 名称查找保留首项，兼容使用区分大小写比较器的输入字典。
                    _byName.TryAdd(entry.Key, entry);
                    if (entry.Value is null) continue;
                    string? stableId = StableId(entry.Value);
                    if (!string.IsNullOrWhiteSpace(stableId)) AddEntry(_byStableId, stableId, entry);
                    string? path = IdentityPathKey(entry.Value.LastKnownPath);
                    if (path != null) AddEntry(_byPath, path, entry);
                }
            }

            public string? FindActualName(string name) =>
                !string.IsNullOrWhiteSpace(name) && _byName.TryGetValue(name, out var entry)
                    ? entry.Key : null;

            public string? FindUniqueCurrentName(string oldName, DesktopItemIdentityInfo oldIdentity)
            {
                if (!string.IsNullOrWhiteSpace(oldName) &&
                    _byName.TryGetValue(oldName, out var sameName) &&
                    sameName.Value is not null && IdentitiesMatch(oldIdentity, sameName.Value))
                {
                    return sameName.Key;
                }

                string? matchedName = null;
                foreach ((string name, DesktopItemIdentityInfo identity) in Candidates(oldIdentity))
                {
                    if (!IdentitiesMatch(oldIdentity, identity)) continue;
                    // 同一条目可能同时在 ID 和路径桶中；只有不同原始键才构成歧义。
                    if (matchedName != null && !string.Equals(matchedName, name, StringComparison.Ordinal))
                        return null;
                    matchedName = name;
                }
                return matchedName;
            }

            public bool IsKnownIdentity(string currentName, DesktopItemIdentityInfo currentIdentity)
            {
                foreach ((string previousName, DesktopItemIdentityInfo previousIdentity) in Candidates(currentIdentity))
                {
                    if (IdentitiesMatch(previousIdentity, currentIdentity) ||
                        (previousName.Equals(currentName, StringComparison.OrdinalIgnoreCase) &&
                         SamePathFallbackMatches(previousIdentity, currentIdentity)))
                    {
                        return true;
                    }
                }
                return false;
            }

            private IEnumerable<KeyValuePair<string, DesktopItemIdentityInfo>> Candidates(DesktopItemIdentityInfo identity)
            {
                if (identity is null) yield break;
                string? stableId = StableId(identity);
                if (!string.IsNullOrWhiteSpace(stableId) && _byStableId.TryGetValue(stableId, out var stableMatches))
                {
                    foreach (var entry in stableMatches) yield return entry;
                }
                string? path = IdentityPathKey(identity.LastKnownPath);
                if (path != null && _byPath.TryGetValue(path, out var pathMatches))
                {
                    foreach (var entry in pathMatches) yield return entry;
                }
            }

            private static string? StableId(DesktopItemIdentityInfo identity) =>
                identity.Kind == DesktopItemKind.ShellNamespace ? identity.ShellParsingName : identity.FileId;

            private static void AddEntry(
                Dictionary<string, List<KeyValuePair<string, DesktopItemIdentityInfo>>> index,
                string key,
                KeyValuePair<string, DesktopItemIdentityInfo> entry)
            {
                if (!index.TryGetValue(key, out var entries))
                {
                    entries = new List<KeyValuePair<string, DesktopItemIdentityInfo>>();
                    index.Add(key, entries);
                }
                entries.Add(entry);
            }
        }

        private static bool SamePathFallbackMatches(
            DesktopItemIdentityInfo previous,
            DesktopItemIdentityInfo current)
        {
            if (previous.Kind != current.Kind || previous.IsDirectory != current.IsDirectory)
            {
                return false;
            }

            bool bothHaveStablePhysicalIds = previous.Kind == DesktopItemKind.FileSystem &&
                !string.IsNullOrWhiteSpace(previous.FileId) &&
                !string.IsNullOrWhiteSpace(current.FileId);
            return !bothHaveStablePhysicalIds &&
                PersistedPathsEqual(previous.LastKnownPath, current.LastKnownPath);
        }

        private static bool PersistedPathsEqual(string? first, string? second)
        {
            string? firstKey = IdentityPathKey(first);
            string? secondKey = IdentityPathKey(second);
            return firstKey != null && secondKey != null &&
                firstKey.Equals(secondKey, StringComparison.OrdinalIgnoreCase);
        }

        private static string? IdentityPathKey(string? path) =>
            string.IsNullOrWhiteSpace(path) ? null : path.Trim().TrimEnd('\\', '/');

        private static void ApplySuggestion(
            InboxItemInfo entry,
            InboxClassificationSuggestion suggestion)
        {
            ArgumentNullException.ThrowIfNull(suggestion.Category);
            entry.SuggestedCategoryKey = suggestion.Category.Key ?? string.Empty;
            entry.SuggestedCategoryName = suggestion.Category.DisplayName ?? string.Empty;
            entry.SuggestedCategoryOrder = suggestion.Category.Order;
            entry.Reliability = Enum.IsDefined(suggestion.Reliability)
                ? suggestion.Reliability
                : ClassificationReliability.Conservative;
            entry.MatchReason = string.IsNullOrWhiteSpace(suggestion.MatchReason)
                ? MissingEvidenceReason
                : suggestion.MatchReason.Trim();
        }

        private static Dictionary<string, InboxItemInfo> CloneInbox(
            IReadOnlyDictionary<string, InboxItemInfo> source)
        {
            var clone = new Dictionary<string, InboxItemInfo>(StringComparer.OrdinalIgnoreCase);
            foreach ((string name, InboxItemInfo entry) in source)
            {
                if (!string.IsNullOrWhiteSpace(name) && entry is not null)
                {
                    clone[name] = entry.Copy();
                }
            }
            return clone;
        }

        private static bool InboxDictionariesEqual(
            IReadOnlyDictionary<string, InboxItemInfo> first,
            IReadOnlyDictionary<string, InboxItemInfo> second)
        {
            if (first.Count != second.Count)
            {
                return false;
            }

            var secondNames = new HashSet<string>(second.Keys, StringComparer.OrdinalIgnoreCase);
            foreach ((string name, InboxItemInfo firstEntry) in first)
            {
                if (!secondNames.TryGetValue(name, out string? secondName) ||
                    !string.Equals(name, secondName, StringComparison.Ordinal) ||
                    !second.TryGetValue(secondName, out InboxItemInfo? secondEntry) ||
                    secondEntry is null ||
                    !InboxEntriesEqual(firstEntry, secondEntry))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool InboxEntriesEqual(InboxItemInfo first, InboxItemInfo second) =>
            IdentitiesExactlyEqual(first.Identity, second.Identity) &&
            first.DetectedUtc == second.DetectedUtc &&
            first.UpdatedUtc == second.UpdatedUtc &&
            string.Equals(first.SuggestedCategoryKey, second.SuggestedCategoryKey, StringComparison.Ordinal) &&
            string.Equals(first.SuggestedCategoryName, second.SuggestedCategoryName, StringComparison.Ordinal) &&
            first.SuggestedCategoryOrder == second.SuggestedCategoryOrder &&
            string.Equals(first.MatchReason, second.MatchReason, StringComparison.Ordinal) &&
            first.Reliability == second.Reliability &&
            first.ReviewState == second.ReviewState;

        private static bool IdentitiesExactlyEqual(
            DesktopItemIdentityInfo first,
            DesktopItemIdentityInfo second) =>
            first.Kind == second.Kind &&
            string.Equals(first.LastKnownPath, second.LastKnownPath, StringComparison.Ordinal) &&
            string.Equals(first.FileId, second.FileId, StringComparison.Ordinal) &&
            string.Equals(first.ShellParsingName, second.ShellParsingName, StringComparison.Ordinal) &&
            first.CreationTimeUtcTicks == second.CreationTimeUtcTicks &&
            first.LastWriteTimeUtcTicks == second.LastWriteTimeUtcTicks &&
            first.IsDirectory == second.IsDirectory;

        private static bool TryGetActualEntry<T>(
            IReadOnlyDictionary<string, T> dictionary,
            string key,
            out T? value)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                value = default;
                return false;
            }

            if (dictionary.GetType() == typeof(Dictionary<string, T>) &&
                dictionary is Dictionary<string, T> knownDictionary &&
                knownDictionary.Comparer == StringComparer.OrdinalIgnoreCase)
            {
                return knownDictionary.TryGetValue(key, out value);
            }

            string? actualKey = FindActualKey(dictionary, key);
            if (actualKey != null && dictionary.TryGetValue(actualKey, out value))
            {
                return true;
            }

            value = default;
            return false;
        }

        private static string? FindActualKey<T>(
            IEnumerable<KeyValuePair<string, T>> dictionary,
            string key)
        {
            if (string.IsNullOrWhiteSpace(key)) return null;
            // 批量审阅时按键取原始拼写。区分大小写的外部字典仍按枚举顺序选首项。
            if (dictionary.GetType() == typeof(Dictionary<string, T>) &&
                dictionary is Dictionary<string, T> indexed && indexed.Comparer == StringComparer.OrdinalIgnoreCase)
                return indexed.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(key, out var actual, out _)
                    ? actual : null;

            foreach (var pair in dictionary)
                if (pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) return pair.Key;
            return null;
        }
    }
}
