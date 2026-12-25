namespace DesktopOrganizer;

public partial class MainWindow
{
    private ContextMenu CreateGroupMenu(GroupInfo group, Button menuButton)
    {
        var groupMenu = DesktopContextMenuAppearance.CreateMenu();
        bool Current() => _groupPeekVisuals.TryGetValue(group.Id, out var current) &&
            ReferenceEquals(current.HeaderMenu, groupMenu) && IsCurrentGroup(group);
        GuardMenuOwner(groupMenu, () => _groupPeekVisuals.TryGetValue(group.Id, out var card) &&
            ReferenceEquals(card.HeaderMenu, groupMenu));
        bool Accept(bool checkSelection = false)
        {
            if (Current() && TakeGroupCommand(groupMenu, group, checkSelection) != null) return true;
            if (!_isClosing) StatusText.Text = GroupChanged;
            return false;
        }
        TrackGroupContextMenu(groupMenu);
        groupMenu.Items.Add(CreatePasteFilesMenuItem(groupMenu));
        groupMenu.Items.Add(new Separator());
        var renameItem = DesktopContextMenuAppearance.CreateItem("重命名", "\uE8AC");
        renameItem.IsEnabled = _appLayout.IsEditMode;
        renameItem.Click += (_, _) => { if (Accept()) RenameGroup(group); };
        var collapseItem = group.IsCollapsed
            ? DesktopContextMenuAppearance.CreateItem("展开", "\uE70D")
            : DesktopContextMenuAppearance.CreateItem("收起", "\uE70E");
        collapseItem.Click += (_, _) => { if (Accept()) ToggleGroupCollapsed(group); };
        var toggleAllGroupsItem = DesktopContextMenuAppearance.CreateItem(GetVisibleGroupsToggleHeader(), "\uE8FD");
        toggleAllGroupsItem.Click += (_, _) =>
        {
            if (!Accept()) return;
            if (Equals(toggleAllGroupsItem.Header, GetVisibleGroupsToggleHeader())) ToggleAllGroupsCollapsed();
            else StatusText.Text = GroupChanged;
        };
        var autoFitItem = DesktopContextMenuAppearance.CreateItem(
            group.IsSizeLocked ? "自动适应尺寸" : "重新适应内容", "\uE9A6");
        autoFitItem.Click += (_, _) => { if (Accept()) AutoFitGroupAndUnlock(group); };
        var sortMenu = DesktopContextMenuAppearance.CreateItem("排序", "\uE8CB");
        foreach (GroupSortMode mode in Enum.GetValues<GroupSortMode>())
        {
            var sortItem = new MenuItem
            {
                Header = GetGroupSortModeDisplayName(mode),
                IsCheckable = true,
                IsChecked = group.SortMode == mode,
                Tag = mode
            };
            sortItem.Click += (_, _) => { if (Accept()) SetGroupSortMode(group, mode); };
            sortMenu.Items.Add(sortItem);
        }
        var selectionSeparator = new Separator();
        var toggleGroupSelectionItem = DesktopContextMenuAppearance.CreateItem("选择此分组的项目", "\uE8B3");
        toggleGroupSelectionItem.ToolTip = "只更新当前会话选择，不修改布局或真实文件";
        toggleGroupSelectionItem.Click += (_, _) => { if (Accept(checkSelection: true)) ToggleGroupItemSelection(group); };
        var moveSelectedItem = DesktopContextMenuAppearance.CreateItem("将所选项目移入此分组", "\uE8DE");
        moveSelectedItem.Visibility = Visibility.Collapsed;
        moveSelectedItem.Click += (_, _) =>
        {
            if (TakeGroupCommand(groupMenu, group, checkSelection: true) is { } command)
                PendingIconAction = ApplyReviewedGroupChangeAsync(command, Current, () => MoveSelectedItemsToGroup(group));
        };
        var deleteItem = DesktopContextMenuAppearance.CreateItem("删除分组", "\uE74D");
        deleteItem.IsEnabled = _appLayout.IsEditMode;
        deleteItem.Click += (_, args) => { if (Accept()) DeleteGroup_Click(menuButton, args); };
        groupMenu.Items.Add(renameItem);
        groupMenu.Items.Add(collapseItem);
        groupMenu.Items.Add(toggleAllGroupsItem);
        groupMenu.Items.Add(autoFitItem);
        var otherCategoriesItem = DesktopContextMenuAppearance.CreateItem(
            IsLightDesktopEntry(group) ? "移出其他分类" : "移入其他分类", "\uE8B7");
        otherCategoriesItem.IsEnabled = _appLayout.IsEditMode;
        otherCategoriesItem.Visibility = IsLightDesktopEntry(group) || group.DesktopRole == DesktopZoneRole.None
            ? Visibility.Visible : Visibility.Collapsed;
        otherCategoriesItem.Click += (_, _) =>
        {
            if (Accept() && _appLayout.IsEditMode)
                SetOtherCategoryMembership(group, !IsLightDesktopEntry(group));
        };
        groupMenu.Items.Add(otherCategoriesItem);
        groupMenu.Items.Add(sortMenu);
        var copyTextListMenu = CreateGroupTextListMenu(group.Id);
        groupMenu.Items.Add(copyTextListMenu);
        groupMenu.Opened += (_, _) => UpdateGroupTextListMenu(copyTextListMenu, group.Id);
        groupMenu.Items.Add(selectionSeparator);
        groupMenu.Items.Add(toggleGroupSelectionItem);
        groupMenu.Items.Add(moveSelectedItem);
        groupMenu.Items.Add(new Separator());
        groupMenu.Items.Add(deleteItem);
        groupMenu.Opened += (_, _) =>
        {
            var command = ReviewMenu(groupMenu, group, CaptureFileSelection(includeIdentity: true));
            bool canDelete = _appLayout.IsEditMode && !group.ItemNames.Any(IsChangingItem);
            deleteItem.IsEnabled = canDelete;
            deleteItem.ToolTip = _appLayout.IsEditMode && !canDelete ? GroupBusy : null;
            toggleAllGroupsItem.Header = GetVisibleGroupsToggleHeader();
            toggleAllGroupsItem.IsEnabled = _appLayout.Groups.Any(candidate => !IsLightDesktopEntry(candidate));
            foreach (MenuItem sortItem in sortMenu.Items)
            {
                sortItem.IsChecked = group.SortMode == (GroupSortMode)sortItem.Tag;
            }
            int movableCount = command.Sources == null ? 0 :
                _selectedItemNames.Count(name => command.Sources.GetValueOrDefault(name) != group);
            bool blocked = !CanChangeMembers(group) || _selectedItemNames.Any(IsChangingItem);
            GroupItemSelectionPlan selectionPlan = PlanGroupSelection(group);
            toggleGroupSelectionItem.IsEnabled = selectionPlan.ItemCount > 0;
            toggleGroupSelectionItem.Header = selectionPlan.ItemCount == 0
                ? "此分组没有可选项目"
                : selectionPlan.Select
                    ? $"选择此分组的 {selectionPlan.ItemCount} 项"
                    : $"取消选择此分组的 {selectionPlan.ItemCount} 项";
            moveSelectedItem.Visibility = _selectedItemNames.Count > 0
                ? Visibility.Visible
                : Visibility.Collapsed;
            moveSelectedItem.IsEnabled = movableCount > 0 && !blocked;
            moveSelectedItem.Header = movableCount == 0
                ? "所选项目已在此分组"
                : $"将所选 {movableCount} 项移入此分组";
            moveSelectedItem.ToolTip = blocked
                ? GroupBusy
                : "只改变虚拟分类，不移动真实文件";
        };
        return groupMenu;
    }
}
