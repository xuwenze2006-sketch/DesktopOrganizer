namespace DesktopOrganizer;

internal sealed record ManualGroupChoice(string Id, string Name);

internal sealed record InboxMembership(
    string GroupId, string? RuleId, bool IsAutoCategory, string? CategoryKey, bool IsManual);

// 列表打开期间后台刷新可能重算建议、归属和标签。行只持有展示时的副本。
internal sealed record InboxListItemView(
    string DisplayName, InboxItemInfo Entry, string TagsText,
    string? WorkspaceId, long? DesktopRevision, InboxMembership? Membership)
{
    public string SuggestedCategory => string.IsNullOrWhiteSpace(Entry.SuggestedCategoryName)
        ? "待确认" : Entry.SuggestedCategoryName;
    public string MatchReason => Entry.MatchReason;
    public string Reliability => Entry.Reliability == ClassificationReliability.Reliable ? "可靠" : "待确认";
    public string ReviewState => Entry.ReviewState == InboxReviewState.Deferred ? "以后处理" : "待处理";
    public string TagsSummary => string.IsNullOrWhiteSpace(TagsText) ? "标签：无" : $"标签：{TagsText}";
    public bool CanAccept => Entry.Reliability == ClassificationReliability.Reliable && Membership?.IsManual != true;
    public DesktopItemIdentityInfo ExpectedIdentity => Entry.Identity;
}

public partial class MainWindow
{
    private string GetInboxTagsText(string name) =>
        ItemTagPolicy.FormatEditorText(_appLayout.ItemTags.GetValueOrDefault(name));

    internal IReadOnlyList<InboxListItemView> GetInboxItems()
    {
        var memberships = GetInboxMemberships();
        return _appLayout.InboxItems
            .OrderBy(pair => pair.Value.ReviewState)
            .ThenBy(pair => pair.Value.DetectedUtc)
            .ThenBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(pair => new InboxListItemView(
                pair.Key, pair.Value.Copy(), GetInboxTagsText(pair.Key), _appLayout.ActiveWorkspaceId,
                _desktopPaths?.Revision, memberships.GetValueOrDefault(pair.Key)))
            .ToList();
    }

    private Dictionary<string, InboxMembership> GetInboxMemberships()
    {
        var result = new Dictionary<string, InboxMembership>(StringComparer.OrdinalIgnoreCase);
        if (_appLayout.InboxItems.Count == 0) return result;

        // 整批读取一次。手工拖入自动分组或规则分组的项目也受保护。
        foreach (var group in _appLayout.Groups)
        {
            bool manualGroup = ManualGroupMembership.IsManualGroup(group);
            var automatic = new InboxMembership(group.Id, group.UserRuleId, group.IsAutoCategory,
                group.AutoCategoryKey, IsManual: false);
            var manual = automatic with { IsManual = true };
            foreach (string name in group.ItemNames)
                if (_appLayout.InboxItems.ContainsKey(name)) result[name] = manualGroup ? manual : automatic;
            foreach (string name in group.ManuallyAssignedItemNames)
                if (_appLayout.InboxItems.ContainsKey(name)) result[name] = manual;
        }
        return result;
    }

    private bool CanReviewInbox(out string message)
    {
        message = _isClosing ? "程序正在退出，未处理待整理项目。"
            : HasPendingFileOperations ? "文件任务正在进行，请完成后再处理待整理项目。"
            : _desktopScanUnavailable || (_desktopPaths != null && !IsCurrentDesktop(_desktopPaths))
                ? "暂时无法确认桌面项目，请刷新桌面后重试。"
                : string.Empty;
        return message.Length == 0;
    }

    private bool IsCurrentInboxItem(string displayName, DesktopItemIdentityInfo expectedIdentity) =>
        !_appLayout.UndoItemsAwaitingScan.Contains(displayName) &&
        _appLayout.InboxItems.TryGetValue(displayName, out var entry) &&
        _appLayout.ItemIdentities.TryGetValue(displayName, out var current) &&
        // 路径巡检先切换目录，扫描结果稍后才会回填。重新加载旧列表不代表旧项目仍在新桌面。
        (!_desktopSnapshotInitialized || current.Kind == DesktopItemKind.ShellNamespace ||
            (_desktopPaths != null && _desktopItems.TryGetValue(displayName, out var path) &&
                IsDesktopChild(_desktopPaths, path) && PathsEqual(current.LastKnownPath, path))) &&
        InboxQueueManager.IdentitiesMatch(entry.Identity, current) &&
        InboxQueueManager.IdentitiesMatch(expectedIdentity, current) &&
        InboxQueueManager.IdentitiesMatch(expectedIdentity, entry.Identity) &&
        // 列表动作不能通过同路径兜底，把一次已知的文件身份降级为未知身份。
        string.Equals(expectedIdentity.FileId, current.FileId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(expectedIdentity.FileId, entry.Identity.FileId, StringComparison.OrdinalIgnoreCase);

    private bool IsCurrentInboxReview(InboxListItemView row,
        IReadOnlyDictionary<string, InboxMembership> memberships, bool checkSuggestion)
    {
        if (row.DesktopRevision != _desktopPaths?.Revision || row.WorkspaceId != _appLayout.ActiveWorkspaceId ||
            !IsCurrentInboxItem(row.DisplayName, row.ExpectedIdentity) ||
            row.Membership != memberships.GetValueOrDefault(row.DisplayName)) return false;

        var current = _appLayout.InboxItems[row.DisplayName];
        var reviewed = row.Entry;
        // UpdatedUtc 变化并不代表建议发生了变化。手动归组也不依赖建议目标。
        return reviewed.DetectedUtc == current.DetectedUtc && reviewed.ReviewState == current.ReviewState &&
            (!checkSuggestion || (reviewed.SuggestedCategoryKey == current.SuggestedCategoryKey &&
                reviewed.SuggestedCategoryName == current.SuggestedCategoryName &&
                reviewed.SuggestedCategoryOrder == current.SuggestedCategoryOrder &&
                reviewed.Reliability == current.Reliability && reviewed.MatchReason == current.MatchReason));
    }

    internal bool TryValidateInboxReview(InboxListItemView row, bool checkSuggestion, out string message)
    {
        if (!CanReviewInbox(out message)) return false;
        if (IsCurrentInboxReview(row, GetInboxMemberships(), checkSuggestion)) return true;
        message = _appLayout.InboxItems.ContainsKey(row.DisplayName)
            ? "项目、分组或建议已变化，请核对后再操作。"
            : FormatInboxActionError(InboxActionOutcome.NotFound);
        return false;
    }

    private bool TryValidateInboxActionIdentity(
        string displayName, DesktopItemIdentityInfo expectedIdentity, out string message)
    {
        if (!CanReviewInbox(out message)) return false;
        if (IsCurrentInboxItem(displayName, expectedIdentity)) return true;
        message = FormatInboxActionError(_appLayout.InboxItems.ContainsKey(displayName)
            ? InboxActionOutcome.StaleIdentity : InboxActionOutcome.NotFound);
        return false;
    }
}
