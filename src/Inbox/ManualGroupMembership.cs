namespace DesktopOrganizer;

// 手工分组的成员全部受保护。自动分类与规则组仅保护用户明确指定的成员。
internal static class ManualGroupMembership
{
    internal static bool IsManualGroup(GroupInfo group) =>
        !group.IsAutoCategory && string.IsNullOrWhiteSpace(group.UserRuleId);

    internal static Dictionary<string, GroupInfo> Index(IEnumerable<GroupInfo> groups)
    {
        var owners = new Dictionary<string, GroupInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            if (group == null) continue;
            if (IsManualGroup(group)) Add(group.ItemNames, group);
            Add(group.ManuallyAssignedItemNames, group);
        }
        return owners;

        void Add(List<string>? names, GroupInfo owner)
        {
            if (names == null) return;
            foreach (string name in names)
                if (!string.IsNullOrWhiteSpace(name)) owners.TryAdd(name, owner);
        }
    }
}
