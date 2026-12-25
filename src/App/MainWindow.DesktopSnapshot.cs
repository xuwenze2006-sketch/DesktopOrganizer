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

        // 在 UI 线程按顺序验证。旧位置的失败结果也必须丢弃，不能触发当前桌面的故障提示和重试。
        private bool ValidateDesktopSnapshot(DesktopScanSnapshot snapshot, DesktopSnapshotUse use)
        {
            if (_isClosing)
                return false;

            if (!ApplyDesktopPaths(snapshot.Paths))
            {
                if (use == DesktopSnapshotUse.ClassificationConfirmation)
                    StatusText.Text = "桌面位置已变化，请刷新后重新预览分类";
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
                return false;
            }

            // 仅普通刷新可沿用此前的 Shell 项，预览和确认都要求完整快照。
            if (!snapshot.PhysicalScanComplete ||
                (use != DesktopSnapshotUse.Refresh && !snapshot.ShellScanComplete))
            {
                RejectIncompleteDesktopSnapshot(snapshot);
                return false;
            }
            if (snapshot.HasUnreadableKnownIdentity(_appLayout.ItemIdentities))
            {
                RejectIncompleteDesktopSnapshot(snapshot, identityReadIncomplete: true);
                return false;
            }
            return true;
        }

        private bool PrepareDesktopRefresh(DesktopScanSnapshot snapshot)
        {
            if (!ValidateDesktopSnapshot(snapshot, DesktopSnapshotUse.Refresh))
                return false;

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
                Interlocked.Exchange(ref _consecutiveIncompleteScans, 0);
            }

            // 扫描期间可能开始拖动或打开 Shell 菜单，应用前再次检查。
            RecoverStaleInteractionState();
            if (IsUserInteractionActive() ||
                (_isSafeModeActive && Volatile.Read(ref _desktopShellMenuActive) != 0))
            {
                // 安全模式由下一轮低频巡检补同步，不在持续拖动时反复扫描。
                if (!_isSafeModeActive) ScheduleDesktopRefresh();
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

            if (failureCount >= 3 && !_isClosing && !Dispatcher.HasShutdownStarted)
            {
                _ = Dispatcher.BeginInvoke(
                    DispatcherPriority.Background,
                    new Action(() =>
                    {
                        if (!_isClosing)
                        {
                            StatusText.Text = "桌面读取暂时不稳定，已保留现有图标并在后台重试";
                        }
                    }));
            }

            if (Interlocked.CompareExchange(ref _incompleteScanRetryQueued, 1, 0) == 0)
            {
                _ = RetryIncompleteDesktopScanAsync(failureCount);
            }
        }

        private async Task RetryIncompleteDesktopScanAsync(int failureCount)
        {
            using CancellationTokenSource refreshCancellation =
                _refreshCancellationEpoch.CreateLinkedTokenSource(_lifetimeCts.Token);
            try
            {
                int delayMilliseconds = Math.Min(5000, 500 + failureCount * 400);
                await Task.Delay(delayMilliseconds, refreshCancellation.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                Interlocked.Exchange(ref _incompleteScanRetryQueued, 0);
            }

            if (!_isClosing &&
                !_isSafeModeActive &&
                !_lifetimeCts.IsCancellationRequested &&
                !refreshCancellation.IsCancellationRequested)
            {
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
            }
        }
    }
}
