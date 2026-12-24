namespace DesktopOrganizer;

/// <summary>只修改布局模型。文件身份由宿主核验，当前屏幕的边界和吸附由宿主处理。</summary>
internal static class FileMoveUndoLayout
{
    public static FileOperationWorkspacePlacementSnapshot SourcePlacement(FileOperationLayoutSnapshot snapshot) =>
        new()
        {
            WorkspaceId = snapshot.SourceWorkspaceId ?? "",
            SourceGroupId = snapshot.SourceGroupId,
            SourceGroup = snapshot.SourceGroup,
            SourceGroupItemIndex = snapshot.SourceGroupItemIndex,
            FreePosition = snapshot.FreePosition,
            AutoClassificationOriginalPosition = snapshot.AutoClassificationOriginalPosition
        };

    public static FileOperationWorkspacePlacementSnapshot? PlacementFor(
        FileOperationLayoutSnapshot snapshot, string? workspaceId)
    {
        if (string.IsNullOrWhiteSpace(workspaceId))
            return string.IsNullOrWhiteSpace(snapshot.SourceWorkspaceId) ? SourcePlacement(snapshot) : null;

        if (snapshot.WorkspacePlacements.Count != 0)
            return snapshot.WorkspacePlacements.FirstOrDefault(p =>
                string.Equals(p.WorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase));

        // 旧账本只保存来源位置。来源已删除时不向其他工作区导入。
        return string.Equals(snapshot.SourceWorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase)
            ? SourcePlacement(snapshot) : null;
    }

    // 复制工作区会保留分组 ID。未命名桌面沿用原本的组 ID。
    public static string CancellationKey(string? workspaceId, string groupId) =>
        string.IsNullOrWhiteSpace(workspaceId) ? groupId : $"{workspaceId}\0{groupId}";

    public static bool Restore(AppLayoutData layout, string name, DesktopItemIdentityInfo identity,
        FileOperationLayoutSnapshot snapshot, IReadOnlySet<string> canceledGroups,
        Func<FileOperationWorkspacePlacementSnapshot, IconPosition> fallback)
    {
        RestoreMetadata(layout, name, identity, snapshot);
        foreach (var workspace in layout.Workspaces)
        {
            if (PlacementFor(snapshot, workspace.Id) is { } placement)
                RestorePlacement(workspace.Layout, name, placement, canceledGroups, fallback);
        }

        if (PlacementFor(snapshot, layout.ActiveWorkspaceId) is not { } current)
            return false;

        RestorePlacement(new WorkspaceLayoutState
        {
            Groups = layout.Groups,
            FreeIcons = layout.FreeIcons,
            AutoClassificationOriginalPositions = layout.AutoClassificationOriginalPositions
        }, name, current, canceledGroups, fallback);
        return true;
    }

    private static void RestorePlacement(WorkspaceLayoutState layout, string name,
        FileOperationWorkspacePlacementSnapshot placement, IReadOnlySet<string> canceledGroups,
        Func<FileOperationWorkspacePlacementSnapshot, IconPosition> fallback)
    {
        foreach (var group in layout.Groups)
        {
            group.ItemNames.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
            group.ManuallyAssignedItemNames.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        layout.FreeIcons.Remove(name);
        layout.AutoClassificationOriginalPositions.Remove(name);

        var source = placement.SourceGroup;
        string? id = placement.SourceGroupId;
        bool canceled = source?.IsAutoCategory == true && !string.IsNullOrWhiteSpace(id) &&
            canceledGroups.Contains(CancellationKey(placement.WorkspaceId, id));
        GroupInfo? target = null;
        if (!canceled && !string.IsNullOrWhiteSpace(id))
        {
            target = layout.Groups.FirstOrDefault(g => g.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (target == null && source != null && string.Equals(source.Id, id, StringComparison.OrdinalIgnoreCase))
            {
                target = FromJournalGroupSnapshot(source)!;
                target.ManuallyAssignedItemNames.Clear();
                layout.Groups.Add(target);
            }
        }

        if (target != null)
        {
            int index = Math.Clamp(placement.SourceGroupItemIndex, 0, target.ItemNames.Count);
            target.ItemNames.Insert(index, name);
            if (source?.ManuallyAssignedItemNames?.Contains(name, StringComparer.OrdinalIgnoreCase) == true)
                target.ManuallyAssignedItemNames.Add(name);
        }
        else
        {
            layout.FreeIcons[name] = FromJournalPosition(placement.FreePosition) ??
                FromJournalPosition(placement.AutoClassificationOriginalPosition) ?? fallback(placement);
        }

        if (!canceled && FromJournalPosition(placement.AutoClassificationOriginalPosition) is { } original)
            layout.AutoClassificationOriginalPositions[name] = original;
    }

    private static void RestoreMetadata(AppLayoutData layout, string name,
        DesktopItemIdentityInfo identity, FileOperationLayoutSnapshot snapshot)
    {
        layout.ItemIdentities[name] = identity;
        var tags = snapshot.ItemTags.Where(tag => !string.IsNullOrWhiteSpace(tag))
            .Select(tag => tag.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (tags.Count > 0) layout.ItemTags[name] = tags;
        else layout.ItemTags.Remove(name);

        RestoreTime(layout.ItemFirstSeenUtcTicks, snapshot.FirstSeenUtcTicks);
        RestoreTime(layout.ItemLastMovedUtcTicks, snapshot.LastMovedUtcTicks);
        if (snapshot.InboxItem != null) layout.InboxItems[name] = snapshot.InboxItem.Copy();
        else layout.InboxItems.Remove(name);

        void RestoreTime(Dictionary<string, long> times, long? value)
        {
            if (value.HasValue) times[name] = value.Value;
            else times.Remove(name);
        }
    }

    private static IconPosition? FromJournalPosition(FileOperationPositionSnapshot? position) =>
        position == null ? null : new IconPosition { X = position.X, Y = position.Y };

    public static FileOperationGroupSnapshot? ToJournalGroupSnapshot(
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

    public static GroupInfo? FromJournalGroupSnapshot(FileOperationGroupSnapshot? group)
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
}
