namespace DesktopOrganizer;

public partial class MainWindow
{
    // 分组 ID 会随工作区复制。还原前同时核对所属工作区和排列后的几何状态。
    private sealed record SmartLayoutUndoContext(string? WorkspaceId,
        Dictionary<string, GroupLayoutSnapshot> Applied, HashSet<Rect> ExistingObstacles);

    private SmartLayoutUndoContext? _smartLayoutUndoContext;

    private bool CanExecuteSmartLayoutCommand()
    {
        if (_isClosing) return false;
        if (HasPendingFileOperations)
            StatusText.Text = "真实文件任务正在进行，请完成后再调整布局";
        else if (_autoClassifyInProgress)
            StatusText.Text = "正在自动分类，请完成后再调整布局";
        else if (IsUserInteractionActive())
            StatusText.Text = "请先结束拖动，再调整布局";
        else return true;
        return false;
    }

    private void UpdateSmartLayoutUndoButton()
    {
        bool available = !HasPendingFileOperations && !_isClosing;
        SmartArrangeGroupsButton.IsEnabled = available;
        AutoFitAllGroupsButton.IsEnabled = available;
        UndoSmartLayoutButton.IsEnabled = available && _lastSmartLayoutSnapshot != null;
    }

    private void SetSmartLayoutUndoSnapshot(Dictionary<string, GroupLayoutSnapshot>? snapshot)
    {
        _lastSmartLayoutSnapshot = snapshot;
        _smartLayoutUndoContext = snapshot == null ? null : new SmartLayoutUndoContext(
            _appLayout.ActiveWorkspaceId, CaptureGroupLayoutSnapshot(), GetUndoObstacles().ToHashSet());
        UpdateSmartLayoutUndoButton();
    }

    private static GroupLayoutSnapshot CaptureGroupGeometry(GroupInfo group) => new(
        group.X, group.Y, group.Width, group.Height, group.IsCollapsed,
        group.IsSizeLocked, group.UseUniformTrackWidth, group.DesktopRole);

    private Dictionary<string, GroupLayoutSnapshot> CaptureGroupLayoutSnapshot() =>
        _appLayout.Groups.ToDictionary(group => group.Id, CaptureGroupGeometry, StringComparer.OrdinalIgnoreCase);

    private bool GroupLayoutMatches(IReadOnlyDictionary<string, GroupLayoutSnapshot> expected) =>
        _appLayout.Groups.Count == expected.Count && _appLayout.Groups.All(group =>
            expected.TryGetValue(group.Id, out var snapshot) && snapshot == CaptureGroupGeometry(group));

    private void RestoreGroupLayoutSnapshot(IReadOnlyDictionary<string, GroupLayoutSnapshot> layoutSnapshot)
    {
        foreach (GroupInfo group in _appLayout.Groups)
        {
            if (!layoutSnapshot.TryGetValue(group.Id, out var snapshot)) continue;
            group.X = snapshot.X;
            group.Y = snapshot.Y;
            group.Width = snapshot.Width;
            group.Height = snapshot.Height;
            group.IsCollapsed = snapshot.IsCollapsed;
            group.IsSizeLocked = snapshot.IsSizeLocked;
            group.UseUniformTrackWidth = snapshot.UseUniformTrackWidth;
            group.DesktopRole = snapshot.DesktopRole;
            ClampGroupToCanvas(group);
        }
    }

    private IEnumerable<Rect> GetUndoObstacles() =>
        GetSmartLayoutObstacles().Concat(_appLayout.FreeIcons.Values.Select(position =>
            new Rect(position.X, position.Y, IconCellWidth, IconCellHeight)));

    private bool CanRestoreGroupLayout(SmartLayoutUndoContext context,
        IReadOnlyDictionary<string, GroupLayoutSnapshot> previous)
    {
        if (!string.Equals(context.WorkspaceId, _appLayout.ActiveWorkspaceId, StringComparison.OrdinalIgnoreCase) ||
            !GroupLayoutMatches(context.Applied)) return false;

        // 只拦截新增占位。原来就存在的重叠不应妨碍用户回到原来的布局。
        foreach (Rect obstacle in GetUndoObstacles())
        {
            if (context.ExistingObstacles.Contains(obstacle)) continue;
            foreach (var (id, group) in previous)
            {
                if (context.Applied[id] == group) continue;
                bool entry = group.DesktopRole == DesktopZoneRole.Other && !group.IsSizeLocked;
                var bounds = new Rect(group.X, group.Y,
                    entry ? LightDesktopLayoutPolicy.EntryWidth : group.Width,
                    entry || group.IsCollapsed ? GroupHeaderHeight : Math.Max(GroupMinHeight, group.Height));
                if (bounds.IntersectsWith(obstacle)) return false;
            }
        }
        return true;
    }

    private void UndoSmartLayoutButton_Click(object sender, RoutedEventArgs e)
    {
        if (!CanExecuteSmartLayoutCommand()) return;
        var previous = _lastSmartLayoutSnapshot;
        if (previous == null || _smartLayoutUndoContext == null ||
            !CanRestoreGroupLayout(_smartLayoutUndoContext, previous))
        {
            SetSmartLayoutUndoSnapshot(null);
            StatusText.Text = previous == null ? "没有可撤销的智能布局" : "工作区或布局已变化，已保留当前布局";
            return;
        }

        RestoreGroupLayoutSnapshot(previous);
        SetSmartLayoutUndoSnapshot(null);
        RebuildDesktopIconsAndSaveLayout();
        StatusText.Text = "已恢复智能布局前的位置和尺寸";
    }
}
