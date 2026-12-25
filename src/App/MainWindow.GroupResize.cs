namespace DesktopOrganizer;

public partial class MainWindow
{
    // 缩放期间只改视觉与预览副本，否则其他命令的布局保存可能带走尚未确认的尺寸。
    private sealed record GroupResize(Thumb Thumb, GroupPeekVisualRegistration Card,
        Rect OriginalBounds, double OriginalScroll, GroupInfo Preview);

    private GroupResize? _groupResize;
    private Thumb? _groupResizeThumb => _groupResize?.Thumb;

    private void ResizeThumb_DragStarted(object sender, DragStartedEventArgs e)
    {
        if (_groupResize != null || _isClosing || !_appLayout.IsEditMode || _draggedElement != null ||
            sender is not Thumb { Tag: GroupInfo group } thumb || group.IsCollapsed ||
            !_groupPeekVisuals.TryGetValue(group.Id, out var card) ||
            !ReferenceEquals(card.Group, group) || !ReferenceEquals(VisualTreeHelper.GetParent(thumb), card.Outer))
            return;

        _groupResize = new GroupResize(thumb, card, GetGroupBounds(group), card.ItemsPanel.VerticalOffset,
            new GroupInfo { Width = group.Width, Height = group.Height, IsSizeLocked = true });
    }

    private bool CanApplyGroupResize(GroupResize resize)
    {
        GroupInfo group = resize.Card.Group;
        return !_isClosing && _appLayout.IsEditMode && !group.IsCollapsed && _appLayout.Groups.Contains(group) &&
            _groupPeekVisuals.TryGetValue(group.Id, out var card) && ReferenceEquals(card, resize.Card) &&
            GetGroupBounds(group) == resize.OriginalBounds;
    }

    private void ResizeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_groupResize is not { } resize || !ReferenceEquals(sender, resize.Thumb)) return;
        if (!CanApplyGroupResize(resize))
        {
            CancelGroupResize();
            return;
        }

        Rect workArea = GetMonitorForItemRect(resize.OriginalBounds).WorkArea;
        GroupInfo group = resize.Card.Group;
        GroupInfo preview = resize.Preview;
        double width = Math.Clamp(preview.Width + e.HorizontalChange,
            GroupMinWidth, Math.Max(GroupMinWidth, workArea.Right - group.X));
        double height = Math.Clamp(preview.Height + e.VerticalChange,
            GroupMinHeight, Math.Max(GroupMinHeight, workArea.Bottom - group.Y));
        if (!double.IsFinite(width) || !double.IsFinite(height) ||
            (preview.Width == width && preview.Height == height)) return;
        if (IntersectsFolderPortal(new Rect(group.X, group.Y, width, height)))
        {
            StatusText.Text = "分组不能覆盖只读文件夹入口";
            return;
        }

        preview.Width = width;
        preview.Height = height;
        UpdateGroupResizeVisual(resize.Card, preview);
    }

    private void UpdateGroupResizeVisual(GroupPeekVisualRegistration card, GroupInfo dimensions)
    {
        card.Outer.Width = dimensions.Width;
        card.Outer.Height = dimensions.Height;
        double margins = _appLayout.CompactGroupLayout ? 3 : 4;
        card.ItemsPanel.Width = GetGroupedIconPanelWidth(dimensions);
        card.ItemsPanel.UpdateLayoutMetrics(GetDesiredGroupColumnCount(dimensions),
            GetGroupedIconTileWidth(dimensions) + margins);
    }

    private void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (_groupResize is not { } resize || !ReferenceEquals(sender, resize.Thumb)) return;
        GroupInfo group = resize.Card.Group;
        GroupInfo preview = resize.Preview;
        if (e.Canceled || !CanApplyGroupResize(resize) ||
            (group.Width == preview.Width && group.Height == preview.Height) ||
            IntersectsFolderPortal(new Rect(group.X, group.Y, preview.Width, preview.Height)))
        {
            CancelGroupResize();
            return;
        }

        _groupResize = null;
        group.IsSizeLocked = true;
        group.Width = preview.Width;
        group.Height = preview.Height;
        SetSmartLayoutUndoSnapshot(null);
        RebuildDesktopIconsAndSaveLayout();
    }

    private void CancelGroupResize()
    {
        if (_groupResize is not { } resize) return;
        _groupResize = null;
        GroupInfo group = resize.Card.Group;
        if (_groupPeekVisuals.TryGetValue(group.Id, out var current) && ReferenceEquals(current, resize.Card))
        {
            UpdateGroupResizeVisual(current, group);
            current.ItemsPanel.RestoreScrollAfterResize(resize.OriginalScroll);
        }
        if (resize.Thumb.IsDragging) resize.Thumb.CancelDrag();
    }
}
