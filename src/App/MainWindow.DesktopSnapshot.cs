namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private enum DesktopSnapshotUse
        {
            Refresh,
            ClassificationPreview,
            ClassificationConfirmation
        }

        private bool MatchesAcceptedDesktop(DesktopScanSnapshot snapshot) =>
            _desktopSnapshotInitialized && _appLayout.UndoItemsAwaitingScan.Count == 0 &&
            snapshot.MatchesContent(_desktopItems, _desktopCategories,
                _reliableDesktopCategoryNames, _appLayout.ItemIdentities);

        // 在 UI 线程按顺序验证。旧位置的失败结果也必须丢弃，不能触发当前桌面的故障提示和重试。
        private bool ValidateDesktopSnapshot(DesktopScanSnapshot snapshot, DesktopSnapshotUse use,
            DesktopRefreshRequest? refresh = null)
        {
            if (_isClosing)
                return false;

            if (!ApplyDesktopPaths(snapshot.Paths))
            {
                if (use == DesktopSnapshotUse.ClassificationConfirmation)
                    StatusText.Text = "桌面位置已变化，请刷新后重新预览分类";
                if (refresh != null) _pendingRefresh = refresh.Merge(_pendingRefresh);
                else RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
                return false;
            }

            // 仅普通刷新可沿用此前的 Shell 项，预览和确认都要求完整快照。
            if (!snapshot.PhysicalScanComplete ||
                (use != DesktopSnapshotUse.Refresh && !snapshot.ShellScanComplete))
            {
                RejectIncompleteDesktopSnapshot(snapshot);
                return false;
            }
            if (snapshot.HasUnreadableKnownIdentity(_appLayout.ItemIdentities) ||
                HasUnreadableRestoredRename(snapshot))
            {
                RejectIncompleteDesktopSnapshot(snapshot, identityReadIncomplete: true);
                return false;
            }
            return true;
        }

        private bool PrepareDesktopRefresh(DesktopScanSnapshot snapshot, DesktopRefreshRequest request)
        {
            if (!ValidateDesktopSnapshot(snapshot, DesktopSnapshotUse.Refresh, request))
            {
                if (!_isClosing && request.ClearIconCache)
                    _clearIconsOnRecovery = true;
                return false;
            }

            if (_desktopScanUnavailable)
            {
                _desktopScanUnavailable = false;
                StatusText.Text = "桌面读取已恢复";
                SetStatusDetails(GetDesktopPathDescription());
            }
            if (!snapshot.ShellScanComplete)
            {
                RejectIncompleteDesktopSnapshot(snapshot);
                PreserveKnownShellItemsForIncompleteScan(snapshot);
            }
            else
            {
                _incompleteScanRetry.Cancel();
                Interlocked.Exchange(ref _consecutiveIncompleteScans, 0);
            }

            // 扫描期间可能开始拖动或打开 Shell 菜单，应用前再次检查。
            RecoverStaleInteractionState();
            if (ShouldDeferDesktopRefresh())
            {
                _pendingRefresh = request.Merge(_pendingRefresh);
                return false;
            }
            return true;
        }

        private void PreserveKnownShellItemsForIncompleteScan(DesktopScanSnapshot snapshot)
        {
            foreach ((string displayName, string location) in _desktopItems)
            {
                if (!ShellItemLocation.TryDecode(location, out string parsingName, out bool isFolder) ||
                    !ShellDesktopItemPolicy.IsRecycleBin(parsingName) ||
                    snapshot.Items.ContainsKey(displayName))
                {
                    continue;
                }

                snapshot.Items[displayName] = location;
                if (_desktopCategories.TryGetValue(
                        displayName,
                        out DesktopCategoryDefinition? currentCategory) &&
                    currentCategory is not null)
                {
                    snapshot.Categories[displayName] = currentCategory;
                }
                else
                {
                    snapshot.Categories[displayName] =
                        DesktopCategoryClassifier.ClassifyShellNamespace();
                }

                snapshot.ReliableCategoryNames.Add(displayName);

                if (_appLayout.ItemIdentities.TryGetValue(
                        displayName,
                        out DesktopItemIdentityInfo? currentIdentity) &&
                    currentIdentity is not null)
                {
                    snapshot.Identities[displayName] = currentIdentity;
                }
                else
                {
                    snapshot.Identities[displayName] =
                        DesktopItemIdentityReader.FromShell(location, parsingName, isFolder);
                }
            }
        }

        private void RejectIncompleteDesktopSnapshot(
            DesktopScanSnapshot snapshot, bool identityReadIncomplete = false)
        {
            _desktopScanUnavailable = true;
            StatusText.Text = identityReadIncomplete
                ? "部分项目暂时无法确认身份，已保留原布局；稍后重试或按 F5 刷新"
                : "桌面暂时无法完整读取，已保留原布局；悬停查看位置";
            SetStatusDetails(GetDesktopPathDescription());
            int failureCount = Interlocked.Increment(ref _consecutiveIncompleteScans);
            _diagnostics.Log(
                $"SCAN incomplete physical={snapshot.PhysicalScanComplete}, " +
                $"shell={snapshot.ShellScanComplete}, identityReadIncomplete={identityReadIncomplete}, " +
                $"consecutive={failureCount}");

            if (_isSafeModeActive)
            {
                return;
            }

            if (failureCount >= 3)
                StatusText.Text = "桌面读取暂时不稳定，已保留现有图标并在后台重试";

            _incompleteScanRetry.ScheduleRetry(TimeSpan.FromMilliseconds(Math.Min(5000, 500 + failureCount * 400)));
        }
    }
}
