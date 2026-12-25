namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private enum IconDropTarget { Blocked, RecycleBin, Folder, Group, Desktop }

        // 自由图标和从分组中取出的图标共用同一套命中顺序。松手时用最终坐标再计算。
        private IconDropTarget UpdateIconDropPreview(FrameworkElement dragged, Point point)
        {
            double left = point.X - _dragStartOffset.X;
            double top = point.Y - _dragStartOffset.Y;
            ClampIconCoordinates(ref left, ref top);
            Canvas.SetLeft(dragged, left);
            Canvas.SetTop(dragged, top);

            if (UpdateRecycleBinDropPreview(point, dragged)) return IconDropTarget.RecycleBin;

            bool portal = IsPointOverFolderPortal(point) ||
                IntersectsFolderPortal(new Rect(left, top, IconCellWidth, IconCellHeight));
            if (portal || !_desktopGeometry.Monitors.Any(m => m.WorkArea.Contains(point)) ||
                IsCoveredByDesktopWidget(point))
            {
                ClearPhysicalFolderDropPreview();
                ClearGroupDropPreview();
                CancelPushPreview(restoreVisuals: true);
                StatusText.Text = portal ? "真实文件夹入口为只读，不接收拖放" : "请拖到桌面可用区域";
                return IconDropTarget.Blocked;
            }

            bool unavailable = UpdateCanvasDropTargets(point, dragged);
            if (_activePhysicalFolderDropPath != null || _activeGroupDropTarget != null)
            {
                CancelPushPreview(restoreVisuals: true);
                return _activePhysicalFolderDropPath != null ? IconDropTarget.Folder : IconDropTarget.Group;
            }
            if (unavailable)
            {
                CancelPushPreview(restoreVisuals: true);
                StatusText.Text = "目标项目当前不可用";
                return IconDropTarget.Blocked;
            }

            if (_pushPreviewPositions == null)
                StatusText.Text = _groupedIconDragSourceGroup != null ? "松开可移出当前分类框"
                    : _dragAllowsLayoutMove && _appLayout.IsEditMode ? "松开可放置图标" : "布局已锁定，松开将回到原位";
            if (_dragAllowsLayoutMove && _appLayout.IsEditMode && _groupedIconDragSourceGroup == null)
                UpdatePushPreview(left, top);
            return IconDropTarget.Desktop;
        }

        private bool IsCoveredByDesktopWidget(Point point)
        {
            var hit = RootGrid.InputHitTest(IconCanvas.TranslatePoint(point, RootGrid)) as DependencyObject;
            return hit != null && !ReferenceEquals(hit, RootGrid) && !IsDescendantOf(hit, IconCanvas);
        }

        // 已捕获的拖动图标位于最上层。跳过它，检查目标之上是否还有覆盖物。
        private bool UpdateCanvasDropTargets(Point point, FrameworkElement dragged)
        {
            DependencyObject? hit = null;
            VisualTreeHelper.HitTest(IconCanvas,
                visual => ReferenceEquals(visual, dragged) ||
                    visual is UIElement { IsVisible: false } ||
                    (visual is UIElement { IsHitTestVisible: false } && visual is not FrameworkElement { Tag: IconTag })
                    ? HitTestFilterBehavior.ContinueSkipSelfAndChildren : HitTestFilterBehavior.Continue,
                result =>
                {
                    hit = result.VisualHit;
                    return HitTestResultBehavior.Stop;
                }, new PointHitTestParameters(point));
            // 排队中的图标已从文件夹目标表移除，但仍遮挡下层项目。不能穿透投放。
            for (var current = hit; current != null && current != IconCanvas; current = VisualTreeHelper.GetParent(current))
            {
                if (current is not FrameworkElement { Tag: IconTag } tile) continue;
                if (tile.IsHitTestVisible && tile.IsEnabled) break;
                ClearGroupDropPreview();
                ClearPhysicalFolderDropPreview();
                return true;
            }

            UpdateGroupDropPreview(point, dragged, hit);
            return UpdatePhysicalFolderDropPreview(point, dragged, hit);
        }

        private static bool IsDropTargetExposed(FrameworkElement target, DependencyObject? hit) =>
            hit == null || IsDescendantOf(hit, target) || IsDescendantOf(target, hit);

        private bool UpdatePhysicalFolderDropPreview(Point canvasPoint, FrameworkElement draggedElement, DependencyObject? hit)
        {
            if (draggedElement?.Tag is IconTag { Kind: DesktopItemKind.ShellNamespace })
            {
                ClearPhysicalFolderDropPreview();
                return false;
            }

            FrameworkElement? nextVisual = null;
            string? nextPath = null;
            bool unavailable = false;
            bool preferPhysicalFolder =
                (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;

            foreach ((string folderPath, FrameworkElement visual) in _physicalFolderDropTargets)
            {
                if (ReferenceEquals(visual, draggedElement) || !visual.IsVisible)
                {
                    continue;
                }

                if (TryGetElementBoundsOnCanvas(visual, out Rect bounds) &&
                    IsPhysicalFolderDropHit(
                        bounds, canvasPoint, _activeGroupDropTarget != null, preferPhysicalFolder) &&
                    IsPointInsideClippedAncestors(visual, canvasPoint) &&
                    !(draggedElement?.Tag is IconTag draggedTag &&
                        PhysicalFolderMoveRequest.SamePath(draggedTag.FullPath, folderPath)))
                {
                    if (!visual.IsHitTestVisible || !visual.IsEnabled || IsFileOperationPending(folderPath) ||
                        (_activeGroupDropVisual != null && !IsDescendantOf(visual, _activeGroupDropVisual)) ||
                        !IsDropTargetExposed(visual, hit))
                    {
                        unavailable = true;
                        continue;
                    }
                    nextVisual = visual;
                    nextPath = folderPath;
                    break;
                }
            }

            if (_activeGroupDropTarget != null && nextPath == null)
            {
                ClearPhysicalFolderDropPreview();
                GroupInfo? sourceGroup = draggedElement?.Tag is IconTag sourceTag
                    ? sourceTag.Group ?? _groupedIconDragSourceGroup
                    : null;
                StatusText.Text = GetGroupDropStatus(_activeGroupDropTarget, sourceGroup);
                return false;
            }

            if (nextVisual is Border &&
                !string.IsNullOrWhiteSpace(nextPath))
            {
                // 每次事件都会先重算分类框目标；即使真实文件夹目标未变化，
                // 也必须先清掉刚恢复的分类框预览，保证最终提示与动作互斥。
                ClearGroupDropPreview();
            }

            if (ReferenceEquals(nextVisual, _activePhysicalFolderDropVisual) &&
                string.Equals(nextPath, _activePhysicalFolderDropPath, StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(nextPath))
                {
                    StatusText.Text = $"松开可移入真实文件夹“{Path.GetFileName(nextPath)}”";
                }
                return nextPath == null && unavailable;
            }

            ClearPhysicalFolderDropPreview();
            if (nextVisual is not Border targetBorder || string.IsNullOrWhiteSpace(nextPath))
            {
                return unavailable;
            }

            ClearGroupDropPreview();
            _activePhysicalFolderDropVisual = targetBorder;
            _activePhysicalFolderDropPath = nextPath;
            targetBorder.BorderBrush = FolderDropBorderBrush;
            targetBorder.BorderThickness = new Thickness(2);
            targetBorder.Background = FolderDropHighlightBrush;
            StatusText.Text = $"松开可移入真实文件夹“{Path.GetFileName(nextPath)}”";
            return false;
        }

        internal static bool IsPhysicalFolderDropHit(
            Rect bounds, Point point, bool insideGroup, bool preferPhysicalFolder)
        {
            if (!bounds.Contains(point))
            {
                return false;
            }

            // 分类内保留左右各四分之一用于插入排序；Shift 兼容整格投放。
            return !insideGroup || preferPhysicalFolder ||
                   point.X >= bounds.Left + bounds.Width * 0.25 &&
                   point.X < bounds.Right - bounds.Width * 0.25;
        }

        private bool IsPointInsideClippedAncestors(FrameworkElement visual, Point canvasPoint)
        {
            for (DependencyObject? ancestor = VisualTreeHelper.GetParent(visual);
                 ancestor != null && !ReferenceEquals(ancestor, IconCanvas);
                 ancestor = VisualTreeHelper.GetParent(ancestor))
            {
                if (ancestor is FrameworkElement { ClipToBounds: true } clipped &&
                    (!TryGetElementBoundsOnCanvas(clipped, out Rect bounds) ||
                     !bounds.Contains(canvasPoint)))
                {
                    return false;
                }
            }

            return true;
        }

        private void ClearPhysicalFolderDropPreview()
        {
            if (_activePhysicalFolderDropVisual is Border previousBorder)
            {
                string name = GetIconDisplayName(previousBorder);
                ApplyIconSelectionVisual(name, previousBorder, previousBorder.IsMouseOver);
            }

            _activePhysicalFolderDropVisual = null;
            _activePhysicalFolderDropPath = null;
        }

        private void UpdateGroupDropPreview(Point canvasPoint, FrameworkElement draggedElement, DependencyObject? hit)
        {
            GroupInfo? sourceGroup = draggedElement?.Tag is IconTag tag
                ? tag.Group ?? _groupedIconDragSourceGroup
                : null;
            FrameworkElement? nextVisual = null;
            GroupInfo? nextGroup = null;
            int nextZIndex = int.MinValue;
            foreach (GroupInfo group in _appLayout.Groups)
            {
                _groupDropTargets.TryGetValue(group.Id, out FrameworkElement? visual);
                _lightDesktopEntries.TryGetValue(group.Id, out Border? entry);
                foreach (FrameworkElement? candidate in new[] { visual, entry })
                {
                    if (candidate == null || !candidate.IsVisible || !candidate.IsHitTestVisible ||
                        Panel.GetZIndex(candidate) < nextZIndex ||
                        !TryGetElementBoundsOnCanvas(candidate, out Rect bounds) || !bounds.Contains(canvasPoint) ||
                        !IsPointInsideClippedAncestors(candidate, canvasPoint) || !IsDropTargetExposed(candidate, hit)) continue;
                    // ZIndex 相同的卡片按画布中的绘制顺序叠放，和布局模型的枚举顺序无关。
                    if (nextVisual != null && Panel.GetZIndex(candidate) == nextZIndex &&
                        IconCanvas.Children.IndexOf(candidate) < IconCanvas.Children.IndexOf(nextVisual)) continue;
                    nextVisual = candidate;
                    nextGroup = group;
                    nextZIndex = Panel.GetZIndex(candidate);
                }
            }

            if (nextVisual is not Border targetBorder || nextGroup == null)
            {
                ClearGroupDropPreview();
                return;
            }

            bool targetChanged =
                !ReferenceEquals(nextVisual, _activeGroupDropVisual) ||
                !ReferenceEquals(nextGroup, _activeGroupDropTarget);
            if (targetChanged)
            {
                ClearGroupDropPreview();
                _activeGroupDropVisual = targetBorder;
                _activeGroupDropTarget = nextGroup;
                targetBorder.BorderBrush = GroupDropBorderBrush;
                targetBorder.BorderThickness = new Thickness(2);
                targetBorder.Background = GroupDropHighlightBrush;
            }

            UpdateGroupInsertionIndicator(nextGroup, canvasPoint);
            StatusText.Text = GetGroupDropStatus(nextGroup, sourceGroup);
        }

        private void UpdateGroupInsertionIndicator(GroupInfo targetGroup, Point canvasPoint)
        {
            if (!_groupItemPanels.TryGetValue(targetGroup.Id, out VirtualizingGroupPanel? panel) ||
                !panel.IsVisible)
            {
                return;
            }

            try
            {
                Point panelPoint = IconCanvas.TranslatePoint(canvasPoint, panel);
                if (panel.ActualWidth > 0 &&
                    panel.ActualHeight > 0 &&
                    panelPoint.X >= 0 &&
                    panelPoint.Y >= 0 &&
                    panelPoint.X < panel.ActualWidth &&
                    panelPoint.Y < panel.ActualHeight)
                {
                    panel.ShowInsertionIndicator(panelPoint, GroupDropBorderBrush);
                }
                else
                {
                    panel.ClearInsertionIndicator();
                }
            }
            catch (InvalidOperationException)
            {
                panel.ClearInsertionIndicator();
            }
            catch (ArgumentException)
            {
                panel.ClearInsertionIndicator();
            }
        }

        private static string GetGroupDropStatus(GroupInfo targetGroup, GroupInfo? sourceGroup) =>
            ReferenceEquals(targetGroup, sourceGroup)
                ? $"松开可调整“{targetGroup.Name}”中的图标顺序"
                : $"松开可加入虚拟分类“{targetGroup.Name}”（不会移动真实文件）";

        private (List<string> VisibleOrder, int Boundary) GetGroupDropPlacement(
            GroupInfo targetGroup,
            Point canvasPoint)
        {
            if (!_groupItemPanels.TryGetValue(targetGroup.Id, out VirtualizingGroupPanel? panel) ||
                !panel.IsVisible)
            {
                List<string> fallbackOrder = GetSortedGroupItemNames(
                        targetGroup,
                        _desktopItems)
                    .ToList();
                return (fallbackOrder, fallbackOrder.Count);
            }

            List<string> renderedOrder = panel.GetItemNamesSnapshot().ToList();
            try
            {
                Point panelPoint = IconCanvas.TranslatePoint(canvasPoint, panel);
                if (panel.ActualWidth <= 0 ||
                    panel.ActualHeight <= 0 ||
                    panelPoint.X < 0 ||
                    panelPoint.Y < 0 ||
                    panelPoint.X >= panel.ActualWidth ||
                    panelPoint.Y >= panel.ActualHeight)
                {
                    // 标题栏、边框和滚动条也属于分类框投放区域，但不代表具体排序槽位。
                    return (renderedOrder, renderedOrder.Count);
                }
                return (renderedOrder, panel.CalculateInsertionBoundary(panelPoint));
            }
            catch (InvalidOperationException)
            {
                // 布局刷新或显示器切换期间视觉树可能短暂断开；此时安全地追加到末尾。
                return (renderedOrder, renderedOrder.Count);
            }
            catch (ArgumentException)
            {
                return (renderedOrder, renderedOrder.Count);
            }
        }

        private void ClearGroupDropPreview()
        {
            if (_activeGroupDropTarget is GroupInfo activeGroup &&
                _groupItemPanels.TryGetValue(activeGroup.Id, out VirtualizingGroupPanel? panel))
            {
                panel.ClearInsertionIndicator();
            }

            if (_activeGroupDropVisual is Border previousBorder &&
                _activeGroupDropTarget is GroupInfo previousGroup)
            {
                byte alpha = GetGroupNormalBorderAlpha(previousGroup);
                previousBorder.BorderBrush = CreateFrozenBrush(WithAlpha(WarmPaperTheme.BorderColor, alpha));
                previousBorder.BorderThickness = new Thickness(1);
                previousBorder.Background = _lightDesktopEntries.Values.Contains(previousBorder)
                    ? MediaBrushes.Transparent : LightDesktopSurfaceBrush;
            }

            _activeGroupDropVisual = null;
            _activeGroupDropTarget = null;
        }

        private bool TryGetElementBoundsOnCanvas(FrameworkElement element, out Rect bounds)
        {
            bounds = Rect.Empty;
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
            {
                return false;
            }

            try
            {
                GeneralTransform transform = element.TransformToAncestor(IconCanvas);
                Point topLeft = transform.Transform(new Point(0, 0));
                bounds = new Rect(topLeft, new Size(element.ActualWidth, element.ActualHeight));
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
