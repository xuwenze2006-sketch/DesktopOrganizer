namespace DesktopOrganizer;

// 只记录命令涉及的项目，按组扫描一次。自由图标没有条目，归属冲突则整批拒绝。
internal static class GroupMembershipPolicy
{
    internal static Dictionary<string, GroupInfo>? Index(IEnumerable<GroupInfo> groups, IReadOnlySet<string> names)
    {
        var owners = new Dictionary<string, GroupInfo>(StringComparer.OrdinalIgnoreCase);
        if (names.Count == 0) return owners;
        foreach (GroupInfo group in groups)
        foreach (string name in group.ItemNames)
        {
            if (names.Contains(name) && !owners.TryAdd(name, group) && owners[name] != group)
                return null;
        }
        return owners;
    }

    internal static bool HasSource(IEnumerable<GroupInfo> groups, string name, GroupInfo? expected)
    {
        bool found = false;
        foreach (GroupInfo group in groups)
        {
            if (!group.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!ReferenceEquals(group, expected)) return false;
            found = true;
        }
        return found == (expected != null);
    }

    internal static void Detach(GroupInfo group, string name, IDictionary<string, IconPosition> originalPositions)
    {
        group.ItemNames.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        group.ManuallyAssignedItemNames.RemoveAll(item => item.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (group.IsAutoCategory) originalPositions.Remove(name);
    }

    internal static void DetachMany(GroupInfo group, HashSet<string> names, IDictionary<string, IconPosition> originalPositions)
    {
        if (group.IsAutoCategory)
            foreach (string name in group.ItemNames)
                if (names.Contains(name)) originalPositions.Remove(name);
        group.ItemNames.RemoveAll(names.Contains);
        group.ManuallyAssignedItemNames.RemoveAll(names.Contains);
    }
}
