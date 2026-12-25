// 自动分类
// 本文件由 v1.12 完整功能重构拆分。
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private void NewGroupButton_Click(object sender, RoutedEventArgs e)
        {
            SimpleInputDialog dialog = CreateInputDialog("请输入分组名称：", "新分组");
            dialog.ConfigureOption("加入其他分类", _appLayout.Groups.Any(IsLightDesktopEntry));
            if (dialog.ShowDialog() != true || string.IsNullOrWhiteSpace(dialog.ResultText))
            {
                return;
            }

            AddManualGroupCore(dialog.ResultText.Trim(), dialog.IsOptionChecked);
        }

        private void AddManualGroup(string name) => AddManualGroupCore(name, false);

        private void AddManualGroupCore(string name, bool joinOtherCategories)
        {
            var group = new GroupInfo
            {
                Name = name,
                IsSizeLocked = false
            };
            AutoFitGroup(group, clampPosition: false);

            Point position = default;
            if (!joinOtherCategories && !TryFindAvailableAutoGroupPosition(group.Width, GetGroupDisplayHeight(group), out position))
            {
                StatusText.Text = "没有足够的空白区域创建分组，请先腾出空间；已有图标位置未改变";
                return;
            }
            _appLayout.IsEditMode = true;
            EditModeToggle.IsChecked = true;
            EditModeToggle.Content = "完成编辑";
            UpdatePushReflowAvailability();

            if (joinOtherCategories)
            {
                _appLayout.Groups.Add(group);
                SetOtherCategoryMembership(group, true);
                return;
            }


            group.X = position.X;
            group.Y = position.Y;
            ClampGroupToCanvas(group);
            _appLayout.Groups.Add(group);
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIconsAndSaveLayout();
        }

        // ==================== 自动识别分类 ====================

        private void AutoClassifyNewItemsToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_isSafeModeActive)
            {
                AutoClassifyNewItemsToggle.IsChecked = _appLayout.AutoClassifyNewItems;
                StatusText.Text = "安全模式下新项目自动归类已暂停，原设置保持不变";
                return;
            }

            _appLayout.AutoClassifyNewItems = AutoClassifyNewItemsToggle.IsChecked == true;
            if (!_appLayout.AutoClassifyNewItems) _deferredNewItems.Clear();
            SaveLayout();
            StatusText.Text = _appLayout.AutoClassifyNewItems
                ? "新项目自动归类已开启：仅处理之后出现在桌面上的新项目"
                : "新项目自动归类已关闭";
        }

        private void ClearAutoClassificationAfterConfirmation(
            IReadOnlyCollection<GroupInfo> autoGroups)
        {
            if (!CanClearAutoClassification()) return;
            if (!autoGroups.SequenceEqual(_appLayout.Groups.Where(group => group.IsAutoCategory)))
            {
                StatusText.Text = "分类已变化，保留当前布局，请重新确认";
                return;
            }
            var existing = new Dictionary<string, string>(_desktopItems, StringComparer.OrdinalIgnoreCase);
            var manualGroupedNames = new HashSet<string>(
                _appLayout.Groups
                    .Where(group => !group.IsAutoCategory)
                    .SelectMany(group => group.ItemNames),
                StringComparer.OrdinalIgnoreCase);

            var preferredPositions = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
            foreach (GroupInfo group in autoGroups)
            {
                for (int i = 0; i < group.ItemNames.Count; i++)
                {
                    string name = group.ItemNames[i];
                    if (_appLayout.AutoClassificationOriginalPositions.TryGetValue(name, out IconPosition? saved) &&
                        saved != null)
                    {
                        preferredPositions[name] = ClonePosition(saved);
                    }
                    else
                    {
                        preferredPositions[name] = new IconPosition
                        {
                            X = group.X + (i % 3) * IconCellWidth,
                            Y = group.Y + 36 + (i / 3) * IconCellHeight
                        };
                    }
                }
            }

            var restoreRequests = new List<(string Name, IconPosition Requested)>();
            foreach ((string name, IconPosition requested) in preferredPositions
                         .OrderBy(pair => SafeCanvasCoordinate(pair.Value.Y))
                         .ThenBy(pair => SafeCanvasCoordinate(pair.Value.X))
                         .ThenBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!existing.ContainsKey(name) || manualGroupedNames.Contains(name))
                {
                    continue;
                }

                restoreRequests.Add((name, ClonePosition(requested)));
            }

            var restoringNames = new HashSet<string>(
                restoreRequests.Select(request => request.Name),
                StringComparer.OrdinalIgnoreCase);
            var ignoredGroupIds = new HashSet<string>(
                autoGroups.Select(group => group.Id),
                StringComparer.OrdinalIgnoreCase);
            Dictionary<string, IconPosition>? plan;
            if (restoreRequests.Count == 0)
            {
                plan = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
            }
            else if (_appLayout.SnapToGrid)
            {
                List<(string Name, IconPosition Requested)> alignedRequests = restoreRequests
                    .Select(request =>
                    {
                        IconPosition requested = ClonePosition(request.Requested);
                        ClampIconPosition(requested);
                        return (request.Name, requested);
                    })
                    .ToList();
                plan = TryPlanAlignedIconPositions(
                    alignedRequests,
                    GetOccupiedFreeGridCells(restoringNames),
                    ignoredGroupIds);
            }
            else
            {
                plan = TryPlanFreeIconPositions(
                    restoreRequests,
                    restoringNames,
                    ignoredGroupIds: ignoredGroupIds);
            }

            if (plan == null || plan.Count != restoreRequests.Count)
            {
                StatusText.Text = _appLayout.SnapToGrid
                    ? "没有足够的可用网格，自动分类保持不变"
                    : "没有足够的可用位置，自动分类保持不变";
                return;
            }

            CommitClearAutoClassification(autoGroups, plan);
        }

        private void CommitClearAutoClassification(
            IReadOnlyCollection<GroupInfo> autoGroups,
            IReadOnlyDictionary<string, IconPosition> restoredPositions)
        {
            string? workspaceId = _appLayout.ActiveWorkspaceId;
            foreach (var group in autoGroups)
                _canceledAutoCategoryGroupIds.Add(FileMoveUndoLayout.CancellationKey(workspaceId, group.Id));
            foreach (var move in _fileMoveHistory.Candidates)
            {
                if (move.LayoutSnapshot != null &&
                    FileMoveUndoLayout.PlacementFor(move.LayoutSnapshot, workspaceId) is
                        { SourceGroup.IsAutoCategory: true, SourceGroupId: { } id })
                    _canceledAutoCategoryGroupIds.Add(FileMoveUndoLayout.CancellationKey(workspaceId, id));
            }
            _appLayout.Groups.RemoveAll(group => group.IsAutoCategory);
            foreach ((string name, IconPosition position) in restoredPositions)
            {
                _appLayout.FreeIcons[name] = position;
            }

            _appLayout.AutoClassificationOriginalPositions.Clear();
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIconsAndSaveLayout();
            StatusText.Text = $"已取消自动分类，恢复 {restoredPositions.Count} 个自由图标";
        }

        private Dictionary<DesktopCategoryDefinition, List<string>> BuildAutoClassificationPlan(
            Dictionary<string, string> existing,
            IEnumerable<string> names,
            IReadOnlyDictionary<string, DesktopCategoryDefinition>? categoryLookup = null)
        {
            var plan = new Dictionary<DesktopCategoryDefinition, List<string>>();
            foreach (string name in names)
            {
                if (!existing.TryGetValue(name, out string? fullPath))
                {
                    continue;
                }

                DesktopCategoryDefinition category =
                    categoryLookup != null &&
                    categoryLookup.TryGetValue(name, out DesktopCategoryDefinition? cachedCategory) &&
                    cachedCategory != null
                        ? cachedCategory
                        : DesktopCategoryClassifier.Classify(fullPath);
                if (!plan.TryGetValue(category, out List<string>? categoryItems))
                {
                    categoryItems = new List<string>();
                    plan[category] = categoryItems;
                }

                categoryItems.Add(name);
            }

            foreach (List<string> categoryItems in plan.Values)
            {
                categoryItems.Sort(StringComparer.CurrentCultureIgnoreCase);
            }

            return plan;
        }

        private void ApplyAutoClassification(
            Dictionary<DesktopCategoryDefinition, List<string>> plan,
            Dictionary<string, string> existing)
        {
            WorkspaceLayoutState groupStateBefore = WorkspaceLayoutManager.Capture(_appLayout);
            List<GroupInfo> previousGroups = _appLayout.Groups
                .Where(group => group.IsAutoCategory && !string.IsNullOrWhiteSpace(group.AutoCategoryKey))
                .ToList();
            var previousAutoGroups = previousGroups
                .GroupBy(group => group.AutoCategoryKey!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
            var manualAssignmentsByCategory = previousGroups
                .GroupBy(group => group.AutoCategoryKey!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    grouping => grouping.Key,
                    grouping => grouping
                        .SelectMany(group => group.ItemNames.Where(name =>
                            group.ManuallyAssignedItemNames.Contains(
                                name,
                                StringComparer.OrdinalIgnoreCase)))
                        .Where(existing.ContainsKey)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    StringComparer.OrdinalIgnoreCase);

            var candidateNames = new HashSet<string>(
                plan.SelectMany(pair => pair.Value),
                StringComparer.OrdinalIgnoreCase);

            foreach (string name in candidateNames)
            {
                if (_appLayout.FreeIcons.TryGetValue(name, out IconPosition? current) &&
                    current != null &&
                    !_appLayout.AutoClassificationOriginalPositions.ContainsKey(name))
                {
                    _appLayout.AutoClassificationOriginalPositions[name] = ClonePosition(current);
                }
            }

            _appLayout.Groups.RemoveAll(group => group.IsAutoCategory);
            foreach (string name in candidateNames)
            {
                _appLayout.FreeIcons.Remove(name);
            }

            var rebuiltCategoryKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach ((DesktopCategoryDefinition category, List<string> names) in plan
                         .OrderBy(pair => pair.Key.Order))
            {
                previousAutoGroups.TryGetValue(category.Key, out GroupInfo? previous);
                List<string> manualAssignments = manualAssignmentsByCategory.TryGetValue(
                    category.Key,
                    out List<string>? preservedManualAssignments)
                    ? preservedManualAssignments
                    : new List<string>();
                List<string> plannedNames = names
                    .Where(existing.ContainsKey)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (plannedNames.Count == 0 && manualAssignments.Count == 0)
                {
                    continue;
                }

                GroupInfo group;
                if (previous != null)
                {
                    var retainedNames = new HashSet<string>(
                        plannedNames.Concat(manualAssignments),
                        StringComparer.OrdinalIgnoreCase);
                    List<string> combinedNames = previous.SortMode == GroupSortMode.Custom
                        ? previous.ItemNames
                            .Where(retainedNames.Contains)
                            .Distinct(StringComparer.OrdinalIgnoreCase)
                            .ToList()
                        : retainedNames
                            .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                            .ToList();
                    foreach (string name in manualAssignments.Concat(plannedNames))
                    {
                        if (!combinedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                        {
                            combinedNames.Add(name);
                        }
                    }

                    group = new GroupInfo
                    {
                        Id = previous.Id,
                        Name = string.IsNullOrWhiteSpace(previous.Name) ? category.DisplayName : previous.Name,
                        X = previous.X,
                        Y = previous.Y,
                        Width = previous.Width,
                        Height = previous.Height,
                        IsCollapsed = previous.IsCollapsed,
                        IsSizeLocked = previous.IsSizeLocked,
                        UseUniformTrackWidth = previous.UseUniformTrackWidth,
                        DesktopRole = previous.DesktopRole,
                        SortMode = previous.SortMode,
                        IsAutoCategory = true,
                        AutoCategoryKey = category.Key,
                        ItemNames = combinedNames,
                        ManuallyAssignedItemNames = manualAssignments
                    };
                    ClampGroupToCanvas(group);
                }
                else
                {
                    group = CreateAutoCategoryGroup(category, plannedNames);
                }

                UpdateAutoCategoryGroupSize(group);
                _appLayout.Groups.Add(group);
                rebuiltCategoryKeys.Add(category.Key);
            }

            foreach ((string categoryKey, GroupInfo previous) in previousAutoGroups)
            {
                if (rebuiltCategoryKeys.Contains(categoryKey) ||
                    !manualAssignmentsByCategory.TryGetValue(
                        categoryKey,
                        out List<string>? manualAssignments) ||
                    manualAssignments.Count == 0)
                {
                    continue;
                }

                var manualSet = new HashSet<string>(
                    manualAssignments,
                    StringComparer.OrdinalIgnoreCase);
                previous.ItemNames = previous.ItemNames
                    .Where(manualSet.Contains)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (string name in manualAssignments)
                {
                    if (!previous.ItemNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                    {
                        previous.ItemNames.Add(name);
                    }
                }
                previous.ManuallyAssignedItemNames = manualAssignments;
                UpdateAutoCategoryGroupSize(previous);
                _appLayout.Groups.Add(previous);
            }

            RebuildDesktopIconsAndSaveLayout();
            if (_lastSmartLayoutSnapshot != null &&
                HasGroupStateChanged(groupStateBefore, _appLayout.Groups))
            {
                SetSmartLayoutUndoSnapshot(null);
            }
            StatusText.Text = $"已自动分类 {candidateNames.Count} 个项目，共 {plan.Count} 类；真实文件未移动";
        }

        private bool ReconcileAutoCategoryMembership(
            Dictionary<string, string> existing,
            IReadOnlyDictionary<string, DesktopCategoryDefinition> categories,
            IReadOnlySet<string> reliableCategoryNames)
        {
            IReadOnlyList<AutoCategoryMembershipMove> moves =
                AutoCategoryMembershipPlanner.Plan(
                    _appLayout.Groups,
                    categories,
                    reliableCategoryNames,
                    paused: _isSafeModeActive);
            if (moves.Count == 0)
            {
                return false;
            }

            AutoCategoryMembershipUpdateResult update = AutoCategoryMembershipPlanner.Apply(
                _appLayout.Groups,
                moves,
                existing.ContainsKey,
                category => CreateAutoCategoryGroup(category, Array.Empty<string>()));
            foreach (GroupInfo group in update.AffectedGroups)
            {
                UpdateAutoCategoryGroupSize(group);
            }

            return update.Changed;
        }

        private GroupInfo CreateAutoCategoryGroup(
            DesktopCategoryDefinition category,
            IEnumerable<string> itemNames)
        {
            var group = new GroupInfo
            {
                Name = category.DisplayName,
                Width = 280,
                Height = 200,
                IsAutoCategory = true,
                AutoCategoryKey = category.Key,
                SortMode = GroupSortMode.Name,
                ItemNames = itemNames
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList()
            };

            // 自动分类数量较多时默认收起，避免首次分类后立即铺满整个桌面。
            group.IsCollapsed = group.ItemNames.Count > 4;
            UpdateAutoCategoryGroupSize(group);
            Point position = FindAvailableAutoGroupPosition(group.Width, GetGroupDisplayHeight(group));
            group.X = position.X;
            group.Y = position.Y;
            ClampGroupToCanvas(group);
            return group;
        }

        private void UpdateAutoCategoryGroupSize(GroupInfo group)
        {
            if (!group.IsSizeLocked)
            {
                AutoFitGroup(group);
            }
            else
            {
                ClampGroupToCanvas(group);
            }
        }

        private List<Rect> GetGroupPlacementObstacles(GroupInfo? excluded = null)
        {
            var obstacles = _appLayout.Groups.Where(group => !ReferenceEquals(group, excluded)).Select(GetGroupBounds).ToList();
            obstacles.AddRange(_appLayout.FolderPortals.Select(portal =>
                new Rect(portal.X, portal.Y, portal.Width, portal.Height)));
            Rect? recycle = GetRecycleBinWidgetObstacle();
            if (recycle.HasValue) obstacles.Add(recycle.Value);
            if (TryGetElementBoundsOnCanvas(ControlPanel, out Rect panel)) obstacles.Add(panel);

            var groupedNames = _appLayout.Groups.SelectMany(group => group.ItemNames)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            // The complete 90-DIP tile includes the two-line label, padding and margin.
            // Live visuals also cover transient icons that have not acquired saved coordinates.
            foreach (string name in _desktopItems.Keys.Concat(_freeIconVisuals.Keys)
                         .Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !groupedNames.Contains(name)))
            {
                if (_freeIconVisuals.TryGetValue(name, out FrameworkElement? visual) &&
                    TryGetElementBoundsOnCanvas(visual, out Rect bounds))
                {
                    bounds.Inflate(visual.Margin.Left, visual.Margin.Top);
                    obstacles.Add(bounds);
                }
                else if (_appLayout.FreeIcons.TryGetValue(name, out IconPosition? saved))
                {
                    obstacles.Add(new Rect(saved.X, saved.Y, IconCellWidth, IconCellHeight));
                }
            }

            return obstacles;
        }

        private bool TryFindAvailableAutoGroupPosition(double width, double height, out Point position)
        {
            const double margin = 14;
            const double step = 36;
            var obstacles = GetGroupPlacementObstacles();

            bool Fits(double x, double y, Rect area, IReadOnlyList<Rect> regionObstacles)
            {
                var actual = new Rect(x, y, width, height);
                if (!area.Contains(actual)) return false;
                actual.Inflate(margin, margin);
                return !regionObstacles.Any(actual.IntersectsWith);
            }
            foreach (DesktopMonitorRegion monitor in _desktopGeometry.Monitors.OrderByDescending(item => item.IsPrimary))
            {
                Rect area = monitor.WorkArea;
                Rect extendedArea = area;
                extendedArea.Inflate(margin, margin);
                Rect[] regionObstacles = obstacles.Where(extendedArea.IntersectsWith).ToArray();
                double startX = area.Left + 20;
                double startY = area.Top + (monitor.IsPrimary ? 112 : 20);
                for (double y = startY; y + height <= area.Bottom; y += step)
                    for (double x = startX; x + width <= area.Right; x += step)
                        if (Fits(x, y, area, regionObstacles)) { position = new Point(x, y); return true; }

                // A fixed-step grid can skip an available gap near an obstacle or monitor edge.
                double[] xs = regionObstacles.Select(obstacle => obstacle.Right + margin + 0.01)
                    .Concat(regionObstacles.Select(obstacle => obstacle.Left - width - margin - 0.01))
                    .Concat(new[] { area.Left, startX, area.Right - width }).Where(x => x >= area.Left && x + width <= area.Right).Distinct().Order().ToArray();
                double[] ys = regionObstacles.Select(obstacle => obstacle.Bottom + margin + 0.01)
                    .Concat(regionObstacles.Select(obstacle => obstacle.Top - height - margin - 0.01))
                    .Concat(new[] { area.Top, startY, area.Bottom - height }).Where(y => y >= area.Top && y + height <= area.Bottom).Distinct().Order().ToArray();
                foreach (double y in ys)
                    foreach (double x in xs)
                        if (Fits(x, y, area, regionObstacles)) { position = new Point(x, y); return true; }
            }
            position = default;
            return false;
        }

        private Point FindAvailableAutoGroupPosition(double width, double height)
        {
            if (TryFindAvailableAutoGroupPosition(width, height, out Point available)) return available;
            // Preserve the legacy fallback for automatic classification; manual creation fails safely.
            int index = _appLayout.Groups.Count(group => group.IsAutoCategory);
            Rect primary = GetPrimaryWorkArea();
            Point fallback = new(primary.Left + 20 + (index % 8) * 24,
                primary.Top + 112 + (index % 8) * 24);
            return ClampRectToUsableDesktop(fallback.X, fallback.Y, width, height);
        }


        private void UpdateAutoClassificationControls()
        {
            AutoClassifyNewItemsToggle.IsChecked = _appLayout.AutoClassifyNewItems;
            AutoClassifyNewItemsToggle.IsEnabled = !_isSafeModeActive;
            AutoClassifyNewItemsToggle.ToolTip = _isSafeModeActive
                ? "安全模式下已暂停；退出后恢复原设置"
                : "之后出现的新桌面项目自动进入对应分类";
            bool hasAutoGroups = _appLayout.Groups.Any(group => group.IsAutoCategory);
            AutoClassifyButton.IsEnabled = !_autoClassifyInProgress && !_isClosing;
            ClearAutoClassificationButton.IsEnabled =
                _desktopSnapshotInitialized && hasAutoGroups && !HasPendingFileOperations && !_autoClassifyInProgress;
            ClearAutoClassificationButton.ToolTip = !_desktopSnapshotInitialized
                ? "桌面尚未完整读取，暂时保留分类与原位置"
                : !hasAutoGroups
                ? "当前没有自动分类分组"
                : HasPendingFileOperations
                    ? "后台真实文件任务完成后才能取消分类"
                    : "解散全部自动分类并尽量恢复分类前的图标位置；手工分组不受影响";
        }

    }
}
