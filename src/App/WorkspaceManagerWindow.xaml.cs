namespace DesktopOrganizer
{
    internal enum WorkspaceListAction
    {
        None,
        Activate,
        Rename,
        Duplicate,
        Overwrite,
        Delete
    }

    public partial class WorkspaceManagerWindow : Window
    {
        private readonly MainWindow _mainWindow;
        private readonly Func<SimpleInputDialog, bool?> _showNameInput;
        private readonly Func<Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> _showConfirmation;
        private bool _closed;

        private sealed record WorkspaceListItem(
            string Id,
            string Name,
            bool IsActive,
            int GroupCount,
            int FreeIconCount,
            int PortalCount,
            int MonitorCount,
            DateTime UpdatedUtc)
        {
            public string DisplayName => IsActive ? $"● {Name}" : Name;
        }

        internal WorkspaceManagerWindow(MainWindow mainWindow,
            Func<SimpleInputDialog, bool?>? showNameInput = null,
            Func<Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>? showConfirmation = null)
        {
            _mainWindow = mainWindow;
            _showConfirmation = showConfirmation ?? MessageBox.Show;
            _showNameInput = showNameInput ?? (input =>
            {
                input.Owner = this;
                return input.ShowDialog();
            });
            InitializeComponent();
            Closed += (_, _) => _closed = true;
            RefreshList();
        }

        private WorkspaceListItem? Selected => WorkspaceList.SelectedItem as WorkspaceListItem;

        private void WorkspaceManagerWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!ShouldCreateFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat))
            {
                return;
            }

            e.Handled = true;
            Create_Click(sender, e);
        }

        private void RefreshList(string? selectedId = null)
        {
            string? activeId = _mainWindow.GetActiveWorkspaceId();
            List<WorkspaceListItem> items = _mainWindow.GetWorkspacePreviews()
                .Select(preview => new WorkspaceListItem(
                    preview.Id,
                    preview.Name,
                    string.Equals(preview.Id, activeId, StringComparison.OrdinalIgnoreCase),
                    preview.GroupCount,
                    preview.FreeIconCount,
                    preview.PortalCount,
                    preview.MonitorCount,
                    preview.UpdatedUtc))
                .ToList();
            WorkspaceList.ItemsSource = items;
            WorkspaceList.SelectedItem = items.FirstOrDefault(item =>
                item.Id.Equals(selectedId ?? activeId, StringComparison.OrdinalIgnoreCase)) ?? items.FirstOrDefault();
            UpdatePreview();
        }

        private void WorkspaceList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            UpdatePreview();

        private void WorkspaceList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Left ||
                e.OriginalSource is not DependencyObject source ||
                ItemsControl.ContainerFromElement(WorkspaceList, source) is not ListBoxItem)
            {
                return;
            }

            e.Handled = true;
            Activate_Click(sender, e);
        }

        private void WorkspaceList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            var action = ResolveListAction(e.Key, Keyboard.Modifiers, e.IsRepeat, Selected?.IsActive);
            RoutedEventHandler? execute = action switch
            {
                WorkspaceListAction.Activate => Activate_Click,
                WorkspaceListAction.Rename => Rename_Click,
                WorkspaceListAction.Duplicate => Duplicate_Click,
                WorkspaceListAction.Overwrite => Overwrite_Click,
                WorkspaceListAction.Delete => Delete_Click,
                _ => null
            };
            if (execute is null)
            {
                return;
            }

            e.Handled = true;
            execute(sender, e);
            RestoreWorkspaceListFocusAfterKeyboardAction();
        }

        private void RestoreWorkspaceListFocusAfterKeyboardAction()
        {
            if (!ShouldRestoreWorkspaceListFocusAfterKeyboardAction(
                    IsVisible,
                    WorkspaceList.IsEnabled))
            {
                return;
            }

            if (Selected is WorkspaceListItem selection)
            {
                WorkspaceList.ScrollIntoView(selection);
            }
            WorkspaceList.Focus();
        }

        internal static bool ShouldRestoreWorkspaceListFocusAfterKeyboardAction(
            bool windowIsVisible,
            bool listIsEnabled) =>
            windowIsVisible && listIsEnabled;

        internal static string? ResolvePostDeleteSelectionId(
            IReadOnlyList<string> orderedWorkspaceIds,
            int deletedIndex)
        {
            if (deletedIndex < 0 ||
                deletedIndex >= orderedWorkspaceIds.Count ||
                orderedWorkspaceIds.Count <= 1)
            {
                return null;
            }

            int adjacentIndex = deletedIndex + 1 < orderedWorkspaceIds.Count
                ? deletedIndex + 1
                : deletedIndex - 1;
            return orderedWorkspaceIds[adjacentIndex];
        }

        internal static bool ShouldCreateFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat) =>
            key == Key.N &&
            modifiers == ModifierKeys.Control &&
            !isRepeat;

        internal static WorkspaceListAction ResolveListAction(
            Key key, ModifierKeys modifiers, bool isRepeat, bool? selectionIsActive)
        {
            if (selectionIsActive is null || (isRepeat && key != Key.Enter))
            {
                return WorkspaceListAction.None;
            }

            return (key, modifiers) switch
            {
                (Key.Enter, ModifierKeys.None) when selectionIsActive == false => WorkspaceListAction.Activate,
                (Key.F2, ModifierKeys.None) => WorkspaceListAction.Rename,
                (Key.D, ModifierKeys.Control) => WorkspaceListAction.Duplicate,
                (Key.S, ModifierKeys.Control) => WorkspaceListAction.Overwrite,
                (Key.Delete, ModifierKeys.None) => WorkspaceListAction.Delete,
                _ => WorkspaceListAction.None
            };
        }

        private void UpdatePreview()
        {
            WorkspaceListItem? item = Selected;
            bool hasSelection = item != null;
            DuplicateWorkspaceButton.IsEnabled = hasSelection;
            ActivateWorkspaceButton.IsEnabled = item?.IsActive == false;
            OverwriteWorkspaceButton.IsEnabled = hasSelection;
            RenameWorkspaceButton.IsEnabled = hasSelection;
            DeleteWorkspaceButton.IsEnabled = hasSelection;
            string impactText = item?.IsActive == true
                ? "当前工作区；快照会在布局保存时更新。"
                : $"{FormatSwitchImpact(item == null
                    ? null
                    : _mainWindow.GetWorkspaceSwitchImpact(item.Id))}\n" +
                  "切换时仍会按当前显示器和现存桌面项目校正。";
            PreviewText.Text = item == null
                ? "尚未创建命名工作区。当前兼容布局仍会照常保存。"
                : $"{(item.IsActive ? "当前工作区" : "可恢复快照")}\n" +
                  $"分组：{item.GroupCount}  ·  自由图标：{item.FreeIconCount}\n" +
                  $"文件夹入口：{item.PortalCount}  ·  显示器：{item.MonitorCount}\n" +
                  $"最近更新：{item.UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
            SwitchImpactText.Text = item == null
                ? "新建快照后，可在这里查看与当前布局的差异。切换只恢复视觉布局，不修改真实文件。"
                : impactText;
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            var input = CreateNameInput("请输入工作区名称：", GetAvailableName("工作"));
            input.ConfigureSubmission(name =>
                _mainWindow.TryCreateWorkspace(name, out string error) ? null : error);
            if (_showNameInput(input) == true)
            {
                RefreshList(_mainWindow.GetActiveWorkspaceId());
            }
        }

        private void Activate_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceListItem? item = RequireSelection();
            if (item == null || item.IsActive)
            {
                return;
            }

            if (!ConfirmChange(item, WorkspaceListAction.Activate)) return;

            if (!_mainWindow.TryActivateWorkspace(item.Id, out string error))
            {
                ShowError(error);
                return;
            }
            RefreshList(item.Id);
        }

        private void Duplicate_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceListItem? item = RequireSelection();
            if (item == null)
            {
                return;
            }

            var input = CreateNameInput(
                "请输入副本名称：",
                GetAvailableName($"{item.Name} 副本"));
            string duplicateId = string.Empty;
            input.ConfigureSubmission(name =>
                _mainWindow.TryDuplicateWorkspace(item.Id, name, out duplicateId, out string error)
                    ? null : error);
            if (_showNameInput(input) == true)
            {
                RefreshList(duplicateId);
            }
        }

        private void Overwrite_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceListItem? item = RequireSelection();
            if (item == null)
            {
                return;
            }

            if (!ConfirmChange(item, WorkspaceListAction.Overwrite)) return;

            if (!_mainWindow.TryOverwriteWorkspace(item.Id, out string error))
            {
                ShowError(error);
                return;
            }
            RefreshList(item.Id);
        }

        private bool ConfirmChange(WorkspaceListItem item, WorkspaceListAction action)
        {
            if (_closed) return false;
            if (!_mainWindow.CanChangeWorkspaceLayout(out string error))
            {
                SwitchImpactText.Text = error;
                return false;
            }

            var review = _mainWindow.CaptureWorkspaceConfirmation(item.Id, includeCurrent: action != WorkspaceListAction.Delete);
            if (review == null || review.Name != item.Name || item.IsActive != (review.ActiveId == item.Id))
                return RefreshChangedSelection();

            var target = review.Target;
            (string title, string text) = action switch
            {
                WorkspaceListAction.Delete => ("删除工作区",
                    $"删除工作区快照“{item.Name}”？\n\n当前屏幕布局和真实文件都不会改变。"),
                WorkspaceListAction.Overwrite => ("覆盖工作区快照",
                    $"使用当前屏幕上的视觉布局覆盖“{item.Name}”的已有快照？\n\n" +
                    $"{FormatSwitchImpact(_mainWindow.GetWorkspaceSwitchImpact(item.Id))}\n\n不会修改真实文件。"),
                WorkspaceListAction.Activate => ("切换工作区",
                    $"将恢复工作区“{item.Name}”的视觉布局。\n\n" +
                    $"分组 {target.Groups.Count} 个，自由图标坐标 {target.FreeIcons.Count} 个，" +
                    $"只读文件夹入口 {target.FolderPortals.Count} 个，保存时显示器 {target.DesktopTopology.Count} 个。\n\n" +
                    $"{FormatSwitchImpact(_mainWindow.GetWorkspaceSwitchImpact(item.Id))}\n" +
                    "切换时仍会按当前显示器和现存桌面项目校正。\n\n此操作不会移动、重命名或删除任何真实文件。"),
                _ => throw new ArgumentOutOfRangeException(nameof(action))
            };
            var icon = action == WorkspaceListAction.Activate ? MessageBoxImage.Information : MessageBoxImage.Warning;
            if (_showConfirmation(this, text, title, MessageBoxButton.OKCancel, icon, MessageBoxResult.Cancel)
                != MessageBoxResult.OK || _closed)
                return false;

            if (!_mainWindow.CanChangeWorkspaceLayout(out error))
            {
                SwitchImpactText.Text = error;
                return false;
            }
            if (!ReferenceEquals(item, Selected) || !_mainWindow.IsCurrentWorkspaceConfirmation(review))
                return RefreshChangedSelection();
            return true;
        }

        private bool RefreshChangedSelection()
        {
            RefreshList(Selected?.Id);
            SwitchImpactText.Text = "工作区或当前布局已变化，未执行本次操作。请核对后重试。\n" + SwitchImpactText.Text;
            return false;
        }

        internal static string FormatSwitchImpact(WorkspaceSwitchImpact? impact)
        {
            if (impact == null)
            {
                return "无法读取该工作区的可见布局差异。";
            }
            if (!impact.HasVisibleChanges)
            {
                return "已保存的可见布局字段与当前布局一致。";
            }

            var parts = new List<string>();
            if (impact.ChangedGroupCount > 0)
            {
                parts.Add($"分组配置 {impact.ChangedGroupCount} 项");
            }
            if (impact.ChangedFreeIconCoordinateCount > 0)
            {
                parts.Add($"自由图标坐标 {impact.ChangedFreeIconCoordinateCount} 项");
            }
            if (impact.ChangedPortalCount > 0)
            {
                parts.Add($"只读文件夹入口 {impact.ChangedPortalCount} 项");
            }
            if (impact.ControlPanelChanged)
            {
                parts.Add("控制面板位置");
            }
            if (impact.RecycleBinWidgetChanged)
            {
                parts.Add("回收站组件");
            }
            if (impact.DesktopTopologyChanged)
            {
                parts.Add("显示器快照");
            }
            return $"与当前布局相比：{string.Join("、", parts)}不同。";
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceListItem? item = RequireSelection();
            if (item == null)
            {
                return;
            }
            var input = CreateNameInput("请输入新的工作区名称：", item.Name, item.Id);
            input.ConfigureSubmission(name =>
                _mainWindow.TryRenameWorkspace(item.Id, name, out string error) ? null : error);
            if (_showNameInput(input) == true)
            {
                RefreshList(item.Id);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            WorkspaceListItem? item = RequireSelection();
            if (item == null)
            {
                return;
            }
            if (!ConfirmChange(item, WorkspaceListAction.Delete)) return;

            string? nextSelectionId = ResolvePostDeleteSelectionId(
                WorkspaceList.Items
                    .Cast<WorkspaceListItem>()
                    .Select(workspace => workspace.Id)
                    .ToList(),
                WorkspaceList.SelectedIndex);
            if (!_mainWindow.TryDeleteWorkspace(item.Id, out string error))
            {
                ShowError(error);
                return;
            }
            RefreshList(nextSelectionId);
        }

        private WorkspaceListItem? RequireSelection()
        {
            WorkspaceListItem? item = Selected;
            if (item == null)
            {
                ShowError("请先选择一个工作区。");
            }
            return item;
        }

        private SimpleInputDialog CreateNameInput(string prompt, string initialName, string? editingId = null)
        {
            var input = new SimpleInputDialog(prompt, initialName);
            input.ConfigureValidation(
                name => !_mainWindow.GetWorkspacePreviews().Any(workspace =>
                    !string.Equals(workspace.Id, editingId, StringComparison.OrdinalIgnoreCase) &&
                    workspace.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)),
                "请输入非空名称，且不要与其他工作区重名。");
            return input;
        }

        private string GetAvailableName(string baseName)
        {
            var existingNames = new HashSet<string>(
                _mainWindow.GetWorkspacePreviews().Select(preview => preview.Name),
                StringComparer.CurrentCultureIgnoreCase);
            string candidate = baseName;
            int suffix = 2;
            while (existingNames.Contains(candidate))
            {
                candidate = $"{baseName} ({suffix++})";
            }
            return candidate;
        }

        private void ShowError(string message) => MessageBox.Show(
            this,
            message,
            "工作区操作未完成",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
