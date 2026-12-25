namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private FolderPortalInfo? _draggedFolderPortal;
        private FrameworkElement? _draggedFolderPortalVisual;
        private FrameworkElement? _folderPortalDragCaptureElement;
        private Point _folderPortalDragStartMousePoint;
        private Point _folderPortalDragStartPosition;
        private Point _folderPortalDragOffset;
        private bool _folderPortalDragMoved;

        private void FolderPortalHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (!_appLayout.IsEditMode || _organizerPaused ||
                e.ChangedButton != MouseButton.Left ||
                sender is not FrameworkElement header ||
                header.Tag is not FolderPortalInfo portal ||
                !IsCurrentFolderPortal(portal) ||
                IsUserInteractionActive() ||
                IsFolderPortalButtonSource(e.OriginalSource as DependencyObject))
            {
                return;
            }

            if (!_folderPortalVisuals.TryGetValue(portal.Id, out FrameworkElement? visual))
            {
                return;
            }

            _draggedFolderPortal = portal;
            _draggedFolderPortalVisual = visual;
            _folderPortalDragCaptureElement = header;
            _folderPortalDragStartMousePoint = e.GetPosition(IconCanvas);
            _folderPortalDragStartPosition = new Point(portal.X, portal.Y);
            _folderPortalDragOffset = e.GetPosition(visual);
            _folderPortalDragMoved = false;
            if (!Mouse.Capture(header, CaptureMode.Element))
            {
                ResetFolderPortalDragState();
                return;
            }

            e.Handled = true;
        }

        private void FolderPortalHeader_MouseMove(object sender, MouseEventArgs e)
        {
            if (_draggedFolderPortal == null ||
                _draggedFolderPortalVisual == null ||
                !ReferenceEquals(sender, _folderPortalDragCaptureElement) ||
                e.LeftButton != MouseButtonState.Pressed)
            {
                return;
            }

            Point current = e.GetPosition(IconCanvas);
            if (!_folderPortalDragMoved)
            {
                Vector delta = current - _folderPortalDragStartMousePoint;
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
                {
                    return;
                }
                _folderPortalDragMoved = true;
                Panel.SetZIndex(_draggedFolderPortalVisual, 600);
            }

            UpdateFolderPortalDragPreview(current, _draggedFolderPortal, _draggedFolderPortalVisual);
            e.Handled = true;
        }

        private void UpdateFolderPortalDragPreview(Point current, FolderPortalInfo portal, FrameworkElement visual)
        {
            Point clamped = ClampRectToUsableDesktop(
                current.X - _folderPortalDragOffset.X,
                current.Y - _folderPortalDragOffset.Y,
                portal.Width,
                FolderPortalPlacementPolicy.DisplayHeight(portal));
            Canvas.SetLeft(visual, clamped.X);
            Canvas.SetTop(visual, clamped.Y);
        }

        private void FolderPortalHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_draggedFolderPortal == null || _draggedFolderPortalVisual == null ||
                !ReferenceEquals(sender, _folderPortalDragCaptureElement))
            {
                return;
            }

            // 鼠标松手和最后一次移动之间仍可能跨过障碍边界。
            bool commit = _folderPortalDragMoved && ReferenceEquals(Mouse.Captured, sender);
            if (commit)
                UpdateFolderPortalDragPreview(e.GetPosition(IconCanvas), _draggedFolderPortal, _draggedFolderPortalVisual);
            CancelFolderPortalDrag(commit);
            e.Handled = true;
        }

        private void FolderPortalHeader_LostMouseCapture(object sender, MouseEventArgs e)
        {
            if (_draggedFolderPortal == null ||
                !ReferenceEquals(sender, _folderPortalDragCaptureElement))
            {
                return;
            }
            CancelFolderPortalDrag(commit: false);
        }

        private bool CanFinishFolderPortalDrag(FolderPortalInfo portal, FrameworkElement visual) =>
            _appLayout.IsEditMode && !_organizerPaused && IsCurrentFolderPortal(portal) &&
            portal.X == _folderPortalDragStartPosition.X && portal.Y == _folderPortalDragStartPosition.Y &&
            _folderPortalVisuals.TryGetValue(portal.Id, out var current) && ReferenceEquals(current, visual) &&
            IconCanvas.Children.Contains(visual);

        private void CancelFolderPortalDrag(bool commit)
        {
            var portal = _draggedFolderPortal;
            var visual = _draggedFolderPortalVisual;
            var header = _folderPortalDragCaptureElement;
            bool moved = _folderPortalDragMoved;
            // 释放捕获会同步触发 LostMouseCapture，先结束本次拖动，避免回调再次提交。
            ResetFolderPortalDragState();
            if (header != null && ReferenceEquals(Mouse.Captured, header))
                Mouse.Capture(null);
            if (portal == null || visual == null) return;

            double x = Canvas.GetLeft(visual);
            double y = Canvas.GetTop(visual);
            if (commit && moved && CanFinishFolderPortalDrag(portal, visual) &&
                double.IsFinite(x) && double.IsFinite(y) && (x != portal.X || y != portal.Y))
            {
                var candidate = new Rect(
                    x,
                    y,
                    portal.Width,
                    FolderPortalPlacementPolicy.DisplayHeight(portal));
                if (IsFolderPortalPlacementAvailable(candidate, portal.Id))
                {
                    portal.X = x;
                    portal.Y = y;
                    SaveLayout();
                    StatusText.Text = $"已移动只读入口“{portal.Name}”";
                }
                else
                {
                    StatusText.Text = "入口与现有桌面项目重叠，已恢复原位置";
                }
            }

            // 拖动期间只动视觉，取消无需改写布局，避免撤回其它操作已保存的新位置。
            Canvas.SetLeft(visual, portal.X);
            Canvas.SetTop(visual, portal.Y);
            Panel.SetZIndex(visual, FolderPortalNormalZIndex);
        }

        private void ResetFolderPortalDragState()
        {
            _draggedFolderPortal = null;
            _draggedFolderPortalVisual = null;
            _folderPortalDragCaptureElement = null;
            _folderPortalDragMoved = false;
        }

        private static bool IsFolderPortalButtonSource(DependencyObject? source)
        {
            DependencyObject? current = source;
            while (current != null)
            {
                if (current is ButtonBase)
                {
                    return true;
                }
                current = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
            }
            return false;
        }
    }
}
