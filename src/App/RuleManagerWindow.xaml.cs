namespace DesktopOrganizer
{
    internal enum RuleListKeyboardAction
    {
        None,
        Preview,
        ExecuteOnce,
        Enable,
        Disable
    }

    public partial class RuleManagerWindow : Window
    {
        private readonly MainWindow _mainWindow;
        private readonly Func<MessageBoxResult> _confirmDiscardSelectionChanges;
        private readonly Func<Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> _showConfirmation;
        private readonly Func<UserRulePreviewView, RulePreviewPurpose, bool?> _showPreview;
        private bool _closed;
        private bool _reviewingRule;
        private long _editorRevision;
        private bool _suppressEditorChanges;
        private bool _suppressRuleSelectionChange;
        private bool _editorDirty;
        private string? _editingRuleId;

        private sealed record ItemKindChoice(UserRuleItemKindFilter Value, string Name);
        private sealed record ActionChoice(OrganizationRuleActionKind Value, string Name);

        internal RuleManagerWindow(
            MainWindow mainWindow,
            Func<MessageBoxResult>? confirmDiscardSelectionChanges = null,
            Func<Window, string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>? showConfirmation = null,
            Func<UserRulePreviewView, RulePreviewPurpose, bool?>? showPreview = null)
        {
            _mainWindow = mainWindow ?? throw new ArgumentNullException(nameof(mainWindow));
            _showConfirmation = showConfirmation ?? MessageBox.Show;
            _showPreview = showPreview ?? ((preview, purpose) =>
                new RulePreviewWindow(preview, purpose) { Owner = this }.ShowDialog());
            _confirmDiscardSelectionChanges =
                confirmDiscardSelectionChanges ?? ShowDiscardSelectionConfirmation;
            InitializeComponent();
            Closed += (_, _) => _closed = true;
            ItemKindSelector.ItemsSource = new[]
            {
                new ItemKindChoice(UserRuleItemKindFilter.Any, "文件或文件夹"),
                new ItemKindChoice(UserRuleItemKindFilter.File, "仅文件"),
                new ItemKindChoice(UserRuleItemKindFilter.Folder, "仅文件夹")
            };
            ActionSelector.ItemsSource = new[]
            {
                new ActionChoice(OrganizationRuleActionKind.AddToVirtualGroup, "加入虚拟分组"),
                new ActionChoice(OrganizationRuleActionKind.AddTag, "添加标签"),
                new ActionChoice(OrganizationRuleActionKind.SendToInbox, "进入待整理收件箱")
            };
            RefreshList();
        }

        private UserRuleSummary? Selected => RuleList.SelectedItem as UserRuleSummary;

        private void RuleManagerWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool hasUnsavedEditor = HasUnsavedRuleEditor(
                _editorDirty,
                _editingRuleId);
            if (ShouldSaveDraftFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    hasUnsavedEditor))
            {
                e.Handled = true;
                SaveDraft_Click(sender, e);
                return;
            }

            if (!ShouldCreateRuleFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    hasUnsavedEditor))
            {
                return;
            }

            e.Handled = true;
            NewRule_Click(sender, e);
        }

        internal static bool ShouldCreateRuleFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool hasUnsavedEditor) =>
            key == Key.N &&
            modifiers == ModifierKeys.Control &&
            !isRepeat &&
            !hasUnsavedEditor;

        internal static bool HasUnsavedRuleEditor(
            bool editorDirty,
            string? editingRuleId) =>
            editorDirty || string.IsNullOrWhiteSpace(editingRuleId);

        private void RuleManagerWindow_Closing(
            object? sender,
            System.ComponentModel.CancelEventArgs e)
        {
            if (!_editorDirty)
            {
                return;
            }

            MessageBoxResult confirmation = _showConfirmation(
                this,
                "规则编辑内容尚未保存。关闭窗口并放弃这些修改？",
                "放弃未保存修改",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            e.Cancel = ShouldCancelCloseWithUnsavedEditor(
                editorDirty: true,
                confirmation);
        }

        internal static bool ShouldCancelCloseWithUnsavedEditor(
            bool editorDirty,
            MessageBoxResult confirmation) =>
            editorDirty && confirmation != MessageBoxResult.OK;

        private void RefreshList(string? selectedId = null)
        {
            List<UserRuleSummary> summaries = _mainWindow.GetUserRuleSummaries().ToList();
            UserRuleSummary? selection;
            _suppressRuleSelectionChange = true;
            try
            {
                RuleList.ItemsSource = summaries;
                selection = summaries.FirstOrDefault(summary =>
                    summary.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase)) ??
                    summaries.FirstOrDefault();
                RuleList.SelectedItem = selection;
            }
            finally
            {
                _suppressRuleSelectionChange = false;
            }
            if (selection == null)
            {
                LoadEditor(NewEditorData());
            }
            else
            {
                LoadSelectedEditor(selection);
            }
        }

        private void RuleList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressRuleSelectionChange)
            {
                return;
            }

            UserRuleSummary? selection = Selected;
            bool discardingChanges = RequiresDiscardConfirmationForRuleSelection(
                    _editorDirty,
                    _editingRuleId,
                    selection?.Id);
            if (discardingChanges)
            {
                MessageBoxResult confirmation = _confirmDiscardSelectionChanges();
                if (confirmation != MessageBoxResult.OK)
                {
                    RestoreEditingRuleSelection();
                    SetStatus(
                        "已保留未保存修改；请先按 Ctrl+S 保存，或关闭窗口放弃。",
                        isError: true);
                    RuleNameBox.Focus();
                    return;
                }
            }
            if (discardingChanges)
            {
                SetStatus(
                    selection == null
                        ? "已放弃上一条规则的未保存修改，当前可以编辑新规则。"
                        : "已放弃上一条规则的未保存修改，并切换到所选规则。",
                    isError: false);
            }
            if (selection == null)
            {
                if (discardingChanges)
                {
                    LoadEditor(NewEditorData());
                }
                return;
            }
            LoadSelectedEditor(selection);
        }

        private MessageBoxResult ShowDiscardSelectionConfirmation() =>
            _showConfirmation(
                this,
                "当前规则编辑内容尚未保存。放弃这些修改并切换规则？",
                "放弃未保存修改",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);

        private void RestoreEditingRuleSelection()
        {
            UserRuleSummary? editingSelection = RuleList.Items
                .OfType<UserRuleSummary>()
                .FirstOrDefault(summary => summary.Id.Equals(
                    _editingRuleId,
                    StringComparison.OrdinalIgnoreCase));
            _suppressRuleSelectionChange = true;
            try
            {
                RuleList.SelectedItem = editingSelection;
            }
            finally
            {
                _suppressRuleSelectionChange = false;
            }
            if (editingSelection != null)
            {
                RuleList.ScrollIntoView(editingSelection);
            }
        }

        internal static bool RequiresDiscardConfirmationForRuleSelection(
            bool editorDirty,
            string? editingRuleId,
            string? requestedRuleId) =>
            editorDirty &&
            !string.Equals(
                editingRuleId,
                requestedRuleId,
                StringComparison.OrdinalIgnoreCase);

        private void RuleList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (ShouldFocusRuleNameFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    Selected != null && RuleNameBox.IsEnabled) &&
                RuleNameBox.Focus())
            {
                RuleNameBox.SelectAll();
                e.Handled = true;
                return;
            }

            if (ShouldDeleteRuleFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    DeleteButton.IsEnabled))
            {
                e.Handled = true;
                Delete_Click(DeleteButton, e);
                RestoreRuleListFocusAfterKeyboardAction();
                return;
            }

            RuleListKeyboardAction action = ResolveRuleListKeyboardAction(
                e.Key,
                Keyboard.Modifiers,
                e.IsRepeat,
                PreviewButton.IsEnabled,
                ExecuteOnceButton.IsEnabled,
                EnableButton.IsEnabled,
                DisableButton.IsEnabled);
            if (action == RuleListKeyboardAction.None)
            {
                return;
            }

            e.Handled = true;
            switch (action)
            {
                case RuleListKeyboardAction.Preview:
                    Preview_Click(PreviewButton, e);
                    break;
                case RuleListKeyboardAction.ExecuteOnce:
                    ExecuteOnce_Click(ExecuteOnceButton, e);
                    break;
                case RuleListKeyboardAction.Enable:
                    Enable_Click(EnableButton, e);
                    break;
                case RuleListKeyboardAction.Disable:
                    Disable_Click(DisableButton, e);
                    break;
            }
            RestoreRuleListFocusAfterKeyboardAction();
        }

        private void RestoreRuleListFocusAfterKeyboardAction()
        {
            if (!ShouldRestoreRuleListFocusAfterKeyboardAction(
                    IsVisible,
                    RuleList.IsEnabled))
            {
                return;
            }

            if (Selected is UserRuleSummary selection)
            {
                RuleList.ScrollIntoView(selection);
            }
            RuleList.Focus();
        }

        internal static bool ShouldRestoreRuleListFocusAfterKeyboardAction(
            bool windowIsVisible,
            bool listIsEnabled) =>
            windowIsVisible && listIsEnabled;

        internal static string? ResolvePostDeleteRuleSelectionId(
            IReadOnlyList<string> orderedRuleIds,
            int deletedIndex)
        {
            if (deletedIndex < 0 ||
                deletedIndex >= orderedRuleIds.Count ||
                orderedRuleIds.Count <= 1)
            {
                return null;
            }

            int adjacentIndex = deletedIndex + 1 < orderedRuleIds.Count
                ? deletedIndex + 1
                : deletedIndex - 1;
            return orderedRuleIds[adjacentIndex];
        }

        internal static bool ShouldDeleteRuleFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool canDelete) =>
            key == Key.Delete &&
            modifiers == ModifierKeys.None &&
            !isRepeat &&
            canDelete;

        internal static bool ShouldFocusRuleNameFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool canEditSelectedRuleName) =>
            key == Key.F2 &&
            modifiers == ModifierKeys.None &&
            !isRepeat &&
            canEditSelectedRuleName;

        internal static RuleListKeyboardAction ResolveRuleListKeyboardAction(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool canPreview,
            bool canExecuteOnce,
            bool canEnable,
            bool canDisable)
        {
            if (key != Key.Enter || modifiers != ModifierKeys.None || isRepeat)
            {
                return RuleListKeyboardAction.None;
            }

            return (canPreview, canExecuteOnce, canEnable, canDisable) switch
            {
                (true, false, false, false) => RuleListKeyboardAction.Preview,
                (false, true, false, false) => RuleListKeyboardAction.ExecuteOnce,
                (false, false, true, false) => RuleListKeyboardAction.Enable,
                (false, false, false, true) => RuleListKeyboardAction.Disable,
                _ => RuleListKeyboardAction.None
            };
        }

        private void LoadSelectedEditor(UserRuleSummary summary)
        {
            if (!_mainWindow.TryGetUserRuleEditor(
                    summary.Id,
                    out UserRuleEditorData? editor) ||
                editor == null)
            {
                SetStatus("无法读取所选规则，列表已刷新。", isError: true);
                RefreshList();
                return;
            }
            LoadEditor(editor);
        }

        private void LoadEditor(UserRuleEditorData editor)
        {
            _editorRevision++;
            _suppressEditorChanges = true;
            try
            {
                _editingRuleId = editor.Id;
                RuleNameBox.Text = editor.Name;
                ExtensionsBox.Text = editor.Extensions;
                NameContainsBox.Text = editor.NameContains;
                CreatedDaysBox.Text = editor.CreatedWithinDays?.ToString() ?? string.Empty;
                ModifiedDaysBox.Text = editor.ModifiedWithinDays?.ToString() ?? string.Empty;
                ProjectMarkerCheckBox.IsChecked = editor.RequireTopLevelProjectMarker;
                ItemKindSelector.SelectedItem = ItemKindSelector.Items
                    .OfType<ItemKindChoice>()
                    .First(choice => choice.Value == editor.ItemKind);
                ActionSelector.SelectedItem = ActionSelector.Items
                    .OfType<ActionChoice>()
                    .First(choice => choice.Value == editor.ActionKind);
                ActionTargetBox.Text = editor.ActionTargetName;
                _editorDirty = false;
                UpdateActionTargetEditor();
                UpdateLifecycleButtons();
            }
            finally
            {
                _suppressEditorChanges = false;
            }
        }

        private static UserRuleEditorData NewEditorData() => new(
            Id: null,
            Name: "新规则",
            Extensions: string.Empty,
            NameContains: string.Empty,
            ItemKind: UserRuleItemKindFilter.Any,
            CreatedWithinDays: null,
            ModifiedWithinDays: null,
            RequireTopLevelProjectMarker: false,
            ActionKind: OrganizationRuleActionKind.SendToInbox,
            ActionTargetName: string.Empty);

        private void NewRule_Click(object sender, RoutedEventArgs e)
        {
            RuleList.SelectedItem = null;
            LoadEditor(NewEditorData());
            RuleNameBox.Focus();
            RuleNameBox.SelectAll();
            SetStatus("正在编辑新规则；保存后为草稿且不会自动执行。", isError: false);
        }

        private void EditorChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressEditorChanges)
            {
                return;
            }
            _editorDirty = true;
            _editorRevision++;
            UpdateLifecycleButtons();
            SetStatus("编辑内容尚未保存；保存后规则将回到草稿（禁用）。", isError: false);
        }

        private void ActionSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateActionTargetEditor();
            EditorChanged(sender, e);
        }

        internal static bool ShouldSaveDraftFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool hasUnsavedEditor) =>
            key == Key.S &&
            modifiers == ModifierKeys.Control &&
            !isRepeat &&
            hasUnsavedEditor;

        private void UpdateActionTargetEditor()
        {
            OrganizationRuleActionKind action = SelectedActionKind;
            bool needsTarget = action != OrganizationRuleActionKind.SendToInbox;
            ActionTargetBox.IsEnabled = needsTarget;
            ActionTargetLabel.Text = action switch
            {
                OrganizationRuleActionKind.AddToVirtualGroup => "虚拟分组名称",
                OrganizationRuleActionKind.AddTag => "标签名称",
                OrganizationRuleActionKind.SendToInbox => "目标（固定为待整理收件箱）",
                _ => "目标名称"
            };
            // 临时切换动作只禁用目标输入；保存收件箱动作时由 TryBuildEditor 忽略目标。
        }

        private OrganizationRuleActionKind SelectedActionKind =>
            (ActionSelector.SelectedItem as ActionChoice)?.Value ??
            OrganizationRuleActionKind.SendToInbox;

        private void SaveDraft_Click(object sender, RoutedEventArgs e)
        {
            if (!TryBuildEditor(out UserRuleEditorData? editor, out string validationError) ||
                editor == null)
            {
                SetStatus(validationError, isError: true);
                return;
            }

            if (!_mainWindow.TrySaveUserRule(
                    editor,
                    out string ruleId,
                    out string error))
            {
                SetStatus(error, isError: true);
                return;
            }

            _editorDirty = false;
            RefreshList(ruleId);
            SetStatus("规则已保存为草稿并保持禁用；请先逐项预览。", isError: false);
        }

        private bool TryBuildEditor(out UserRuleEditorData? editor, out string error)
        {
            editor = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(RuleNameBox.Text))
            {
                error = "规则名称不能为空。";
                return false;
            }
            if (!TryParseDays(CreatedDaysBox.Text, "创建日期", out int? createdDays, out error) ||
                !TryParseDays(ModifiedDaysBox.Text, "修改日期", out int? modifiedDays, out error))
            {
                return false;
            }

            UserRuleItemKindFilter itemKind =
                (ItemKindSelector.SelectedItem as ItemKindChoice)?.Value ??
                UserRuleItemKindFilter.Any;
            string target = SelectedActionKind == OrganizationRuleActionKind.SendToInbox
                ? string.Empty
                : ActionTargetBox.Text.Trim();
            editor = new UserRuleEditorData(
                _editingRuleId,
                RuleNameBox.Text.Trim(),
                ExtensionsBox.Text,
                NameContainsBox.Text,
                itemKind,
                createdDays,
                modifiedDays,
                ProjectMarkerCheckBox.IsChecked == true,
                SelectedActionKind,
                target);
            return true;
        }

        private static bool TryParseDays(
            string? text,
            string label,
            out int? value,
            out string error)
        {
            value = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return true;
            }
            if (!int.TryParse(text.Trim(), out int parsed) || parsed is < 1 or > 3650)
            {
                error = $"{label}天数必须是 1 到 3650 的整数，或留空表示不限制。";
                return false;
            }
            value = parsed;
            return true;
        }

        private async void Preview_Click(object sender, RoutedEventArgs e) =>
            await ReviewRuleAsync(RulePreviewPurpose.ConfirmPreview);

        private async void ExecuteOnce_Click(object sender, RoutedEventArgs e) =>
            await ReviewRuleAsync(RulePreviewPurpose.ExecuteOnce);

        internal async Task ReviewRuleAsync(RulePreviewPurpose purpose)
        {
            UserRuleSummary? rule = RequireSelection();
            if (rule == null || _closed || _reviewingRule || _editorDirty) return;
            long revision = _editorRevision;
            bool execute = purpose == RulePreviewPurpose.ExecuteOnce;

            if (!_mainWindow.CanReviewUserRule(out string error) ||
                !_mainWindow.TryBuildUserRulePreview(rule.Id, out var preview, out error) ||
                preview == null)
            {
                SetStatus(error, isError: true);
                return;
            }
            _reviewingRule = true;
            try
            {
                if (_showPreview(preview, purpose) != true)
                {
                    SetStatus(execute ? "已取消执行。" : "已取消预览确认。", isError: false);
                    return;
                }
                if (!StillReviewing(rule, revision, preview.Review.Definition)) return;
                if (execute)
                {
                    SetStatus("正在核对计划中的项目…", isError: false);
                    ExecuteOnceButton.IsEnabled = false;
                    bool verified = await _mainWindow.VerifyReviewedRuleFilesAsync(preview);
                    if (!StillReviewing(rule, revision, preview.Review.Definition)) return;
                    if (!verified)
                    {
                        SetStatus("项目已变化或暂时无法读取，请刷新桌面后重新预览。本次没有修改。", isError: true);
                        return;
                    }
                }
                bool succeeded = execute
                    ? _mainWindow.TryExecuteUserRuleOnce(rule.Id, preview, out error)
                    : _mainWindow.ConfirmReviewedRule(preview, out error);
                if (succeeded) RefreshList(rule.Id);
                SetStatus(!succeeded ? error : execute
                    ? "规则已按刚刚确认的当前预览执行一次；现在可以启用自动应用。"
                    : "已确认逐项预览；现在可以再次生成预览并执行一次。", isError: !succeeded);
            }
            finally
            {
                _reviewingRule = false;
                if (!_closed) UpdateLifecycleButtons();
            }
        }

        private bool StillReviewing(UserRuleSummary rule, long revision, UserRuleEditorData? definition)
        {
            if (_closed) return false;
            if (ReferenceEquals(rule, Selected) && revision == _editorRevision &&
                _mainWindow.TryGetUserRuleEditor(rule.Id, out var current) && current == definition)
                return true;
            SetStatus("所选规则或编辑内容已变化，请核对后重试。", isError: true);
            return false;
        }

        private void Enable_Click(object sender, RoutedEventArgs e)
        {
            UserRuleSummary? rule = RequireSelection();
            if (rule == null)
            {
                return;
            }
            long revision = _editorRevision;
            _mainWindow.TryGetUserRuleEditor(rule.Id, out var definition);
            if (_showConfirmation(
                    this,
                    $"启用“{rule.Name}”的自动应用？\n\n之后命中的新桌面项目会自动更新虚拟分组、标签或收件箱；不会移动、重命名或删除真实文件。",
                    "启用自动应用",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question,
                    MessageBoxResult.Cancel) != MessageBoxResult.OK || !StillReviewing(rule, revision, definition))
            {
                return;
            }
            if (!_mainWindow.TryEnableUserRule(rule.Id, out string error))
            {
                SetStatus(error, isError: true);
                return;
            }
            RefreshList(rule.Id);
            SetStatus("规则自动应用已启用。", isError: false);
        }

        private void Disable_Click(object sender, RoutedEventArgs e)
        {
            UserRuleSummary? rule = RequireSelection();
            if (rule == null)
            {
                return;
            }
            if (!_mainWindow.TryDisableUserRule(rule.Id, out string error))
            {
                SetStatus(error, isError: true);
                return;
            }
            RefreshList(rule.Id);
            SetStatus("规则自动应用已停用；已有虚拟整理结果保持不变。", isError: false);
        }

        private void DisableAllRules_Click(object sender, RoutedEventArgs e)
        {
            if (HasUnsavedRuleEditor(_editorDirty, _editingRuleId))
            {
                SetStatus("请先保存或重新选择规则，再停用全部自动应用规则。", isError: true);
                return;
            }

            string? selectedId = Selected?.Id;
            bool succeeded = _mainWindow.TryDisableAllUserRules(out string message);
            if (succeeded)
            {
                RefreshList(selectedId);
            }
            SetStatus(message, isError: false);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            UserRuleSummary? rule = RequireSelection();
            if (rule == null)
            {
                return;
            }
            long revision = _editorRevision;
            _mainWindow.TryGetUserRuleEditor(rule.Id, out var definition);
            if (_showConfirmation(
                    this,
                    $"删除规则“{rule.Name}”？\n\n规则创建的已有标签和虚拟布局不会被自动删除，真实文件也不会改变。",
                    "删除规则",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Warning,
                    MessageBoxResult.Cancel) != MessageBoxResult.OK || !StillReviewing(rule, revision, definition))
            {
                return;
            }

            string? nextSelectionId = ResolvePostDeleteRuleSelectionId(
                RuleList.Items
                    .Cast<UserRuleSummary>()
                    .Select(summary => summary.Id)
                    .ToList(),
                RuleList.SelectedIndex);
            if (!_mainWindow.TryDeleteUserRule(rule.Id, out string error))
            {
                SetStatus(error, isError: true);
                return;
            }
            RefreshList(nextSelectionId);
            SetStatus("规则已删除。", isError: false);
        }

        private void Export_Click(object sender, RoutedEventArgs e)
        {
            bool succeeded = _mainWindow.TryExportOrganizationData(this, out string message);
            SetStatus(message, isError: !succeeded);
        }

        private void Import_Click(object sender, RoutedEventArgs e)
        {
            if (_editorDirty)
            {
                SetStatus(
                    "请先按 Ctrl+S 保存当前规则编辑，或关闭窗口放弃修改，再导入规则。",
                    isError: true);
                RuleNameBox.Focus();
                return;
            }

            bool succeeded = _mainWindow.TryImportOrganizationData(this, out string message);
            if (succeeded)
            {
                RefreshList();
            }
            SetStatus(message, isError: !succeeded);
        }

        private UserRuleSummary? RequireSelection()
        {
            UserRuleSummary? rule = Selected;
            if (rule == null)
            {
                SetStatus("请先选择并保存一个规则。", isError: true);
            }
            return rule;
        }

        private void UpdateLifecycleButtons()
        {
            UserRuleSummary? selected = Selected;
            bool persistedSelection = selected != null &&
                string.Equals(selected.Id, _editingRuleId, StringComparison.OrdinalIgnoreCase);
            UserRuleLifecycle? lifecycle = persistedSelection ? selected!.Lifecycle : null;
            bool canRunLifecycleAction = persistedSelection && !_editorDirty;
            bool hasUnsavedEditor = HasUnsavedRuleEditor(
                _editorDirty,
                _editingRuleId);

            LifecycleText.Text = lifecycle.HasValue
                ? UserOrganizationRulePolicy.DescribeLifecycle(lifecycle.Value)
                : "尚未保存";
            SaveDraftButton.IsEnabled = hasUnsavedEditor;
            PreviewButton.IsEnabled = canRunLifecycleAction && lifecycle == UserRuleLifecycle.Draft;
            ExecuteOnceButton.IsEnabled = canRunLifecycleAction && lifecycle == UserRuleLifecycle.Previewed;
            EnableButton.IsEnabled = canRunLifecycleAction && lifecycle == UserRuleLifecycle.TrialApplied;
            DisableButton.IsEnabled = canRunLifecycleAction && lifecycle == UserRuleLifecycle.Enabled;
            DeleteButton.IsEnabled = persistedSelection;
            NewRuleButton.IsEnabled = !hasUnsavedEditor;
            ImportRulesButton.IsEnabled = !_editorDirty;
            int enabledCount = _mainWindow.GetEnabledUserRuleCount();
            DisableAllRulesButton.Content = $"全部停用 ({enabledCount})";
            DisableAllRulesButton.IsEnabled = enabledCount > 0 && !hasUnsavedEditor;
        }

        private void SetStatus(string? message, bool isError)
        {
            StatusText.Text = string.IsNullOrWhiteSpace(message) ? "操作未返回详细信息。" : message;
            StatusText.Foreground = isError
                ? new SolidColorBrush(Color.FromRgb(185, 28, 28))
                : new SolidColorBrush(Color.FromRgb(71, 85, 105));
        }

    }
}
