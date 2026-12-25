// 分组视觉、自适应尺寸与排序
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private void RememberGroupScrollOffset(string groupId, double offset)
        {
            if (_groupResize?.Card.Group.Id == groupId) return;
            if (!double.IsFinite(offset) || offset < 0) return;
            if (_groupScrollOffsets.TryGetValue(groupId, out double previous) && Math.Abs(previous - offset) < 0.1) return;
            _groupScrollOffsets[groupId] = offset;
            SaveLayout(); // Existing timer debounces changes and flushes on normal exit.
        }

        private int GetDesiredGroupColumnCount(GroupInfo group)
        {
            if (group.DesktopRole != DesktopZoneRole.None && !group.IsSizeLocked)
            {
                int fitting = group.Width >= 330 ? 4 : group.Width >= 260 ? 3 : group.Width >= 215 ? 2 : 1;
                return Math.Min(LightDesktopLayoutPolicy.Columns(group.DesktopRole), fitting);
            }
            if (group.UseUniformTrackWidth && !group.IsSizeLocked)
            {
                int contentColumns = group.ItemNames.Count switch
                {
                    <= 1 => 1,
                    2 => 2,
                    <= 9 => 3,
                    _ => _appLayout.CompactGroupLayout ? 4 : 3
                };
                int fittingColumns = group.Width >= 330 && _appLayout.CompactGroupLayout
                    ? 4 : group.Width >= 260 ? 3 : group.Width >= 215 ? 2 : 1;
                return Math.Min(contentColumns, fittingColumns);
            }

            if (_appLayout.CompactGroupLayout && group.Width >= 330)
            {
                return 4;
            }

            if (group.Width >= 260)
            {
                return 3;
            }

            return group.Width >= 215 ? 2 : 1;
        }

        private double GetGroupedIconRowHeight() =>
            _appLayout.CompactGroupLayout ? IconTileMinHeight + 4 : GroupedIconRowHeight;

        private byte GetGroupNormalBorderAlpha(GroupInfo group) =>
            _appLayout.IsEditMode
                ? (group.IsAutoCategory ? (byte)176 : (byte)148)
                : (byte)32;

        private bool AutoFitGroup(GroupInfo group, bool clampPosition = true)
        {
            if (group.IsSizeLocked)
            {
                return false;
            }

            int itemCount = Math.Max(1, group.ItemNames.Count);
            int columns;
            double desiredWidth;
            if (_appLayout.CompactGroupLayout)
            {
                (columns, desiredWidth) = itemCount switch
                {
                    1 => (1, 176),
                    2 => (2, 220),
                    <= 6 => (3, 280),
                    <= 9 => (3, 304),
                    _ => (4, 352)
                };
            }
            else
            {
                (columns, desiredWidth) = itemCount switch
                {
                    1 => (1, 190),
                    2 => (2, 220),
                    _ => (3, GroupPreferredWidth)
                };
            }

            if (group.UseUniformTrackWidth)
            {
                desiredWidth = GroupUniformTrackWidth;
            }

            int rows = Math.Clamp(
                (int)Math.Ceiling(itemCount / (double)columns),
                1,
                GroupMaxAutoRows);
            if (group.DesktopRole != DesktopZoneRole.None)
            {
                desiredWidth = LightDesktopLayoutPolicy.ColumnWidth;
                rows = LightDesktopLayoutPolicy.Rows(group.DesktopRole);
            }
            double desiredHeight = Math.Max(
                GroupMinHeight,
                GroupHeaderHeight + 14 + rows * GetGroupedIconRowHeight());

            DesktopMonitorRegion monitor = GetMonitorForItemRect(GetGroupBounds(group));
            desiredWidth = Math.Clamp(
                desiredWidth,
                GroupMinWidth,
                Math.Max(GroupMinWidth, Math.Min(GroupMaxAutoWidth, monitor.WorkArea.Width - 28)));
            desiredHeight = Math.Clamp(
                desiredHeight,
                GroupMinHeight,
                Math.Max(GroupMinHeight, monitor.WorkArea.Height - 28));

            bool changed = Math.Abs(group.Width - desiredWidth) > 0.5 ||
                           Math.Abs(group.Height - desiredHeight) > 0.5;
            group.Width = desiredWidth;
            group.Height = desiredHeight;
            if (clampPosition)
            {
                ClampGroupToCanvas(group);
            }

            return changed;
        }

        private void AutoFitGroupAndUnlock(GroupInfo group)
        {
            double originalX = group.X;
            double originalY = group.Y;
            double originalWidth = group.Width;
            double originalHeight = group.Height;
            bool wasSizeLocked = group.IsSizeLocked;
            group.IsSizeLocked = false;
            AutoFitGroup(group);
            RebuildDesktopIconsAndSaveLayout();
            bool layoutChanged = group.X != originalX ||
                                 group.Y != originalY ||
                                 group.Width != originalWidth ||
                                 group.Height != originalHeight ||
                                 wasSizeLocked;
            if (layoutChanged)
            {
                SetSmartLayoutUndoSnapshot(null);
            }

            StatusText.Text = $"“{group.Name}”已按内容自动适应尺寸";
        }

        private IEnumerable<string> GetSortedGroupItemNames(
            GroupInfo group,
            IReadOnlyDictionary<string, string> existing)
        {
            IEnumerable<string> items = group.ItemNames.Where(existing.ContainsKey);
            DateTime SafeFileTime(string path, bool creation)
            {
                if (ShellItemLocation.TryDecode(path, out _, out _))
                {
                    return DateTime.MinValue;
                }

                try
                {
                    return creation ? File.GetCreationTimeUtc(path) : File.GetLastWriteTimeUtc(path);
                }
                catch
                {
                    return DateTime.MinValue;
                }
            }

            return group.SortMode switch
            {
                GroupSortMode.Name => items.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase),
                GroupSortMode.Type => items
                    .OrderBy(name => GetDesktopItemTypeSortKey(existing[name]), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase),
                GroupSortMode.ModifiedTime => items
                    .OrderByDescending(name => SafeFileTime(existing[name], creation: false))
                    .ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase),
                GroupSortMode.CreatedTime => items
                    .OrderByDescending(name => SafeFileTime(existing[name], creation: true))
                    .ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase),
                GroupSortMode.FoldersFirst => items
                    .OrderByDescending(name => IsDesktopItemFolderLike(existing[name]))
                    .ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase),
                _ => items
            };
        }

        private string GetDesktopItemTypeSortKey(string location) => _desktopItemTypes.GetTypeSortKey(location);

        private bool IsDesktopItemFolderLike(string location) => _desktopItemTypes.IsFolderLike(location);

        private void SetGroupSortMode(GroupInfo group, GroupSortMode mode)
        {
            group.SortMode = mode;
            RebuildDesktopIconsAndSaveLayout();
            StatusText.Text = mode == GroupSortMode.Custom
                ? $"“{group.Name}”已恢复自定义顺序"
                : $"“{group.Name}”已按{GetGroupSortModeDisplayName(mode)}排序";
        }

        private static string GetGroupSortModeDisplayName(GroupSortMode mode) => mode switch
        {
            GroupSortMode.Name => "名称",
            GroupSortMode.Type => "类型",
            GroupSortMode.ModifiedTime => "修改时间",
            GroupSortMode.CreatedTime => "创建时间",
            GroupSortMode.FoldersFirst => "文件夹优先",
            _ => "自定义顺序"
        };

        private List<GroupVirtualItem> BuildGroupVirtualItems(
            GroupInfo group,
            IReadOnlyDictionary<string, string> existing)
        {
            var items = new List<GroupVirtualItem>(group.ItemNames.Count);
            foreach (string name in GetSortedGroupItemNames(group, existing))
            {
                if (existing.TryGetValue(name, out string? fullPath))
                {
                    items.Add(new GroupVirtualItem(name, fullPath));
                }
            }

            return items;
        }

        private FrameworkElement CreateGroupVisual(GroupInfo group, Dictionary<string, string> existing)
        {
            return CreateGroupVisualWithItems(group, BuildGroupVirtualItems(group, existing));
        }

        private FrameworkElement CreateGroupVisualWithItems(GroupInfo group, IReadOnlyList<GroupVirtualItem> virtualItems)
        {
            double displayHeight = GetGroupDisplayHeight(group);
            Color accentColor = GetGroupAccentColor(group);
            Color paperSurface = WarmPaperTheme.PanelSurfaceColor;
            Brush accentBrush = CreateFrozenBrush(accentColor);
            Brush headerBrush = MediaBrushes.Transparent;
            Brush hoverHeaderBrush = CreateFrozenBrush(Color.FromArgb(52, 255, 255, 255));
            Brush bodyBrush = MediaBrushes.Transparent;
            byte normalBorderAlpha = GetGroupNormalBorderAlpha(group);
            Brush normalBorderBrush = CreateFrozenBrush(WithAlpha(WarmPaperTheme.BorderColor, normalBorderAlpha));
            Brush hoverBorderBrush = CreateFrozenBrush(WithAlpha(accentColor, 112));
            Style? headerButtonStyle = TryFindResource("GroupHeaderIconButtonStyle") as Style;
            bool isDrawer = IsLightDesktopEntry(group);
            string headerInteractionToolTip = GetGroupHeaderInteractionToolTip(_appLayout.IsEditMode, isDrawer);
            string? categoryDescription = group.IsAutoCategory ? "自动识别分类；手工拖动和重命名会被保留" :
                !string.IsNullOrWhiteSpace(group.UserRuleId) ? "用户规则创建的虚拟分组；真实文件未移动" : null;

            var header = new Border
            {
                Height = GroupHeaderHeight,
                Background = headerBrush,
                CornerRadius = group.IsCollapsed
                    ? new CornerRadius(11)
                    : new CornerRadius(11, 11, 0, 0),
                Cursor = _appLayout.IsEditMode && !isDrawer ? Cursors.SizeAll : Cursors.Arrow,
                ToolTip = DesktopContextMenuAppearance.CreateDetailToolTip(group.Name, categoryDescription, headerInteractionToolTip),
                Tag = group
            };
            System.Windows.Automation.AutomationProperties.SetName(header, group.Name);
            System.Windows.Automation.AutomationProperties.SetHelpText(header, categoryDescription is null
                ? headerInteractionToolTip : $"{categoryDescription}\n{headerInteractionToolTip}");

            var headerLayer = new Grid();
            headerLayer.Children.Add(new Border
            {
                Width = 2,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 8, 0, 8),
                CornerRadius = new CornerRadius(0, 2, 2, 0),
                Background = accentBrush,
                Opacity = 0,
                IsHitTestVisible = false
            });
            headerLayer.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Background = MediaBrushes.Transparent,
                IsHitTestVisible = false
            });

            var headerGrid = new Grid { Margin = new Thickness(4, 2, 3, 2) };
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            string collapseAction = isDrawer ? "关闭内容，保留入口" : group.IsCollapsed ? "展开分组" : "收起分组";
            var collapseButton = new Button
            {
                Content = group.IsCollapsed && !IsLightDesktopEntry(group) ? "▸" : "▾",
                ToolTip = DesktopContextMenuAppearance.CreateToolTip(collapseAction),
                Tag = group,
                Style = headerButtonStyle
            };
            System.Windows.Automation.AutomationProperties.SetName(collapseButton, collapseAction);
            collapseButton.Click += (_, _) => ToggleGroupCollapsed(group);
            Grid.SetColumn(collapseButton, 5);

            var titlePanel = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 6, 0)
            };
            titlePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titlePanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var titleDot = new Border
            {
                Width = 7,
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = accentBrush,
                Margin = new Thickness(0, 0, 7, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Grid.SetColumn(titleDot, 0);
            var titleText = new TextBlock
            {
                Text = group.Name,
                Foreground = WarmPaperTheme.PrimaryTextBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(titleText, 1);
            titlePanel.Children.Add(titleDot);
            titlePanel.Children.Add(titleText);
            Grid.SetColumn(titlePanel, 1);

            var countBadge = new Border
            {
                MinWidth = 20,
                Height = 22,
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(2, 0, 3, 0),
                CornerRadius = new CornerRadius(11),
                Background = MediaBrushes.Transparent,
                BorderBrush = MediaBrushes.Transparent,
                BorderThickness = new Thickness(0),
                Child = new TextBlock
                {
                    Text = $"{group.ItemNames.Count}",
                    Foreground = WarmPaperTheme.SecondaryTextBrush,
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            Grid.SetColumn(countBadge, 2);

            Border? autoBadge = null;
            if (group.Width >= 250)
            {
                string badgeHelp = group.IsAutoCategory ? "虚拟自动分类：拖入只改变分类，不移动真实文件" :
                    !string.IsNullOrWhiteSpace(group.UserRuleId) ? "用户规则虚拟分组：规则只改变本地布局，不移动真实文件" :
                    "虚拟分类：拖入只改变分类，不移动真实文件";
                autoBadge = new Border
                {
                    ToolTip = DesktopContextMenuAppearance.CreateToolTip(new TextBlock { Text = badgeHelp, TextWrapping = TextWrapping.Wrap }),
                    Height = 22,
                    Padding = new Thickness(7, 0, 7, 0),
                    Margin = new Thickness(0, 0, 3, 0),
                    CornerRadius = new CornerRadius(11),
                    Background = new SolidColorBrush(WithAlpha(
                        BlendColor(accentColor, paperSurface, 0.88),
                        244)),
                    BorderBrush = new SolidColorBrush(WithAlpha(accentColor, 116)),
                    BorderThickness = new Thickness(1),
                    Visibility = _appLayout.IsEditMode ? Visibility.Visible : Visibility.Collapsed,
                    Child = new TextBlock
                    {
                        Text = group.IsAutoCategory
                            ? "自动分类"
                            : !string.IsNullOrWhiteSpace(group.UserRuleId)
                                ? "用户规则"
                                : "分类",
                        Foreground = WarmPaperTheme.PrimaryTextBrush,
                        FontSize = 10.5,
                        FontWeight = FontWeights.SemiBold,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                System.Windows.Automation.AutomationProperties.SetHelpText(autoBadge.Child, badgeHelp);
                Grid.SetColumn(autoBadge, 3);
            }

            var menuButton = new Button
            {
                Content = "⋯",
                ToolTip = DesktopContextMenuAppearance.CreateToolTip("分组菜单"),
                Tag = group,
                Style = headerButtonStyle,
                Opacity = _appLayout.IsEditMode ? 1 : 0
            };
            System.Windows.Automation.AutomationProperties.SetName(menuButton, "分组菜单");
            var groupMenu = DesktopContextMenuAppearance.CreateMenu();
            GuardMenuOwner(groupMenu, () => _groupPeekVisuals.TryGetValue(group.Id, out var current) &&
                ReferenceEquals(current.HeaderMenu, groupMenu));
            TrackGroupContextMenu(groupMenu);
            groupMenu.Items.Add(CreatePasteFilesMenuItem(groupMenu));
            groupMenu.Items.Add(new Separator());
            var renameItem = DesktopContextMenuAppearance.CreateItem("重命名", "\uE8AC");
            renameItem.IsEnabled = _appLayout.IsEditMode;
            renameItem.Click += (_, _) => RenameGroup(group);
            var collapseItem = group.IsCollapsed
                ? DesktopContextMenuAppearance.CreateItem("展开", "\uE70D")
                : DesktopContextMenuAppearance.CreateItem("收起", "\uE70E");
            collapseItem.Click += (_, _) => ToggleGroupCollapsed(group);
            var toggleAllGroupsItem = DesktopContextMenuAppearance.CreateItem(GetVisibleGroupsToggleHeader(), "\uE8FD");
            toggleAllGroupsItem.Click += (_, _) => ToggleAllGroupsCollapsed();
            var autoFitItem = DesktopContextMenuAppearance.CreateItem(
                group.IsSizeLocked ? "自动适应尺寸" : "重新适应内容", "\uE9A6");
            autoFitItem.Click += (_, _) => AutoFitGroupAndUnlock(group);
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
                sortItem.Click += (_, _) => SetGroupSortMode(group, mode);
                sortMenu.Items.Add(sortItem);
            }
            var selectionSeparator = new Separator();
            var toggleGroupSelectionItem = DesktopContextMenuAppearance.CreateItem("选择此分组的项目", "\uE8B3");
            toggleGroupSelectionItem.ToolTip = "只更新当前会话选择，不修改布局或真实文件";
            toggleGroupSelectionItem.Click += (_, _) => ToggleGroupItemSelection(group);
            var moveSelectedItem = DesktopContextMenuAppearance.CreateItem("将所选项目移入此分组", "\uE8DE");
            moveSelectedItem.Visibility = Visibility.Collapsed;
            moveSelectedItem.Click += (_, _) => MoveSelectedItemsToGroup(group);
            var deleteItem = DesktopContextMenuAppearance.CreateItem("删除分组", "\uE74D");
            deleteItem.IsEnabled = _appLayout.IsEditMode;
            deleteItem.Click += (_, args) => DeleteGroup_Click(menuButton, args);
            groupMenu.Items.Add(renameItem);
            groupMenu.Items.Add(collapseItem);
            groupMenu.Items.Add(toggleAllGroupsItem);
            groupMenu.Items.Add(autoFitItem);
            var otherCategoriesItem = DesktopContextMenuAppearance.CreateItem(
                IsLightDesktopEntry(group) ? "移出其他分类" : "移入其他分类", "\uE8B7");
            otherCategoriesItem.IsEnabled = _appLayout.IsEditMode;
            otherCategoriesItem.Visibility = IsLightDesktopEntry(group) || group.DesktopRole == DesktopZoneRole.None
                ? Visibility.Visible : Visibility.Collapsed;
            otherCategoriesItem.Click += (_, _) => SetOtherCategoryMembership(group, !IsLightDesktopEntry(group));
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
                toggleAllGroupsItem.Header = GetVisibleGroupsToggleHeader();
                toggleAllGroupsItem.IsEnabled = _appLayout.Groups.Any(candidate => !IsLightDesktopEntry(candidate));
                foreach (MenuItem sortItem in sortMenu.Items)
                {
                    sortItem.IsChecked = group.SortMode == (GroupSortMode)sortItem.Tag;
                }
                List<string> selectedNames = _selectedItemNames
                    .Where(_desktopItems.ContainsKey)
                    .ToList();
                int movableCount = selectedNames.Count(name =>
                    !group.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase));
                bool hasPendingPhysicalItem = selectedNames.Any(name =>
                    _desktopItems.TryGetValue(name, out string? location) &&
                    !ShellItemLocation.TryDecode(location, out _, out _) &&
                    IsFileOperationPending(location));
                GroupItemSelectionPlan selectionPlan = GroupItemSelectionPolicy.CreatePlan(
                    group.ItemNames,
                    _desktopItems.Keys,
                    _selectedItemNames);
                toggleGroupSelectionItem.IsEnabled = selectionPlan.ItemCount > 0;
                toggleGroupSelectionItem.Header = selectionPlan.ItemCount == 0
                    ? "此分组没有可选项目"
                    : selectionPlan.Select
                        ? $"选择此分组的 {selectionPlan.ItemCount} 项"
                        : $"取消选择此分组的 {selectionPlan.ItemCount} 项";
                moveSelectedItem.Visibility = selectedNames.Count > 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                moveSelectedItem.IsEnabled = movableCount > 0 && !hasPendingPhysicalItem;
                moveSelectedItem.Header = movableCount == 0
                    ? "所选项目已在此分组"
                    : $"将所选 {movableCount} 项移入此分组";
                moveSelectedItem.ToolTip = hasPendingPhysicalItem
                    ? "所选项目中有真实文件操作正在进行，暂不能修改分类"
                    : "只改变虚拟分类，不移动真实文件";
            };
            menuButton.Click += (_, _) => DesktopContextMenuAppearance.OpenBelow(groupMenu, menuButton);
            Grid.SetColumn(menuButton, 4);

            var closeButton = new Button
            {
                Content = "×",
                ToolTip = DesktopContextMenuAppearance.CreateToolTip("删除分组"),
                Tag = group,
                Style = headerButtonStyle,
                Visibility = Visibility.Collapsed
            };
            System.Windows.Automation.AutomationProperties.SetName(closeButton, "删除分组");
            closeButton.Click += DeleteGroup_Click;
            Grid.SetColumn(closeButton, 0);

            headerGrid.Children.Add(collapseButton);
            headerGrid.Children.Add(titlePanel);
            headerGrid.Children.Add(countBadge);
            if (autoBadge != null)
            {
                headerGrid.Children.Add(autoBadge);
            }
            headerGrid.Children.Add(menuButton);
            headerGrid.Children.Add(closeButton);
            headerLayer.Children.Add(headerGrid);
            header.Child = headerLayer;

            // 使用预览事件并由标题栏自身捕获鼠标。旧实现把鼠标捕获交给外层容器，
            // 光标一离开标题栏后 Move/Up 就不再回到这些处理器，导致分组看起来无法移动。
            header.PreviewMouseLeftButtonDown += GroupHeader_MouseLeftButtonDown;
            header.PreviewMouseMove += GroupHeader_MouseMove;
            header.PreviewMouseLeftButtonUp += GroupHeader_MouseLeftButtonUp;
            header.LostMouseCapture += GroupHeader_LostMouseCapture;
            header.ContextMenu = groupMenu;

            double groupedTileWidth = GetGroupedIconTileWidth(group);
            double groupedTileMargin = _appLayout.CompactGroupLayout ? 1.5 : 2;
            int groupedColumns = GetDesiredGroupColumnCount(group);
            double groupedSlotWidth = groupedTileWidth + groupedTileMargin * 2;
            double initialScrollOffset = _groupScrollOffsets.TryGetValue(group.Id, out double savedOffset)
                ? savedOffset
                : 0;
            var itemsPanel = new VirtualizingGroupPanel(
                virtualItems,
                item => CreateIconVisual(item.FullPath, item.DisplayName, group),
                visual => UnregisterIconVisualTree(visual),
                groupedColumns,
                groupedSlotWidth,
                GetGroupedIconRowHeight(),
                initialScrollOffset,
                offset => RememberGroupScrollOffset(group.Id, offset))
            {
                Margin = _appLayout.CompactGroupLayout
                    ? new Thickness(6, 6, 6, 6)
                    : new Thickness(8, 7, 8, 8),
                Width = GetGroupedIconPanelWidth(group),
                HorizontalAlignment = HorizontalAlignment.Center,
                ClipToBounds = true,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true
            };

            var scrollViewer = new ScrollViewer
            {
                Content = itemsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(1),
                Focusable = false,
                CanContentScroll = true,
                PanningMode = PanningMode.VerticalOnly,
                UseLayoutRounding = true,
                SnapsToDevicePixels = true,
                Style = TryFindResource("GroupScrollViewerStyle") as Style
            };
            itemsPanel.ScrollOwner = scrollViewer;

            var bodyLayer = new Grid();
            bodyLayer.Children.Add(scrollViewer);
            if (IsLightDesktopEntry(group) && virtualItems.Count == 0)
            {
                bodyLayer.Children.Add(new TextBlock
                {
                    Text = "暂无项目\n将桌面项目拖到分类入口即可加入",
                    FontSize = 12,
                    Foreground = WarmPaperTheme.SecondaryTextBrush,
                    TextAlignment = TextAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(16, 8, 16, 8),
                    IsHitTestVisible = false
                });
            }
            var bodyDivider = new Border
            {
                Height = 1,
                Margin = new Thickness(8, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Background = accentBrush,
                Opacity = 0,
                IsHitTestVisible = false
            };
            bodyLayer.Children.Add(bodyDivider);

            var body = new Border
            {
                ContextMenu = groupMenu,
                Visibility = group.IsCollapsed ? Visibility.Collapsed : Visibility.Visible,
                Background = bodyBrush,
                CornerRadius = new CornerRadius(0, 0, 11, 11),
                Child = bodyLayer
            };

            var resizeThumb = new Thumb
            {
                Visibility = group.IsCollapsed || !_appLayout.IsEditMode
                    ? Visibility.Collapsed
                    : Visibility.Visible,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Tag = group,
                Style = TryFindResource("GroupResizeThumbStyle") as Style
            };
            resizeThumb.DragStarted += ResizeThumb_DragStarted;
            resizeThumb.DragDelta += ResizeThumb_DragDelta;
            resizeThumb.DragCompleted += ResizeThumb_DragCompleted;

            var outer = new Grid
            {
                Width = group.Width,
                Height = displayHeight,
                Tag = group
            };
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            Grid.SetRow(header, 0);
            Grid.SetRow(body, 1);
            Grid.SetRow(resizeThumb, 0);
            Grid.SetRowSpan(resizeThumb, 2);

            outer.Children.Add(header);
            outer.Children.Add(body);
            outer.Children.Add(resizeThumb);

            var container = new Border
            {
                Child = outer,
                Background = LightDesktopSurfaceBrush,
                BorderBrush = normalBorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                ClipToBounds = true,
                Tag = group,
                Opacity = 1.0,
                SnapsToDevicePixels = true
            };

            void SetHoverActionsVisible(bool visible)
            {
                if (_appLayout.IsEditMode)
                {
                    menuButton.Opacity = 1;
                    if (autoBadge != null)
                    {
                        autoBadge.Visibility = Visibility.Visible;
                    }
                    return;
                }

                menuButton.Opacity = visible ? 1 : 0;
                resizeThumb.Opacity = visible ? 1 : 0;
                if (autoBadge != null)
                {
                    autoBadge.Visibility = Visibility.Collapsed;
                }
            }

            bool IsCurrentCard() => _groupPeekVisuals.TryGetValue(group.Id, out var current) &&
                ReferenceEquals(current.Container, container);
            container.MouseEnter += (_, _) =>
            {
                if (!IsCurrentCard()) return;
                container.BorderBrush = hoverBorderBrush;
                header.Background = hoverHeaderBrush;
                SetHoverActionsVisible(true);
                RequestGroupPeek(group.Id);
            };
            container.MouseLeave += (_, _) =>
            {
                if (!IsCurrentCard()) return;
                container.BorderBrush = normalBorderBrush;
                header.Background = headerBrush;
                if (!groupMenu.IsOpen)
                {
                    SetHoverActionsVisible(false);
                }
                ScheduleGroupPeekClose(group.Id);
            };
            groupMenu.Closed += (_, _) =>
            {
                if (IsCurrentCard() && !container.IsMouseOver)
                {
                    SetHoverActionsVisible(false);
                    ScheduleGroupPeekClose(group.Id);
                }
            };
            container.IsKeyboardFocusWithinChanged += (_, _) =>
                SetHoverActionsVisible(container.IsKeyboardFocusWithin || container.IsMouseOver || groupMenu.IsOpen);
            _groupItemPanels[group.Id] = itemsPanel;
            _groupDropTargets[group.Id] = container;
            RegisterGroupPeekVisual(
                group,
                container,
                outer,
                header,
                body,
                bodyDivider,
                itemsPanel,
                groupMenu);
            return container;
        }

        private string GetIconCacheKey(string path) => _desktopItemTypes.GetIconCacheKey(path);

        // ==================== 自由图标拖拽 ====================

    }
}
