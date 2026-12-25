namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private async void AutoClassifyButton_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            await AutoClassifyDesktopAsync();
        }

        private async Task AutoClassifyDesktopAsync(Func<string, MessageBoxResult>? confirm = null)
        {
            RecoverStaleInteractionState();
            if (HasPendingFileOperations)
            {
                StatusText.Text = "请在后台文件任务完成后再预览分类";
                return;
            }
            if (_autoClassifyInProgress)
            {
                StatusText.Text = "正在识别分类，请稍候";
                return;
            }

            if (_isClosing) return;
            if (IsUserInteractionActive())
            {
                StatusText.Text = "请先结束当前拖动，再执行自动分类";
                return;
            }

            _autoClassifyInProgress = true;
            UpdateAutoClassificationControls();
            StatusText.Text = "正在后台识别桌面项目…";
            try
            {
                DesktopScanSnapshot snapshot = await Task.Run(
                    () => DesktopScanSnapshot.Read(_desktopPathResolver, _lifetimeCts.Token),
                    _lifetimeCts.Token);

                if (!ValidateDesktopSnapshot(snapshot, DesktopSnapshotUse.ClassificationPreview))
                {
                    return;
                }

                // 普通刷新还要迁移改名、复核撤销、清理同名替换的标签并运行规则。
                // 预览不能直接把新列表写进尚未完成这些步骤的旧布局。
                if (!MatchesAcceptedDesktop(snapshot) || _desktopScanUnavailable || _retryDesktopAutomation)
                {
                    await RefreshDesktopSnapshotAsync(false, null);
                    if (_isClosing || _desktopScanUnavailable) return;
                    if (!MatchesAcceptedDesktop(snapshot) || _retryDesktopAutomation)
                    {
                        StatusText.Text = "桌面仍在更新，请稍后重新预览分类";
                        return;
                    }
                }
                if (!CanContinueClassification()) return;
                Dictionary<DesktopCategoryDefinition, List<string>> plan = BuildAutoClassificationPreviewPlan(snapshot);
                int candidateCount = plan.Values.Sum(names => names.Count);
                if (candidateCount == 0)
                {
                    StatusText.Text = "没有可自动分类的项目；手工分组中的项目不会被改动";
                    return;
                }

                var preview = new StringBuilder();
                preview.AppendLine($"识别到 {candidateCount} 个可分类项目：");
                preview.AppendLine();
                foreach ((DesktopCategoryDefinition category, List<string> names) in plan
                             .OrderBy(pair => pair.Key.Order))
                {
                    preview.AppendLine($"• {category.DisplayName}：{names.Count} 项");
                }

                preview.AppendLine();
                preview.AppendLine("只会创建虚拟分组和改变图标布局，不会移动、重命名或删除真实文件。");
                preview.AppendLine("现有手工分组保持不变。是否应用？");

                var review = CaptureClassificationReview(plan.Values.SelectMany(items => items));
                MessageBoxResult result = confirm?.Invoke(preview.ToString()) ?? MessageBox.Show(
                    preview.ToString(),
                    "自动识别分类预览",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result != MessageBoxResult.Yes)
                {
                    StatusText.Text = "已取消自动分类";
                    return;
                }

                if (!CanContinueClassification()) return;
                DesktopScanSnapshot verifiedSnapshot = await Task.Run(
                    () => DesktopScanSnapshot.Read(_desktopPathResolver, _lifetimeCts.Token),
                    _lifetimeCts.Token);
                if (!ValidateDesktopSnapshot(verifiedSnapshot, DesktopSnapshotUse.ClassificationConfirmation))
                {
                    return;
                }

                if (!CanContinueClassification()) return;
                if (snapshot.Paths.Revision != verifiedSnapshot.Paths.Revision ||
                    !MatchesAcceptedDesktop(verifiedSnapshot) ||
                    !verifiedSnapshot.MatchesContent(snapshot.Items, snapshot.Categories,
                        snapshot.ReliableCategoryNames, snapshot.Identities))
                {
                    const string changedMessage = "桌面内容或分类计划已变化，请重新预览分类";
                    StatusText.Text = changedMessage;
                    RequestDesktopRefresh(clearIconCache: false, statusMessage: changedMessage);
                    return;
                }

                if (!ClassificationReviewMatches(review))
                {
                    StatusText.Text = "工作区、分组或收件箱已变化，请重新预览分类";
                    return;
                }
                ApplyAutoClassification(plan, _desktopItems);
            }
            catch (OperationCanceledException) when (_isClosing || _lifetimeCts.IsCancellationRequested)
            {
                // 正常退出。
            }
            catch (Exception exception)
            {
                Debug.WriteLine($"Auto classification failed: {exception}");
                StatusText.Text = "自动分类失败，可稍后重试";
            }
            finally
            {
                _autoClassifyInProgress = false;
                if (!_isClosing)
                {
                    UpdateAutoClassificationControls();
                }
            }
        }

        private bool CanContinueClassification()
        {
            if (_isClosing) return false;
            if (HasPendingFileOperations)
                StatusText.Text = "请在后台文件任务完成后重新预览分类";
            else if (IsUserInteractionActive())
                StatusText.Text = "请先结束当前拖动，再重新预览分类";
            else if (_desktopScanUnavailable || _retryDesktopAutomation || _appLayout.UndoItemsAwaitingScan.Count != 0)
                StatusText.Text = "桌面正在更新，请稍后重新预览分类";
            else return true;
            return false;
        }

        private sealed record ClassificationReview(string? WorkspaceId, long? Revision,
            WorkspaceLayoutState Layout, Dictionary<string, (DateTime?, InboxReviewState?)> Decisions);

        private (DateTime?, InboxReviewState?) InboxDecision(string name) =>
            _appLayout.InboxItems.TryGetValue(name, out var entry) ? (entry.DetectedUtc, entry.ReviewState) : default;

        private ClassificationReview CaptureClassificationReview(IEnumerable<string> names) =>
            new(_appLayout.ActiveWorkspaceId, _desktopPaths?.Revision, WorkspaceLayoutManager.Capture(_appLayout),
                names.Distinct(StringComparer.OrdinalIgnoreCase).ToDictionary(name => name, InboxDecision,
                    StringComparer.OrdinalIgnoreCase));

        private bool ClassificationReviewMatches(ClassificationReview review) =>
            review.WorkspaceId == _appLayout.ActiveWorkspaceId && review.Revision == _desktopPaths?.Revision &&
            WorkspaceLayoutManager.Matches(review.Layout, WorkspaceLayoutManager.Capture(_appLayout)) &&
            review.Decisions.All(pair => InboxDecision(pair.Key) == pair.Value);

        private Dictionary<DesktopCategoryDefinition, List<string>> BuildAutoClassificationPreviewPlan(
            DesktopScanSnapshot snapshot)
        {
            var manualGroupedNames = new HashSet<string>(
                _appLayout.Groups.SelectMany(group => group.IsAutoCategory
                    ? group.ManuallyAssignedItemNames
                    : group.ItemNames),
                StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> candidateNames = snapshot.Items.Keys
                .Where(name => !manualGroupedNames.Contains(name))
                .OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase);
            Dictionary<string, DesktopCategoryDefinition> effectiveCategories =
                AutoClassificationCategoryPolicy.BuildEffectiveLookup(
                    snapshot.Categories,
                    snapshot.ReliableCategoryNames,
                    _appLayout.Groups);
            return BuildAutoClassificationPlan(snapshot.Items, candidateNames, effectiveCategories);
        }

        private void ClearAutoClassificationButton_Click(object sender, RoutedEventArgs e) =>
            ConfirmClearAutoClassification(text => MessageBox.Show(text, "取消自动分类",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No));

        private void ConfirmClearAutoClassification(Func<string, MessageBoxResult> confirm)
        {
            if (!CanClearAutoClassification()) return;

            List<GroupInfo> autoGroups = _appLayout.Groups
                .Where(group => group.IsAutoCategory)
                .ToList();

            if (autoGroups.Count == 0)
            {
                StatusText.Text = "当前没有自动分类分组";
                return;
            }

            var review = CaptureClassificationReview(autoGroups.SelectMany(group => group.ItemNames));
            var items = _desktopItems;
            MessageBoxResult result = confirm(
                $"取消 {autoGroups.Count} 个自动分类，并把其中 {review.Decisions.Count} 个项目恢复为自由图标？\n\n" +
                "手工分组不会被改动，真实文件也不会移动。");

            if (result != MessageBoxResult.Yes)
            {
                return;
            }

            if (!ReferenceEquals(items, _desktopItems) || !ClassificationReviewMatches(review))
            {
                StatusText.Text = "桌面或分类已变化，保留当前布局，请重新确认";
                return;
            }
            ClearAutoClassificationAfterConfirmation(autoGroups);
        }

        private bool CanClearAutoClassification()
        {
            if (!CanChangeWorkspaceLayout(out var error))
                StatusText.Text = error;
            else if (!_desktopSnapshotInitialized || _desktopScanUnavailable || _retryDesktopAutomation ||
                _appLayout.UndoItemsAwaitingScan.Count != 0 || (_desktopPaths != null && !IsCurrentDesktop(_desktopPaths)))
                StatusText.Text = "桌面尚未完整读取，已保留分类与原位置，请稍后重试";
            else return true;
            return false;
        }
    }
}
