// 分组拖动、缩放、删除与重命名
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private Point? _groupDragLastCanvasPoint;
        private void GroupHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement header ||
                header.Tag is not GroupInfo group ||
                e.ChangedButton != MouseButton.Left ||
                _draggedElement != null)
            {
                return;
            }

            // 标题栏中的收起、菜单、删除按钮继续保持正常点击，不触发分组拖动。
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source != null && source != header)
            {
                if (source is ButtonBase)
                {
                    return;
                }

                source = VisualTreeHelper.GetParent(source) ?? LogicalTreeHelper.GetParent(source);
            }

            if (ShouldToggleGroupSelectionFromHeader(
                    e.ChangedButton,
                    e.ClickCount,
                    Keyboard.Modifiers))
            {
                _groupRangeSelectionAnchor = null;
                ToggleGroupItemSelection(group);
                e.Handled = true;
                return;
            }

            if (ShouldToggleGroupCollapsedFromHeader(
                    e.ChangedButton,
                    e.ClickCount,
                    Keyboard.Modifiers,
                    _appLayout.IsEditMode))
            {
                ToggleGroupCollapsed(group);
                e.Handled = true;
                return;
            }

            if (!_appLayout.IsEditMode)
            {
                return;
            }

            // 内容抽屉不是入口本身；只能通过入口上的编辑把手修改锚点。
            if (IsLightDesktopEntry(group) && header.Name != "LightDesktopEntryDragHandle") return;

            if (e.ClickCount == 2)
            {
                AutoFitGroupAndUnlock(group);
                e.Handled = true;
                return;
            }

            UIElement? container = IsLightDesktopEntry(group) && _lightDesktopEntries.TryGetValue(group.Id, out Border? entry)
                ? entry : FindGroupContainer(header);
            if (container == null)
            {
                return;
            }

            ClearPendingIconDrag();
            // 提升入口会更换视觉父节点；布局刷新前必须沿用按下时的入口内偏移，避免首帧跳动。
            Point dragStartOffset = e.GetPosition(container);
            if (IsLightDesktopEntry(group) && container is Border entryBorder)
                PromoteOtherCategoryEntryForDrag(entryBorder);
            _draggedElement = container;
            _draggedGroup = group;
            _draggedIsGroup = true;
            _groupDragCaptureElement = header;
            _groupDragStartPosition = new Point(group.X, group.Y);
            _groupDragMouseDownCanvasPoint = e.GetPosition(IconCanvas);
            _groupDragLastCanvasPoint = _groupDragMouseDownCanvasPoint;
            _groupDragMoved = false;
            _dragStartOffset = dragStartOffset;

            // 必须由接收 Move/Up 事件的标题栏捕获鼠标，而不是外层分组容器。
            // 这样即使光标移出标题栏，拖动仍能连续进行。
            if (!Mouse.Capture(header, CaptureMode.Element))
            {
                ResetGroupDragState();
                RefreshLightDesktopEntries();
                return;
            }

            e.Handled = true;
        }

        internal static bool ShouldToggleGroupSelectionFromHeader(
            MouseButton changedButton,
            int clickCount,
            ModifierKeys modifiers) =>
            changedButton == MouseButton.Left &&
            clickCount == 1 &&
            modifiers == ModifierKeys.Control;

        internal static bool ShouldToggleGroupCollapsedFromHeader(
            MouseButton changedButton,
            int clickCount,
            ModifierKeys modifiers,
            bool isEditMode) =>
            !isEditMode &&
            changedButton == MouseButton.Left &&
            clickCount == 2 &&
            modifiers == ModifierKeys.None;

        internal static string GetGroupHeaderInteractionToolTip(bool isEditMode, bool isDrawer = false)
        {
            string action = (isEditMode, isDrawer) switch
            {
                (true, true) => "拖动「其他分类」入口的手柄可移动分组",
                (false, true) => "双击标题非按钮区域可关闭内容，保留入口",
                (true, false) => "拖动标题可移动分组；双击标题非按钮区域可自动适应尺寸",
                _ => "双击标题非按钮区域可收起或展开"
            };
            return $"{action}。\nCtrl+单击可选择或取消选择整组项目。";
        }

        private void GroupHeader_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedElement == null ||
                !_draggedIsGroup ||
                _draggedGroup == null ||
                _groupDragCaptureElement == null ||
                e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Point canvasPosition = e.GetPosition(IconCanvas);
            _groupDragLastCanvasPoint = canvasPosition;
            if (!_groupDragMoved)
            {
                double deltaX = canvasPosition.X - _groupDragMouseDownCanvasPoint.X;
                double deltaY = canvasPosition.Y - _groupDragMouseDownCanvasPoint.Y;
                if (Math.Abs(deltaX) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(deltaY) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }

                _groupDragMoved = true;
                Panel.SetZIndex(_draggedElement, 500);
                RefreshLightDesktopSection();
            }

            double left = canvasPosition.X - _dragStartOffset.X;
            double top = canvasPosition.Y - _dragStartOffset.Y;
            ClampGroupCoordinates(_draggedGroup, ref left, ref top);
            Canvas.SetLeft(_draggedElement, left);
            Canvas.SetTop(_draggedElement, top);
            if (_draggedGroup.DesktopRole == DesktopZoneRole.None && IsPointInOtherCategories(canvasPosition))
                StatusText.Text = "松开可移入其他分类";
            e.Handled = true;
        }

        private void GroupHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggedElement == null || !_draggedIsGroup)
            {
                return;
            }

            _groupDragLastCanvasPoint = e.GetPosition(IconCanvas);
            CompleteGroupDrag(commit: _groupDragMoved);
            e.Handled = true;
        }

        private void GroupHeader_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_isCompletingGroupDrag ||
                _draggedElement == null ||
                !_draggedIsGroup ||
                !ReferenceEquals(sender, _groupDragCaptureElement))
            {
                return;
            }

            // Alt+Tab、系统弹窗等意外中断时回到拖动前位置，避免留下半完成状态。
            CompleteGroupDrag(commit: false);
        }

        private void CompleteGroupDrag(bool commit)
        {
            if (_draggedElement == null || !_draggedIsGroup)
            {
                ResetGroupDragState();
                return;
            }

            UIElement draggedElement = _draggedElement;
            GroupInfo? draggedGroup = _draggedGroup;
            bool moved = _groupDragMoved;
            bool positionChanged = false;

            _isCompletingGroupDrag = true;
            try
            {
                if (_groupDragCaptureElement != null &&
                    ReferenceEquals(Mouse.Captured, _groupDragCaptureElement))
                {
                    Mouse.Capture(null);
                }
            }
            finally
            {
                _isCompletingGroupDrag = false;
            }

            if (draggedGroup != null && CompleteOtherCategoryDrag(draggedGroup, draggedElement, commit && moved))
                return;

            if (draggedGroup != null)
            {
                if (commit && moved)
                {
                    draggedGroup.X = SafeCanvasCoordinate(Canvas.GetLeft(draggedElement));
                    draggedGroup.Y = SafeCanvasCoordinate(Canvas.GetTop(draggedElement));
                    ClampGroupToCanvas(draggedGroup);
                    if (IntersectsFolderPortal(GetGroupBounds(draggedGroup)))
                    {
                        draggedGroup.X = _groupDragStartPosition.X;
                        draggedGroup.Y = _groupDragStartPosition.Y;
                        commit = false;
                        StatusText.Text = "分组不能覆盖只读文件夹入口，已恢复原位置";
                    }
                    else
                    {
                        positionChanged =
                            Math.Abs(draggedGroup.X - _groupDragStartPosition.X) > 0.01 ||
                            Math.Abs(draggedGroup.Y - _groupDragStartPosition.Y) > 0.01;
                    }
                }
                else
                {
                    draggedGroup.X = _groupDragStartPosition.X;
                    draggedGroup.Y = _groupDragStartPosition.Y;
                }

                Canvas.SetLeft(draggedElement, draggedGroup.X);
                Canvas.SetTop(draggedElement, draggedGroup.Y);
            }

            Panel.SetZIndex(draggedElement, 100);
            ResetGroupDragState();
            if (draggedGroup != null && IsLightDesktopEntry(draggedGroup)) RefreshLightDesktopEntries();
            else RefreshLightDesktopSection();

            if (commit && moved && positionChanged)
            {
                SetSmartLayoutUndoSnapshot(null);
                SaveLayout();
                StatusText.Text = draggedGroup == null
                    ? "分组位置已保存"
                    : $"已移动“{draggedGroup.Name}”";
            }
        }

        private void ResetGroupDragState()
        {
            _draggedElement = null;
            _draggedGroup = null;
            _draggedIsGroup = false;
            _groupDragCaptureElement = null;
            _groupDragMoved = false;
            _groupDragLastCanvasPoint = null;
        }

        private UIElement? FindGroupContainer(DependencyObject start)
        {
            DependencyObject? current = start;
            while (current != null)
            {
                DependencyObject? parent = VisualTreeHelper.GetParent(current);
                if (parent == IconCanvas && current is UIElement ui)
                {
                    return ui;
                }

                current = parent;
            }

            return null;
        }

        private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
        {
            if (!_appLayout.IsEditMode)
            {
                return;
            }

            if (sender is not FrameworkElement thumb || thumb.Tag is not GroupInfo group)
            {
                return;
            }

            DesktopMonitorRegion monitor = GetMonitorForItemRect(GetGroupBounds(group));
            double maxWidth = Math.Max(GroupMinWidth, monitor.WorkArea.Right - group.X);
            double maxHeight = Math.Max(GroupMinHeight, monitor.WorkArea.Bottom - group.Y);
            double proposedWidth = Math.Clamp(
                group.Width + e.HorizontalChange,
                GroupMinWidth,
                maxWidth);
            double proposedHeight = Math.Clamp(
                group.Height + e.VerticalChange,
                GroupMinHeight,
                maxHeight);
            if (IntersectsFolderPortal(new Rect(
                    group.X,
                    group.Y,
                    proposedWidth,
                    group.IsCollapsed ? GroupHeaderHeight : proposedHeight)))
            {
                StatusText.Text = "分组不能覆盖只读文件夹入口";
                return;
            }

            bool layoutChanged = !group.IsSizeLocked ||
                                 group.Width != proposedWidth ||
                                 group.Height != proposedHeight;
            group.IsSizeLocked = true;
            group.Width = proposedWidth;
            group.Height = proposedHeight;

            if (layoutChanged)
            {
                SetSmartLayoutUndoSnapshot(null);
            }

            if (VisualTreeHelper.GetParent(thumb) is Grid grid)
            {
                grid.Width = group.Width;
                grid.Height = group.Height;
            }

            if (_groupItemPanels.TryGetValue(group.Id, out VirtualizingGroupPanel? panel))
            {
                double tileMargin = _appLayout.CompactGroupLayout ? 1.5 : 2;
                panel.Width = GetGroupedIconPanelWidth(group);
                panel.UpdateLayoutMetrics(
                    GetDesiredGroupColumnCount(group),
                    GetGroupedIconTileWidth(group) + tileMargin * 2);
            }
            RefreshLightDesktopSection();
        }

        private void DeleteGroup_Click(object sender, RoutedEventArgs e)
        {
            if (!_appLayout.IsEditMode)
            {
                StatusText.Text = "请先开启编辑布局";
                return;
            }

            if (sender is not FrameworkElement fe || fe.Tag is not GroupInfo group)
            {
                return;
            }

            MessageBoxResult result = MessageBox.Show(
                $"删除分组“{group.Name}”？\n分组中的图标会回到桌面，不会删除任何文件。",
                "确认删除",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            DeleteGroup(group);
        }

        private void DeleteGroup(GroupInfo group)
        {
            List<string> releasedNames = group.ItemNames
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(name => _desktopItems.ContainsKey(name))
                .ToList();
            var releaseRequests = new List<(string Name, IconPosition Requested)>(releasedNames.Count);
            for (int i = 0; i < releasedNames.Count; i++)
            {
                string name = releasedNames[i];
                var position = new IconPosition
                {
                    X = group.X + (i % 4) * IconCellWidth,
                    Y = group.Y + GetGroupDisplayHeight(group) + 10 + (i / 4) * IconCellHeight
                };
                releaseRequests.Add((name, position));
            }

            var releasedNameSet = new HashSet<string>(
                releasedNames,
                StringComparer.OrdinalIgnoreCase);
            var ignoredGroupIds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase) { group.Id };
            Dictionary<string, IconPosition>? plan;
            if (_appLayout.SnapToGrid)
            {
                List<(string Name, IconPosition Requested)> alignedRequests = releaseRequests
                    .Select(request =>
                    {
                        IconPosition requested = ClonePosition(request.Requested);
                        ClampIconPosition(requested);
                        return (request.Name, requested);
                    })
                    .ToList();
                plan = TryPlanAlignedIconPositions(
                    alignedRequests,
                    GetOccupiedFreeGridCells(releasedNameSet),
                    ignoredGroupIds);
            }
            else
            {
                plan = TryPlanFreeIconPositions(
                    releaseRequests,
                    releasedNameSet,
                    ignoredGroupIds: ignoredGroupIds);
            }

            if (plan == null || plan.Count != releaseRequests.Count)
            {
                StatusText.Text = _appLayout.SnapToGrid
                    ? $"没有足够的可用网格，分组“{group.Name}”未删除"
                    : $"没有足够的可用位置，分组“{group.Name}”未删除";
                return;
            }

            Dictionary<string, IconPosition> releasedPositions = plan;

            long movedUtcTicks = DateTime.UtcNow.Ticks;
            foreach ((string name, IconPosition position) in releasedPositions)
            {
                _appLayout.FreeIcons[name] = position;
                _appLayout.ItemLastMovedUtcTicks[name] = movedUtcTicks;
            }

            if (group.IsAutoCategory)
            {
                foreach (string name in group.ItemNames)
                {
                    _appLayout.AutoClassificationOriginalPositions.Remove(name);
                }
            }

            Point? otherOrigin = IsLightDesktopEntry(group) ? GetOtherCategoryOrigin() : null;
            _appLayout.Groups.Remove(group);
            if (otherOrigin is Point origin) ReflowOtherCategoryAnchors(origin);
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIconsAndSaveLayout();
            StatusText.Text = $"已删除分组“{group.Name}”，恢复 {releasedPositions.Count} 个自由图标";
        }

        private void RenameGroup(GroupInfo group)
        {
            if (!_appLayout.IsEditMode)
            {
                StatusText.Text = "请先开启编辑布局";
                return;
            }

            SimpleInputDialog dialog = CreateInputDialog("重命名分组：", group.Name);
            if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.ResultText))
            {
                group.Name = dialog.ResultText.Trim();
                RebuildDesktopIconsAndSaveLayout();
            }
        }

        // ==================== 图标网格对齐 ====================

    }
}
