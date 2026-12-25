// 命名工作区与纯视觉布局快照
namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private void WorkspaceManagerButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new WorkspaceManagerWindow(this);
            ConfigureModalDialogOwner(dialog);
            dialog.ShowDialog();
        }

        internal IReadOnlyList<WorkspacePreview> GetWorkspacePreviews() =>
            WorkspaceLayoutManager.GetPreviews(_appLayout);

        internal WorkspaceSwitchImpact? GetWorkspaceSwitchImpact(string workspaceId) =>
            WorkspaceLayoutManager.GetSwitchImpact(_appLayout, workspaceId);

        internal string? GetActiveWorkspaceId() => _appLayout.ActiveWorkspaceId;

        // 快照必须来自稳定的布局。确认框、名称输入框打开时仍会处理调度器消息，
        // 所以每次真正写入都要再检查，不能只依赖按钮打开时的状态。
        internal bool CanChangeWorkspaceLayout(out string error)
        {
            error = _isClosing ? "程序正在退出，无法更改工作区。"
                : HasPendingFileOperations ? "真实文件任务正在进行，完成后才能更改工作区快照。"
                : _retryDesktopAutomation ? "正在更新文件归组，请完成后再更改工作区快照。"
                : _autoClassifyInProgress ? "自动分类正在计算，完成后才能更改工作区快照。"
                : IsUserInteractionActive() ? "请先结束当前拖动或缩放，再更改工作区快照。"
                : string.Empty;
            return error.Length == 0;
        }

        internal WorkspaceConfirmation? CaptureWorkspaceConfirmation(string id, bool includeCurrent) =>
            WorkspaceLayoutManager.CaptureConfirmation(_appLayout, id, includeCurrent);

        internal bool IsCurrentWorkspaceConfirmation(WorkspaceConfirmation confirmation) =>
            WorkspaceLayoutManager.IsCurrentConfirmation(_appLayout, confirmation);

        internal bool TryCreateWorkspace(string name, out string error)
        {
            if (!CanChangeWorkspaceLayout(out error))
            {
                return false;
            }
            try
            {
                PrepareLayoutForPersistence();
                WorkspaceProfileInfo workspace = WorkspaceLayoutManager.CreateAndActivate(
                    _appLayout,
                    name,
                    DateTime.UtcNow);
                SetSmartLayoutUndoSnapshot(null);
                SaveLayout();
                StatusText.Text = $"已创建工作区“{workspace.Name}”";
                return true;
            }
            catch (Exception exception) when (
                exception is ArgumentException or InvalidOperationException)
            {
                error = exception.Message;
                return false;
            }
        }

        internal bool TryRenameWorkspace(string workspaceId, string name, out string error)
        {
            error = string.Empty;
            try
            {
                if (!WorkspaceLayoutManager.Rename(_appLayout, workspaceId, name))
                {
                    error = "工作区已不存在。";
                    return false;
                }
                SaveLayout();
                StatusText.Text = "工作区已重命名";
                return true;
            }
            catch (Exception exception) when (
                exception is ArgumentException or InvalidOperationException)
            {
                error = exception.Message;
                return false;
            }
        }

        internal bool TryDuplicateWorkspace(
            string sourceWorkspaceId,
            string name,
            out string duplicateWorkspaceId,
            out string error)
        {
            duplicateWorkspaceId = string.Empty;
            if (!CanChangeWorkspaceLayout(out error)) return false;
            try
            {
                PrepareLayoutForPersistence();
                WorkspaceProfileInfo? duplicate = WorkspaceLayoutManager.Duplicate(
                    _appLayout,
                    sourceWorkspaceId,
                    name,
                    DateTime.UtcNow);
                if (duplicate == null)
                {
                    error = "工作区已不存在。";
                    return false;
                }

                duplicateWorkspaceId = duplicate.Id;
                SaveLayout();
                StatusText.Text = $"已复制工作区快照为“{duplicate.Name}”；当前布局未切换";
                return true;
            }
            catch (Exception exception) when (
                exception is ArgumentException or InvalidOperationException)
            {
                error = exception.Message;
                return false;
            }
        }

        internal bool TryOverwriteWorkspace(string workspaceId, out string error)
        {
            if (!CanChangeWorkspaceLayout(out error)) return false;
            PrepareLayoutForPersistence();
            if (!WorkspaceLayoutManager.Overwrite(_appLayout, workspaceId, DateTime.UtcNow))
            {
                error = "工作区已不存在。";
                return false;
            }

            SaveLayout();
            StatusText.Text = "工作区快照已更新";
            return true;
        }

        internal bool TryDeleteWorkspace(string workspaceId, out string error)
        {
            if (!CanChangeWorkspaceLayout(out error)) return false;
            bool deletesCurrent = string.Equals(_appLayout.ActiveWorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase);
            if (!WorkspaceLayoutManager.Delete(_appLayout, workspaceId))
            {
                error = "工作区已不存在。";
                return false;
            }

            if (deletesCurrent) SetSmartLayoutUndoSnapshot(null);
            SaveLayout();
            StatusText.Text = "工作区已删除；当前桌面布局保持不变";
            return true;
        }

        internal bool TryActivateWorkspace(string workspaceId, out string error)
        {
            if (!CanChangeWorkspaceLayout(out error)) return false;

            WorkspaceProfileInfo? target = _appLayout.Workspaces.FirstOrDefault(workspace =>
                workspace.Id.Equals(workspaceId, StringComparison.OrdinalIgnoreCase));
            if (target == null)
            {
                error = "工作区已不存在。";
                return false;
            }

            if (string.Equals(_appLayout.ActiveWorkspaceId, workspaceId, StringComparison.OrdinalIgnoreCase))
            {
                StatusText.Text = $"“{target.Name}”已经是当前工作区";
                return true;
            }

            CancelScheduledDesktopRefresh();
            CancelActiveDesktopRefresh();
            CancelAllPortalReads();
            StopGroupPeek();
            ResetAllInteractionState(restoreDraggedVisual: true);
            PrepareLayoutForPersistence();
            if (!WorkspaceLayoutManager.TryActivate(_appLayout, workspaceId, DateTime.UtcNow))
            {
                error = "工作区已不存在。";
                return false;
            }

            DesktopGeometry? savedGeometry = CreateGeometryFromPersistedTopology(
                _appLayout.DesktopTopology);
            if (savedGeometry != null && !savedGeometry.IsEquivalentTo(_desktopGeometry))
            {
                _ = RemapLayoutBetweenGeometries(savedGeometry, _desktopGeometry);
            }

            CaptureCurrentDesktopTopology();
            NormalizeLayout();
            _selectedItemNames.Clear();
            _groupRangeSelectionAnchor = null;
            _lastIconMenuAnchor = null;
            _menuFileSelection = null;
            _groupCommand = null;
            _iconActionVersion++;
            SetSmartLayoutUndoSnapshot(null);
            RebuildDesktopIcons();
            ApplyControlPanelPosition();
            RecycleBinWidgetToggle.IsChecked = _appLayout.RecycleBinWidget.IsVisible;
            ApplyRecycleBinWidgetPosition();
            UpdateRecycleBinWidgetVisibility();
            SaveLayout();
            StatusText.Text = $"已切换到工作区“{target.Name}”；未修改真实文件";
            RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
            return true;
        }
    }
}
