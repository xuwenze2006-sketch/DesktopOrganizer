// 分组折叠与智能布局
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private double GetGroupDisplayHeight(GroupInfo group)
        {
            return group.IsCollapsed || IsLightDesktopEntry(group) ? GroupHeaderHeight : Math.Max(GroupMinHeight, group.Height);
        }

        private Rect GetGroupBounds(GroupInfo group)
        {
            return new Rect(group.X, group.Y, GetGroupDisplayWidth(group), GetGroupDisplayHeight(group));
        }

        private void ToggleGroupCollapsed(GroupInfo group)
        {
            if (IsLightDesktopEntry(group))
            {
                ToggleLightDesktopDrawer(group);
                return;
            }
            if (group.IsCollapsed)
            {
                if (!TryExpandGroupWithoutOverlap(group))
                {
                    ReportGroupExpansionNoSpace(group.Name);
                    return;
                }
            }
            else group.IsCollapsed = true;
            ClampGroupToCanvas(group);
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIconsAndSaveLayout();
            StatusText.Text = group.IsCollapsed
                ? $"已收起“{group.Name}”"
                : $"已展开“{group.Name}”";
        }

        internal static bool ShouldCollapseAllGroups(IEnumerable<GroupInfo> groups) =>
            groups.Any(group => !group.IsCollapsed);

        internal static string GetToggleAllGroupsMenuHeader(bool collapse) =>
            collapse ? "收起全部分组" : "展开全部分组";

        private string GetVisibleGroupsToggleHeader()
        {
            bool collapse = ShouldCollapseAllGroups(_appLayout.Groups.Where(group => !IsLightDesktopEntry(group)));
            return _appLayout.Groups.Any(IsLightDesktopEntry)
                ? collapse ? "收起主要分组" : "展开主要分组"
                : GetToggleAllGroupsMenuHeader(collapse);
        }

        private void CollapseGroupsButton_Click(object sender, RoutedEventArgs e) =>
            ToggleAllGroupsCollapsed();

        private void ToggleAllGroupsCollapsed()
        {
            if (!_appLayout.Groups.Any(group => !IsLightDesktopEntry(group)))
            {
                StatusText.Text = "当前分类均为紧凑入口，点击各入口可查看内容";
                return;
            }

            StopGroupPeek();
            bool collapse = ShouldCollapseAllGroups(_appLayout.Groups.Where(group => !IsLightDesktopEntry(group)));
            int skipped = 0;
            bool layoutChanged = false;
            foreach (GroupInfo group in _appLayout.Groups)
            {
                double originalX = group.X;
                double originalY = group.Y;
                double originalWidth = group.Width;
                double originalHeight = group.Height;
                bool wasCollapsed = group.IsCollapsed;
                if (collapse || IsLightDesktopEntry(group)) group.IsCollapsed = true;
                else if (!TryExpandGroupWithoutOverlap(group)) { skipped++; continue; }
                ClampGroupToCanvas(group);
                layoutChanged |= group.X != originalX || group.Y != originalY ||
                                 group.Width != originalWidth || group.Height != originalHeight ||
                                 group.IsCollapsed != wasCollapsed;
            }

            if (layoutChanged)
            {
                SetSmartLayoutUndoSnapshot(null);
                RebuildDesktopIconsAndSaveLayout();
            }
            StatusText.Text = _appLayout.Groups.Any(IsLightDesktopEntry)
                ? collapse ? "已收起主要分组；其他分类入口仍保留" : "已展开主要分组；其他分类可点击入口查看"
                : collapse ? "已收起全部分组" : "已展开全部分组";
            if (skipped > 0) ReportGroupExpansionFailure($"已展开可用分组；{skipped} 个分组空间不足，保持收起");
        }

        private void UpdateCollapseGroupsButton()
        {
            bool hasGroups = _appLayout.Groups.Any(group => !IsLightDesktopEntry(group));
            CollapseGroupsButton.IsEnabled = hasGroups;
            CollapseGroupsButton.Content = GetVisibleGroupsToggleHeader();
        }

        private void SmartArrangeGroupsButton_Click(object sender, RoutedEventArgs e) =>
            ApplySmartLayout(fitAll: false);

        private void AutoFitAllGroupsButton_Click(object sender, RoutedEventArgs e) =>
            ApplySmartLayout(fitAll: true);

        private void ApplySmartLayout(bool fitAll)
        {
            if (!CanExecuteSmartLayoutCommand()) return;
            if (_appLayout.Groups.Count == 0)
            {
                StatusText.Text = "当前没有可排列的分组";
                return;
            }

            var before = CaptureGroupLayoutSnapshot();
            if (fitAll)
            {
                foreach (GroupInfo group in _appLayout.Groups) group.IsSizeLocked = false;
            }

            if (!ArrangeGroupsSmartly())
            {
                RestoreGroupLayoutSnapshot(before);
                StatusText.Text = "可用桌面空间不足，布局保持不变";
                return;
            }

            if (GroupLayoutMatches(before))
            {
                StatusText.Text = "分组布局没有变化";
                return;
            }

            SetSmartLayoutUndoSnapshot(before);
            RebuildDesktopIconsAndSaveLayout();
            string workspaceNote = _lastSmartLayoutPreservedWorkspace
                ? "，已保留主屏底部约三分之一临时区域"
                : _appLayout.ReserveTemporaryWorkspace
                    ? "，因空间不足已使用完整工作区"
                    : string.Empty;
            string result = fitAll ? $"已适应并排列 {_appLayout.Groups.Count} 个分类框" : "智能布局完成";
            string undo = _lastSmartLayoutSnapshot != null ? "，可点击“撤销布局”恢复" : string.Empty;
            StatusText.Text = result + workspaceNote + undo;
        }

        /// <summary>
        /// 使用最多三轨的响应式瀑布流排列分类框。展开分类优先占用顶部位置，
        /// 保持各分类当前展开/收起状态；保留区放不下时再使用完整桌面高度。
        /// </summary>
        private bool ArrangeGroupsSmartly()
        {
            const double margin = 16;
            const double gap = 12;

            StopGroupPeek();
            if (TryArrangeLightDesktop())
            {
                return true;
            }

            foreach (GroupInfo group in _appLayout.Groups.Where(group => !group.IsSizeLocked))
            {
                group.UseUniformTrackWidth = true;
                AutoFitGroup(group, clampPosition: false);
            }

            List<Rect> fullWorkspaces = GetSmartLayoutWorkspaces(
                reserveTemporaryWorkspace: false,
                margin);
            List<Rect> reservedWorkspaces = GetSmartLayoutWorkspaces(
                _appLayout.ReserveTemporaryWorkspace,
                margin);
            double maximumWorkspaceWidth = fullWorkspaces.Max(workspace => workspace.Width);

            foreach (GroupInfo group in _appLayout.Groups)
            {
                double maximumWidth = group.IsSizeLocked
                    ? maximumWorkspaceWidth
                    : Math.Min(GroupMaxAutoWidth, maximumWorkspaceWidth);
                group.Width = Math.Clamp(
                    group.Width,
                    GroupMinWidth,
                    Math.Max(GroupMinWidth, maximumWidth));
            }

            List<GroupInfo> ordered = SmartLayoutGroupOrderingPolicy.Order(
                _appLayout.Groups,
                group => group.Width * GetGroupDisplayHeight(group));

            bool placed = TryPackGroupLayout(ordered, reservedWorkspaces, gap);
            bool reservedPlacementSucceeded = placed && _appLayout.ReserveTemporaryWorkspace;

            if (!placed && _appLayout.ReserveTemporaryWorkspace)
            {
                placed = TryPackGroupLayout(ordered, fullWorkspaces, gap);
            }

            if (!placed)
            {
                placed = TryPackGroupLayout(ordered, fullWorkspaces, gap,
                    trackWidth: GroupMinWidth, maximumColumns: int.MaxValue);
            }

            if (!placed)
            {
                _lastSmartLayoutPreservedWorkspace = false;
                return false;
            }

            foreach (GroupInfo group in ordered)
            {
                ClampGroupToCanvas(group);
            }

            _lastSmartLayoutPreservedWorkspace = reservedPlacementSucceeded;
            return true;
        }

        private List<Rect> GetSmartLayoutWorkspaces(
            bool reserveTemporaryWorkspace,
            double margin)
        {
            var workspaces = new List<Rect>();
            foreach (DesktopMonitorRegion monitor in _desktopGeometry.Monitors
                         .OrderByDescending(item => item.IsPrimary)
                         .ThenBy(item => item.WorkArea.Left)
                         .ThenBy(item => item.WorkArea.Top))
            {
                Rect? workspace = SmartLayoutWorkspacePolicy.TryCreateWorkspace(
                    monitor.WorkArea,
                    monitor.IsPrimary,
                    reserveTemporaryWorkspace,
                    margin,
                    GroupMinWidth,
                    GroupHeaderHeight);
                if (workspace.HasValue)
                {
                    workspaces.Add(workspace.Value);
                }
            }

            if (workspaces.Count == 0)
            {
                Rect primary = GetPrimaryWorkArea();
                workspaces.Add(new Rect(
                    primary.Left,
                    primary.Top,
                    Math.Max(GroupMinWidth, primary.Width),
                    Math.Max(GroupHeaderHeight, primary.Height)));
            }

            return workspaces;
        }

        private bool TryPackGroupLayout(
            IReadOnlyList<GroupInfo> groups,
            IReadOnlyList<Rect> workspaces,
            double gap,
            double trackWidth = GroupUniformTrackWidth,
            int maximumColumns = 3)
        {
            List<Rect> obstacles = GetSmartLayoutObstacles();

            List<CompactGroupGridItem> items = groups
                .Select(group => new CompactGroupGridItem(
                    group.Id,
                    group.Width,
                    GetGroupDisplayHeight(group)))
                .ToList();
            Dictionary<string, Point>? placements = CompactGroupGridPlanner.TryPlan(
                items,
                workspaces,
                obstacles,
                trackWidth,
                gap,
                maximumColumns,
                preserveInputVerticalOrder: true);
            if (placements == null)
            {
                return false;
            }

            foreach (GroupInfo group in groups)
            {
                Point position = placements[group.Id];
                group.X = position.X;
                group.Y = position.Y;
            }
            return true;
        }

        private List<Rect> GetSmartLayoutObstacles()
        {
            return SmartLayoutObstaclePolicy.Create(
                GetFolderPortalObstacles(),
                GetRecycleBinWidgetObstacle());
        }

    }
}
