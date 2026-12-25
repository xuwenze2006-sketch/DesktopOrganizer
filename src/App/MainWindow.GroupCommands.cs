namespace DesktopOrganizer;

public partial class MainWindow
{
    private const string GroupChanged = "分组、项目或选区已变化，请重新打开菜单。";
    private const string GroupBusy = "正在处理文件或恢复分组，请稍后再试。";

    private bool IsSelectableItem(string name) =>
        _desktopItems.ContainsKey(name) && !_appLayout.UndoItemsAwaitingScan.Contains(name);

    private bool IsChangingItem(string name) => _appLayout.UndoItemsAwaitingScan.Contains(name) ||
        (_desktopItems.TryGetValue(name, out var path) &&
         !ShellItemLocation.TryDecode(path, out _, out _) && IsFileOperationPending(path));

    private bool IsCurrentGroup(GroupInfo group) =>
        !_isClosing && !_organizerPaused && _appLayout.Groups.Contains(group);

    private bool CanChangeMembers(GroupInfo group) => IsCurrentGroup(group) &&
        (_appLayout.UndoItemsAwaitingScan.Count == 0 || !group.ItemNames.Any(_appLayout.UndoItemsAwaitingScan.Contains));

    private GroupItemSelectionPlan PlanGroupSelection(GroupInfo group) =>
        GroupItemSelectionPolicy.CreatePlan(group.ItemNames, _desktopItems.Keys.Where(IsSelectableItem), _selectedItemNames);

    // 不把大选区保留在每个可复用菜单中。Closed 可能早于 Click，下一次 Opened 才使旧命令失效。
    private sealed record GroupReview(GroupInfo Group, string Id, string Name, string? Workspace, long? Revision,
        bool Editing, DesktopZoneRole Role, bool Collapsed, bool Locked, GroupSortMode Sort,
        bool Auto, string? Category, string? RuleId, SelectedFile[] Members, string[] Restoring);

    private sealed record GroupCommand(ContextMenu Menu, GroupReview? Target, FileSelection Selection,
        Dictionary<string, GroupInfo>? Sources);

    private GroupCommand? _groupCommand;

    private GroupReview ReviewGroup(GroupInfo group) => new(group, group.Id, group.Name,
        _appLayout.ActiveWorkspaceId, _desktopPaths?.Revision, _appLayout.IsEditMode, group.DesktopRole,
        group.IsCollapsed, group.IsSizeLocked, group.SortMode,
        group.IsAutoCategory, group.AutoCategoryKey, group.UserRuleId,
        group.ItemNames.Select(name => CaptureSelectedFile(name, includeIdentity: true)).ToArray(),
        group.ItemNames.Where(_appLayout.UndoItemsAwaitingScan.Contains).ToArray());

    private bool MatchesGroup(GroupReview review)
    {
        var group = review.Group;
        if (!IsCurrentGroup(group) || group.Id != review.Id || group.Name != review.Name ||
            _appLayout.ActiveWorkspaceId != review.Workspace || _desktopPaths?.Revision != review.Revision ||
            group.DesktopRole != review.Role || _appLayout.IsEditMode != review.Editing ||
            group.IsCollapsed != review.Collapsed || group.IsSizeLocked != review.Locked || group.SortMode != review.Sort ||
            group.IsAutoCategory != review.Auto || group.AutoCategoryKey != review.Category || group.UserRuleId != review.RuleId ||
            group.ItemNames.Count != review.Members.Length ||
            !group.ItemNames.Where(_appLayout.UndoItemsAwaitingScan.Contains).SequenceEqual(review.Restoring))
            return false;
        for (int i = 0; i < review.Members.Length; i++)
        {
            var item = review.Members[i];
            if (item.Name != group.ItemNames[i] || item.Path != (_desktopItems.GetValueOrDefault(item.Name) ?? ""))
                return false;
            var current = _appLayout.ItemIdentities.GetValueOrDefault(item.Name);
            if (item.Identity == null ? current != null :
                current == null || !ReviewedDesktopIdentityMatches(item.Identity, current)) return false;
        }
        return true;
    }

    private GroupCommand ReviewMenu(ContextMenu menu, GroupInfo? target, FileSelection selection)
    {
        _groupCommand = new GroupCommand(menu, target == null ? null : ReviewGroup(target), selection,
            GroupMembershipPolicy.Index(_appLayout.Groups, _selectedItemNames));
        return _groupCommand;
    }

    private bool MatchesSelection(GroupCommand command)
    {
        var selection = command.Selection;
        if (_selectedItemNames.Count != selection.Items.Length ||
            selection.Items.Any(item => !_selectedItemNames.Contains(item.Name))) return false;
        var current = GroupMembershipPolicy.Index(_appLayout.Groups, _selectedItemNames);
        return current != null && command.Sources != null && current.Count == command.Sources.Count &&
            current.All(pair => command.Sources.GetValueOrDefault(pair.Key) == pair.Value);
    }

    private GroupCommand? TakeGroupCommand(ContextMenu menu, GroupInfo? group, bool checkSelection)
    {
        if (_groupCommand is { } command && command.Menu == menu)
        {
            _groupCommand = null;
            if (!_isClosing && !_organizerPaused && command.Target?.Group == group &&
                (command.Target == null || MatchesGroup(command.Target)) &&
                (!checkSelection || MatchesSelection(command))) return command;
        }
        if (!_isClosing) StatusText.Text = GroupChanged;
        return null;
    }

    // 复用标签和搜索的文件身份核验。后台只读取已审阅的路径，回来后再检查分组与选区。
    private async Task ApplyReviewedGroupChangeAsync(GroupCommand command, Func<bool> isCurrent, Action apply,
        string? singleName = null)
    {
        long version = ++_iconActionVersion;
        var selection = command.Selection;
        if (singleName != null)
        {
            int index = Array.FindIndex(selection.Items, item => item.Name.Equals(singleName, StringComparison.OrdinalIgnoreCase));
            if (index < 0) { StatusText.Text = GroupChanged; return; }
            selection = selection with { Items = [selection.Items[index]] };
        }
        string? Problem() => IsUserInteractionActive() || !isCurrent() || !MatchesSelection(command) ||
            (command.Target != null && !MatchesGroup(command.Target)) ? GroupChanged :
            ValidateReviewedSelection(selection, checkSelection: true, single: singleName != null, allowRename: false, out _);
        if (Problem() is { } problem)
        {
            StatusText.Text = problem;
            return;
        }

        if (selection.Items.Any(item => item.Identity?.Kind == DesktopItemKind.FileSystem))
        {
            bool verified = await VerifySelectionFilesAsync(selection);
            if (_isClosing || version != _iconActionVersion) return;
            if (!verified || Problem() != null)
            {
                StatusText.Text = "文件、分组或选区已变化，未修改布局。请刷新后重试。";
                return;
            }
        }
        apply();
    }
}
