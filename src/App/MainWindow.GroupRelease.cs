namespace DesktopOrganizer;

public partial class MainWindow
{
    // 删除整组允许占用将消失的分组区域。逐项移出则按移出后的分组尺寸避让。
    private Dictionary<string, IconPosition>? PlanReleasedItems(
        List<(string Name, IconPosition Requested)> requests, GroupInfo? deleting = null)
    {
        var names = requests.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var bounds = deleting == null ? BuildGroupBoundsAfterRemovingItems(names) : null;
        var ignored = deleting == null ? null : new HashSet<string>(StringComparer.OrdinalIgnoreCase) { deleting.Id };
        if (!_appLayout.SnapToGrid) return TryPlanFreeIconPositions(requests, names, bounds, ignored);
        foreach (var item in requests) ClampIconPosition(item.Requested);
        return TryPlanAlignedIconPositions(requests, GetOccupiedFreeGridCells(names), ignored, bounds);
    }

    private void RemoveFromGroup(GroupInfo group, string name)
    {
        if (!IsCurrentGroup(group) || !GroupMembershipPolicy.HasSource(_appLayout.Groups, name, group))
        {
            StatusText.Text = GroupChanged;
            return;
        }
        ReleaseGroupMembers(new Dictionary<string, GroupInfo>(StringComparer.OrdinalIgnoreCase) { [name] = group }, false);
    }

    private void RemoveSelectedItemsFromGroups()
    {
        if (_selectedItemNames.Count == 0) return;
        var owners = GroupMembershipPolicy.Index(_appLayout.Groups, _selectedItemNames);
        if (owners == null) { StatusText.Text = GroupChanged; return; }
        if (owners.Count == 0) { StatusText.Text = "所选项目不在分类框中"; return; }
        ReleaseGroupMembers(owners, true);
    }

    private void ReleaseGroupMembers(Dictionary<string, GroupInfo> owners, bool batch)
    {
        if (_isClosing || _organizerPaused) return;
        if (owners.Keys.Any(IsChangingItem)) { StatusText.Text = GroupBusy; return; }
        if (owners.Keys.Any(name => !_desktopItems.ContainsKey(name))) { StatusText.Text = GroupChanged; return; }

        var requests = new List<(string Name, IconPosition Requested)>(owners.Count);
        foreach (string name in owners.Keys.OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase))
        {
            var group = owners[name];
            requests.Add((name, new IconPosition
            {
                X = group.X + group.Width + 12,
                Y = group.Y + requests.Count * IconCellHeight
            }));
        }

        var plan = PlanReleasedItems(requests);
        string first = requests[0].Name;
        if (plan == null || plan.Count != requests.Count)
        {
            string space = _appLayout.SnapToGrid ? "网格" : "位置";
            StatusText.Text = batch
                ? $"没有足够的可用{space}，所选项目仍保留在原分类框中"
                : $"没有可用{space}，“{first}”仍保留在“{owners[first].Name}”";
            return;
        }

        long now = DateTime.UtcNow.Ticks;
        var names = owners.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var group in owners.Values.Distinct())
            GroupMembershipPolicy.DetachMany(group, names, _appLayout.AutoClassificationOriginalPositions);
        foreach (var name in names)
        {
            _appLayout.FreeIcons[name] = plan[name];
            _appLayout.ItemLastMovedUtcTicks[name] = now;
        }
        if (batch) _selectedItemNames.Clear();
        _groupRangeSelectionAnchor = null;
        SetSmartLayoutUndoSnapshot(null);
        RebuildDesktopIconsAndSaveLayout();
        StatusText.Text = batch ? $"已将 {owners.Count} 个项目移出分类框"
            : $"已将“{first}”移出“{owners[first].Name}”，真实文件未改变";
    }
}
