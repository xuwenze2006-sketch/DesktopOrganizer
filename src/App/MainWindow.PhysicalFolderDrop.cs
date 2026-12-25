namespace DesktopOrganizer
{
    public partial class MainWindow
    {
        private void CompletePhysicalFolderIconDrop(
            FrameworkElement dragged,
            string targetFolderPath,
            Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>? confirm = null)
        {
            IconTag? tag = dragged.Tag as IconTag;
            // 与回收站投放一致：在模态确认前恢复视觉并清空拖动状态，
            // 取消或校验失败后不进入普通布局投放的保存路径。
            ResetAllInteractionState(restoreDraggedVisual: true);
            if (tag != null)
            {
                MoveDesktopItemIntoPhysicalFolder(tag.FullPath, tag.DisplayName, targetFolderPath, confirm);
            }
        }

        private PhysicalFolderMoveResult MoveDesktopItemIntoPhysicalFolder(
            string sourcePath,
            string displayName,
            string targetFolderPath,
            Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>? confirm = null)
        {
            if (ShellItemLocation.TryDecode(sourcePath, out _, out _))
            {
                StatusText.Text = $"“{displayName}”是 Windows 系统项目，只能调整布局或加入虚拟分类";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (IsFileOperationPending(sourcePath))
            {
                StatusText.Text = $"“{displayName}”已有文件操作正在进行";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!Directory.Exists(targetFolderPath))
            {
                StatusText.Text = "目标文件夹已不存在，正在刷新桌面";
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!Path.Exists(sourcePath))
            {
                StatusText.Text = $"“{displayName}”已不存在，正在刷新桌面";
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
                return PhysicalFolderMoveResult.Rejected;
            }

            PhysicalFolderTarget target;
            string normalizedTargetFolder;
            try
            {
                target = PhysicalFolderMoveRequest.ClassifyTarget(sourcePath, targetFolderPath, out normalizedTargetFolder);
            }
            catch (Exception exception)
            {
                StatusText.Text = $"无法验证移动路径：{exception.Message}";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (target == PhysicalFolderTarget.Self)
            {
                StatusText.Text = "不能把文件夹拖入它自己";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (target == PhysicalFolderTarget.Descendant)
            {
                MessageBox.Show(
                    "不能把文件夹移动到它自己或它的子文件夹中。",
                    "无法移动",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return PhysicalFolderMoveResult.Rejected;
            }

            if (target == PhysicalFolderTarget.OtherRoot)
            {
                MessageBox.Show(
                    "为避免大文件跨磁盘移动长时间占用后台队列，本程序只处理同一磁盘内的拖入。\n\n请使用资源管理器完成跨磁盘复制或移动。",
                    "跨磁盘移动未执行",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!TryCaptureDisplayedItem(displayName, sourcePath, out string sourceIdentity))
            {
                StatusText.Text = $"无法确认“{displayName}”仍是所选项目，请刷新后重试";
                return PhysicalFolderMoveResult.Rejected;
            }

            string targetName = Path.GetFileName(Path.TrimEndingDirectorySeparator(targetFolderPath));
            if (!TryCaptureDisplayedItem(targetName, targetFolderPath, out string targetFolderIdentity))
            {
                StatusText.Text = "无法确认目标文件夹身份，请刷新后重试";
                return PhysicalFolderMoveResult.Rejected;
            }

            var move = new PhysicalFolderMoveRequest(sourcePath, targetFolderPath, sourceIdentity, targetFolderIdentity);
            string confirmationMessage =
                $"确定将“{displayName}”移入以下真实文件夹？\n\n{normalizedTargetFolder}\n\n这会移动真实文件。";
            if (move.AllowAutoRename)
            {
                confirmationMessage +=
                    $"\n\n目标已存在同名项目“{move.SourceName}”。确认后将自动生成不重复的名称，不覆盖已有项目。";
            }

            var paths = _desktopPaths;
            confirm ??= MessageBox.Show;
            MessageBoxResult confirmation = confirm(
                confirmationMessage,
                "确认移入真实文件夹",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question,
                MessageBoxResult.Cancel);
            if (confirmation != MessageBoxResult.OK)
            {
                StatusText.Text = $"已取消移动“{displayName}”";
                return PhysicalFolderMoveResult.Rejected;
            }

            if (!IsCurrentFileConfirmation(paths, displayName, sourcePath, sourceIdentity) ||
                !IsCurrentFileConfirmation(paths, targetName, targetFolderPath, targetFolderIdentity))
            {
                StatusText.Text = "桌面位置或项目已变化，未排队移动，请刷新后重试";
                return PhysicalFolderMoveResult.Rejected;
            }

            GroupInfo? originalGroup = _appLayout.Groups.FirstOrDefault(group =>
                group.ItemNames.Contains(displayName, StringComparer.OrdinalIgnoreCase));
            int originalGroupItemIndex = originalGroup?.ItemNames.FindIndex(item =>
                item.Equals(displayName, StringComparison.OrdinalIgnoreCase)) ?? -1;
            IconPosition? originalFreePosition = _appLayout.FreeIcons.TryGetValue(displayName, out IconPosition? savedPosition) && savedPosition != null
                ? ClonePosition(savedPosition)
                : null;
            IconPosition? autoClassificationOriginalPosition =
                _appLayout.AutoClassificationOriginalPositions.TryGetValue(
                    displayName,
                    out IconPosition? savedAutoPosition) &&
                savedAutoPosition != null
                    ? ClonePosition(savedAutoPosition)
                    : null;

            return QueuePhysicalFolderMove(new PendingPhysicalMove(
                displayName,
                move,
                originalGroup?.Id,
                CreateUndoGroupSnapshot(originalGroup, displayName),
                originalGroupItemIndex,
                originalFreePosition,
                autoClassificationOriginalPosition));
        }
    }
}
