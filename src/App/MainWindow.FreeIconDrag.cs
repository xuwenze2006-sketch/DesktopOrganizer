// 图标拖动、取消与虚拟布局提交
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private void Icon_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement element)
            {
                return;
            }

            if (HandleIconOpenGesture(element, e.ClickCount))
            {
                e.Handled = true;
                return;
            }

            if (HandleControlClickSelection(element, e))
            {
                return;
            }

            _groupRangeSelectionAnchor = null;
            _pendingGroupedShiftRangeSelection = false;
            _pendingSingleItemSelection = ShouldBeginSingleItemSelection(
                Keyboard.Modifiers,
                e.ClickCount);
            string clickedName = GetIconDisplayName(element);
            if (_selectedItemNames.Count > 0 && !_selectedItemNames.Contains(clickedName))
            {
                ClearItemSelection();
            }

            // 锁定布局时仍允许把项目拖入真实文件夹或虚拟分类框；
            // 只有投放到空白处时才禁止改变自由图标坐标。
            // 单击只进入“可能拖动”状态。只有移动超过系统拖动阈值后才捕获鼠标，
            // 避免普通点击也启动挤压快照、动画和布局保存。
            _pendingIconDragElement = element;
            _pendingIconMouseDownCanvasPoint = e.GetPosition(IconCanvas);
            _dragStartOffset = e.GetPosition(element);
            e.Handled = true;
        }

        private void Icon_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedElement == null)
            {
                if (_pendingIconDragElement == null ||
                    !ReferenceEquals(sender, _pendingIconDragElement) ||
                    e.LeftButton != MouseButtonState.Pressed)
                {
                    return;
                }

                Point current = e.GetPosition(IconCanvas);
                if (Math.Abs(current.X - _pendingIconMouseDownCanvasPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(current.Y - _pendingIconMouseDownCanvasPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }

                if (!StartIconDrag(_pendingIconDragElement))
                {
                    ClearPendingIconDrag();
                    return;
                }
            }

            if (!_draggedIsGroup && ReferenceEquals(sender, _draggedElement) &&
                sender is FrameworkElement dragged && e.LeftButton == MouseButtonState.Pressed)
            {
                UpdateIconDropPreview(dragged, e.GetPosition(IconCanvas));
            }
        }

        private bool StartIconDrag(FrameworkElement element)
        {
            _draggedElement = element;
            _draggedIsGroup = false;
            _draggedGroup = null;
            ClearPendingIconDrag();
            _dragAllowsLayoutMove = _appLayout.IsEditMode;
            // 上一次挤压的回弹动画可能还在播放，不能把中途坐标当成新的起点。
            _dragOriginalPosition = element.Tag is IconTag tag &&
                _appLayout.FreeIcons.TryGetValue(tag.DisplayName, out var saved)
                ? ClonePosition(saved)
                : new IconPosition
                {
                    X = SafeCanvasCoordinate(Canvas.GetLeft(element)),
                    Y = SafeCanvasCoordinate(Canvas.GetTop(element))
                };
            MoveFreeIconVisual(element, _dragOriginalPosition, animate: false);

            if (_dragAllowsLayoutMove)
            {
                BeginPushPreviewSession(element);
            }
            else
            {
                CancelPushPreview(restoreVisuals: true);
                EndPushPreviewSession();
            }

            Panel.SetZIndex(element, 700);

            if (!Mouse.Capture(element, CaptureMode.Element))
            {
                ResetAllInteractionState(restoreDraggedVisual: true);
                return false;
            }

            return true;
        }

        private void ClearPendingIconDrag()
        {
            _pendingIconDragElement = null;
            _pendingGroupedShiftRangeSelection = false;
            _pendingSingleItemSelection = false;
        }

        private void Icon_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggedElement == null)
            {
                if (ReferenceEquals(sender, _pendingIconDragElement))
                {
                    bool applySingleSelection = _pendingSingleItemSelection;
                    FrameworkElement? clickedElement = sender as FrameworkElement;
                    ClearPendingIconDrag();
                    if (applySingleSelection && clickedElement != null)
                    {
                        SelectSingleItem(clickedElement);
                    }
                    e.Handled = true;
                }

                return;
            }

            if (_draggedIsGroup || !ReferenceEquals(sender, _draggedElement))
            {
                return;
            }

            if (ReferenceEquals(Mouse.Captured, sender)) CompleteIconDrop(e.GetPosition(IconCanvas));
            else ResetAllInteractionState(restoreDraggedVisual: true);
            e.Handled = true;
        }

        private void Icon_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_isCompletingIconDrop || _draggedIsGroup || !ReferenceEquals(sender, _draggedElement)) return;
            bool grouped = _groupedIconDragSourceGroup != null;
            ResetAllInteractionState(restoreDraggedVisual: true);
            StatusText.Text = grouped ? "拖动已取消，图标已回到原分类" : "拖动已取消，图标排列已恢复";
        }

        private void RestoreFreeIconToDragOrigin(UIElement dragged)
        {
            if (dragged is not FrameworkElement { Tag: IconTag tag }) return;
            var position = _appLayout.FreeIcons.GetValueOrDefault(tag.DisplayName) ?? _dragOriginalPosition;
            if (position != null)
            {
                MoveFreeIconVisual((FrameworkElement)dragged, position, animate: false);
            }
            Panel.SetZIndex(dragged, 200);
        }

        private bool IsCurrentDragSource(FrameworkElement dragged, IconTag tag)
        {
            if (_isClosing || _organizerPaused || _appLayout.UndoItemsAwaitingScan.Contains(tag.DisplayName) ||
                !ReferenceEquals(VisualTreeHelper.GetParent(dragged), IconCanvas) ||
                !_desktopItems.TryGetValue(tag.DisplayName, out string? path) ||
                !ShellItemLocation.AreEquivalent(path, tag.FullPath) ||
                (tag.Kind == DesktopItemKind.FileSystem && IsFileOperationPending(path))) return false;

            if (_groupedIconDragSourceGroup is { } source)
                return ReferenceEquals(source, tag.Group) && _appLayout.Groups.Contains(source) &&
                    source.ItemNames.Contains(tag.DisplayName, StringComparer.OrdinalIgnoreCase);

            if (tag.Group != null || !_freeIconVisuals.TryGetValue(tag.DisplayName, out var visual) ||
                !ReferenceEquals(visual, dragged)) return false;
            return !_appLayout.FreeIcons.TryGetValue(tag.DisplayName, out var saved)
                ? _pushPreviewOriginalPositions == null || _pushPreviewTemporarySource
                : _dragOriginalPosition == null || PositionsEqual(saved, _dragOriginalPosition);
        }

        private void CompleteIconDrop(
            Point finalCanvasPoint,
            Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>? confirmPhysicalFolderMove = null)
        {
            if (_draggedIsGroup || _draggedElement is not FrameworkElement dragged || _isCompletingIconDrop) return;
            if (dragged.Tag is not IconTag tag || !IsCurrentDragSource(dragged, tag))
            {
                ResetAllInteractionState(restoreDraggedVisual: true);
                StatusText.Text = "项目或布局已变化，已取消本次拖动";
                return;
            }

            // 松手前先撤回旧挤压，再按实际位置命中。真实操作在弹框前完成恢复。
            CancelPushPreview(restoreVisuals: true);
            switch (UpdateIconDropPreview(dragged, finalCanvasPoint))
            {
                case IconDropTarget.RecycleBin:
                    CompleteRecycleBinIconDrop(dragged);
                    return;
                case IconDropTarget.Folder:
                    CompletePhysicalFolderIconDrop(dragged, _activePhysicalFolderDropPath!, confirmPhysicalFolderMove);
                    return;
                case IconDropTarget.Blocked:
                    string reason = StatusText.Text;
                    ResetAllInteractionState(restoreDraggedVisual: true);
                    StatusText.Text = reason + "，已取消拖动";
                    return;
            }

            GroupInfo? target = _activeGroupDropTarget;
            ClearPhysicalFolderDropPreview();
            ClearGroupDropPreview();
            _isCompletingIconDrop = true;
            try { dragged.ReleaseMouseCapture(); }
            finally { _isCompletingIconDrop = false; }
            if (!ReferenceEquals(dragged, _draggedElement)) return;
            // 释放捕获会同步分派事件，可能已经换组或开始回填撤销结果。
            if (!IsCurrentDragSource(dragged, tag) || (target != null && !CanChangeMembers(target)))
            {
                ResetAllInteractionState(restoreDraggedVisual: true);
                StatusText.Text = "项目或布局已变化，已取消本次拖动";
                return;
            }

            bool changed;
            try
            {
                changed = target != null
                    ? DropIconIntoGroup(dragged, tag, target, finalCanvasPoint)
                    : DropIconOnDesktop(dragged, tag);
            }
            finally
            {
                Panel.SetZIndex(dragged, 200);
                ResetIconDragState();
            }
            if (changed) SaveLayout();
        }

        private bool DropIconIntoGroup(FrameworkElement dragged, IconTag tag, GroupInfo target, Point point)
        {
            var (order, boundary) = GetGroupDropPlacement(target, point);
            string name = tag.DisplayName;
            var result = ApplyVirtualGroupDrop(name, tag.Group, target, boundary, order);
            if (!result.Applied)
            {
                if (tag.Group != null) RebuildDesktopIcons();
                else RestoreFreeIconToDragOrigin(dragged);
                StatusText.Text = $"未能调整“{name}”的虚拟分类，图标已恢复";
                return false;
            }
            StatusText.Text = tag.Group == null
                ? $"已将“{name}”加入虚拟分类“{target.Name}”；真实文件未移动"
                : result.MovedBetweenGroups
                    ? $"已将“{name}”移动到虚拟分类“{target.Name}”；真实文件未移动"
                    : result.Changed
                        ? $"已调整“{name}”在“{target.Name}”中的自定义顺序"
                        : $"“{name}”在“{target.Name}”中的位置未改变";
            return result.Changed;
        }

        private bool DropIconOnDesktop(FrameworkElement dragged, IconTag tag)
        {
            string name = tag.DisplayName;
            if (tag.Group == null && (!_dragAllowsLayoutMove || !_appLayout.IsEditMode))
            {
                CancelPushPreview(restoreVisuals: true);
                RestoreFreeIconToDragOrigin(dragged);
                StatusText.Text = "布局已锁定；可拖入真实文件夹或分类框，空白处不会改变位置";
                return false;
            }
            if (TryCommitPushPreview(name, dragged, out int shiftedCount))
            {
                StatusText.Text = shiftedCount > 0 ? $"已插入“{name}”，向后挤压 {shiftedCount} 个图标" : $"已插入“{name}”";
                return true;
            }

            CancelPushPreview(restoreVisuals: true);
            IconPosition? position = new()
            {
                X = SafeCanvasCoordinate(Canvas.GetLeft(dragged)),
                Y = SafeCanvasCoordinate(Canvas.GetTop(dragged))
            };
            if (_appLayout.SnapToGrid)
                position = FindAlignedIconPosition(name, position,
                    tag.Group == null ? null : BuildGroupBoundsAfterRemovingItems([name]));

            if (position == null)
            {
                if (tag.Group != null) RebuildDesktopIcons();
                else RestoreFreeIconToDragOrigin(dragged);
                StatusText.Text = tag.Group == null ? $"没有可用网格，“{name}”已回到原位" : $"没有可用网格，“{name}”仍保留在原分类中";
                return false;
            }

            Canvas.SetLeft(dragged, position.X);
            Canvas.SetTop(dragged, position.Y);
            bool changed = CommitFreeIconDrop(name, tag.Group, position);
            if (tag.Group == null) StatusText.Text = changed ? $"已移动“{name}”" : $"“{name}”的位置未改变";
            return changed;
        }

        private GroupItemDropResult ApplyVirtualGroupDrop(
            string name,
            GroupInfo? sourceGroup,
            GroupInfo targetGroup,
            int insertionBoundary,
            IReadOnlyList<string> targetVisibleOrder)
        {
            bool wasInTargetGroup = targetGroup.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase);
            bool movedBetweenGroups = sourceGroup != null &&
                                      !ReferenceEquals(sourceGroup, targetGroup);
            if (!CanChangeMembers(targetGroup) || IsChangingItem(name) ||
                !GroupMembershipPolicy.HasSource(_appLayout.Groups, name, sourceGroup))
                return GroupItemDropResult.Rejected;
            GroupItemDropResult dropResult = GroupItemDropPolicy.Apply(
                _appLayout.Groups,
                name,
                sourceGroup?.Id,
                targetGroup.Id,
                insertionBoundary,
                targetVisibleOrder);
            if (!dropResult.Applied)
            {
                return dropResult;
            }

            if (sourceGroup?.IsAutoCategory == true && movedBetweenGroups)
                _appLayout.AutoClassificationOriginalPositions.Remove(name);
            _appLayout.FreeIcons.Remove(name);
            if (dropResult.Changed && !wasInTargetGroup)
            {
                _appLayout.ItemLastMovedUtcTicks[name] = DateTime.UtcNow.Ticks;
            }
            if (dropResult.Changed && !ReferenceEquals(sourceGroup, targetGroup))
            {
                SetSmartLayoutUndoSnapshot(null);
            }
            RebuildDesktopIcons();
            return dropResult;
        }

        private bool CommitFreeIconDrop(
            string name,
            GroupInfo? sourceGroup,
            IconPosition position)
        {
            if (IsChangingItem(name) || !GroupMembershipPolicy.HasSource(_appLayout.Groups, name, sourceGroup))
                return false;
            bool changed = sourceGroup != null ||
                           !_appLayout.FreeIcons.TryGetValue(
                               name,
                               out IconPosition? originalPosition) ||
                           originalPosition == null ||
                           !PositionsEqual(originalPosition, position);
            if (sourceGroup != null)
            {
                GroupMembershipPolicy.Detach(sourceGroup, name, _appLayout.AutoClassificationOriginalPositions);
                _appLayout.ItemLastMovedUtcTicks[name] = DateTime.UtcNow.Ticks;
            }

            if (changed)
            {
                _appLayout.FreeIcons[name] = position;
                SetSmartLayoutUndoSnapshot(null);
            }
            if (sourceGroup != null)
            {
                RebuildDesktopIcons();
                StatusText.Text = $"已将“{name}”移出分类，可在桌面自由摆放";
            }

            return changed;
        }
    }
}
