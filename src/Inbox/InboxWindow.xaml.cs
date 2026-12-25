namespace DesktopOrganizer
{
    internal enum InboxKeyboardAction
    {
        None,
        AcceptSuggestion,
        LeaveOnDesktop,
        Defer
    }

    public partial class InboxWindow : Window
    {
        private const string UnsavedTagEditorMessage =
            "标签尚未保存；请按 Ctrl+S 保存，或点击“放弃修改”后继续。";

        private readonly MainWindow _mainWindow;
        private string _loadedTagEditorText = string.Empty;
        private bool _suppressInboxSelectionChange;
        private List<InboxListItemView> _acceptedSelection = [];

        internal InboxWindow(MainWindow mainWindow)
        {
            _mainWindow = mainWindow;
            InitializeComponent();
            TagEditorBox.TextChanged += (_, _) => UpdateDiscardTagsAvailability();
            Refresh();
        }

        private InboxListItemView? Selected => InboxList.SelectedItems.Count == 1
            ? InboxList.SelectedItem as InboxListItemView
            : null;

        private List<InboxListItemView> GetSelectedItemsInDisplayOrder()
        {
            var selectedItems = InboxList.SelectedItems.Cast<InboxListItemView>().ToHashSet();
            return InboxList.Items.Cast<InboxListItemView>().Where(selectedItems.Contains).ToList();
        }

        private void Refresh(
            string? selectedName = null,
            int? fallbackIndex = null,
            IReadOnlyList<string>? previousDisplayOrder = null)
        {
            string? selectedManualGroupId =
                (ManualGroupSelector.SelectedItem as ManualGroupChoice)?.Id;
            List<InboxListItemView> items = _mainWindow.GetInboxItems().ToList();
            _suppressInboxSelectionChange = true;
            try
            {
                InboxList.ItemsSource = items;
                if (previousDisplayOrder != null)
                {
                    selectedName = ResolvePostBulkActionSelectionName(
                        previousDisplayOrder,
                        fallbackIndex ?? -1,
                        items.Select(item => item.DisplayName).ToList());
                    fallbackIndex = 0;
                }
                int selectedIndex = items.FindIndex(item =>
                    item.DisplayName.Equals(selectedName, StringComparison.OrdinalIgnoreCase));
                InboxList.SelectedIndex = selectedIndex >= 0
                    ? selectedIndex
                    : ResolvePostActionSelectionIndex(
                        fallbackIndex ?? 0,
                        items.Count);
            }
            finally
            {
                _suppressInboxSelectionChange = false;
            }
            List<ManualGroupChoice> groups = _mainWindow.GetManualInboxGroups().ToList();
            ManualGroupSelector.ItemsSource = groups;
            ManualGroupSelector.SelectedIndex = FindManualGroupSelectionIndex(
                groups,
                selectedManualGroupId);
            int bulkAcceptCount = _mainWindow.GetPendingReliableInboxSuggestionCount();
            AcceptAllReliableButton.Content = $"接受全部可靠建议 ({bulkAcceptCount})";
            AcceptAllReliableButton.IsEnabled = bulkAcceptCount > 0;
            UpdateButtons();
        }

        private void InboxList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressInboxSelectionChange)
            {
                return;
            }

            if (HasUnsavedTagEditorText(_loadedTagEditorText, TagEditorBox.Text))
            {
                _suppressInboxSelectionChange = true;
                try
                {
                    InboxList.SelectedItems.Clear();
                    foreach (InboxListItemView item in _acceptedSelection)
                        InboxList.SelectedItems.Add(item);
                }
                finally
                {
                    _suppressInboxSelectionChange = false;
                }

                StatusText.Text = UnsavedTagEditorMessage;
                TagEditorBox.Focus();
                return;
            }

            UpdateButtons();
        }

        private void InboxList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (ShouldFocusTagsFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    TagEditorBox.IsEnabled) &&
                TagEditorBox.Focus())
            {
                TagEditorBox.SelectAll();
                e.Handled = true;
                return;
            }

            if (ShouldAcceptAllReliableFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat,
                    AcceptAllReliableButton.IsEnabled))
            {
                e.Handled = true;
                AcceptAllReliable_Click(AcceptAllReliableButton, e);
                return;
            }

            e.Handled = TryExecuteKeyboardAction(
                ResolveKeyboardAction(e.Key, Keyboard.Modifiers, e.IsRepeat));
        }

        private void TagEditorBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!ShouldSaveTagsFromKeyboard(
                    e.Key,
                    Keyboard.Modifiers,
                    e.IsRepeat))
            {
                return;
            }

            e.Handled = true;
            SaveTags_Click(sender, e);
        }

        private void UpdateButtons()
        {
            _acceptedSelection = InboxList.SelectedItems.Cast<InboxListItemView>().ToList();
            int selectedCount = _acceptedSelection.Count;
            InboxListItemView? selected = Selected;
            AcceptButton.IsEnabled = selected?.CanAccept == true;
            LeaveButton.IsEnabled = selected != null;
            DeferButton.IsEnabled = selected != null;
            MoveToManualGroupButton.IsEnabled = selectedCount > 0 && ManualGroupSelector.Items.Count > 0;
            MoveToManualGroupButton.Content = selectedCount > 1
                ? $"加入手工分组 ({selectedCount})"
                : "加入手工分组";
            SelectionSummaryText.Text = selectedCount > 1
                ? $"共 {InboxList.Items.Count} 项 · 已选 {selectedCount} 项，可批量加入手工分组；单项操作和标签编辑暂不可用。"
                : $"共 {InboxList.Items.Count} 项 · 已选 {selectedCount} 项 · Ctrl / Shift 多选后可批量归组";
            SaveTagsButton.IsEnabled = selected != null;
            TagEditorBox.IsEnabled = selected != null;
            _loadedTagEditorText = selected?.TagsText ?? string.Empty;
            TagEditorBox.Text = _loadedTagEditorText;
            UpdateDiscardTagsAvailability();
            if (InboxList.Items.Count == 0)
            {
                StatusText.Text = "当前没有待整理项目。";
            }
            else if (string.Equals(
                         StatusText.Text,
                         UnsavedTagEditorMessage,
                         StringComparison.Ordinal))
            {
                StatusText.Text = string.Empty;
            }
        }

        private void Accept_Click(object sender, RoutedEventArgs e) =>
            ExecuteSelectedAction(InboxKeyboardAction.AcceptSuggestion);

        private void AcceptAllReliable_Click(object sender, RoutedEventArgs e)
        {
            if (TryBlockActionForUnsavedTags())
            {
                return;
            }

            List<InboxListItemView> displayedItems = InboxList.Items
                .Cast<InboxListItemView>()
                .ToList();
            List<InboxListItemView> selectedItems = GetSelectedItemsInDisplayOrder();
            List<string> previousDisplayOrder = displayedItems
                .Select(item => item.DisplayName)
                .ToList();
            int selectedIndex = InboxList.SelectedIndex;
            _ = _mainWindow.TryAcceptPendingReliableInboxSuggestions(displayedItems, out string message);
            Refresh(
                fallbackIndex: selectedIndex,
                previousDisplayOrder: previousDisplayOrder);
            RestoreRemainingBatchSelection(selectedItems);
            StatusText.Text = message;
        }

        private void Leave_Click(object sender, RoutedEventArgs e) =>
            ExecuteSelectedAction(InboxKeyboardAction.LeaveOnDesktop);

        private void Defer_Click(object sender, RoutedEventArgs e) =>
            ExecuteSelectedAction(InboxKeyboardAction.Defer);

        private void SaveTags_Click(object sender, RoutedEventArgs e)
        {
            InboxListItemView? selected = Selected;
            if (selected == null)
            {
                StatusText.Text = "请先选择一个待整理项目。";
                return;
            }

            string selectedName = selected.DisplayName;
            int selectedIndex = InboxList.SelectedIndex;
            bool editorDirty = HasUnsavedTagEditorText(
                _loadedTagEditorText,
                TagEditorBox.Text);
            bool succeeded = _mainWindow.TrySetInboxItemTags(
                selected,
                TagEditorBox.Text,
                out string message);
            if (succeeded)
            {
                Refresh(selectedName);
            }
            else if (!editorDirty)
            {
                Refresh(selectedName, selectedIndex);
            }

            InboxListItemView? refreshedSelection = Selected;
            if (ShouldReturnFocusToInboxList(
                    succeeded || !editorDirty,
                    refreshedSelection != null))
            {
                InboxList.ScrollIntoView(refreshedSelection);
                InboxList.Focus();
            }
            else if (!succeeded && TagEditorBox.IsEnabled)
            {
                TagEditorBox.Focus();
            }
            StatusText.Text = message;
        }

        private void UpdateDiscardTagsAvailability() =>
            DiscardTagsButton.IsEnabled = Selected != null &&
                HasUnsavedTagEditorText(_loadedTagEditorText, TagEditorBox.Text);

        private void DiscardTags_Click(object sender, RoutedEventArgs e)
        {
            InboxListItemView? selected = Selected;
            if (selected == null ||
                !HasUnsavedTagEditorText(_loadedTagEditorText, TagEditorBox.Text))
            {
                return;
            }

            // 重新读取已保存内容，也让保存失败后留下的过期项目恢复到当前状态。
            List<string> previousDisplayOrder = InboxList.Items
                .Cast<InboxListItemView>()
                .Select(item => item.DisplayName)
                .ToList();
            Refresh(
                fallbackIndex: InboxList.SelectedIndex,
                previousDisplayOrder: previousDisplayOrder);
            if (Selected is { } refreshedSelection)
            {
                InboxList.ScrollIntoView(refreshedSelection);
                InboxList.Focus();
            }
            StatusText.Text = InboxList.Items.Count == 0
                ? "已放弃未保存的标签修改；当前没有待整理项目。"
                : "已放弃未保存的标签修改，可以继续审阅。";
        }

        private void MoveToManualGroup_Click(object sender, RoutedEventArgs e)
        {
            List<InboxListItemView> selectedItems = GetSelectedItemsInDisplayOrder();
            ManualGroupChoice? group = ManualGroupSelector.SelectedItem as ManualGroupChoice;
            if (selectedItems.Count == 0 || group == null)
            {
                StatusText.Text = "请先选择待整理项目和一个手工分组。";
                return;
            }

            if (TryBlockActionForUnsavedTags())
            {
                return;
            }

            int selectedIndex = InboxList.SelectedIndex;
            List<string> previousDisplayOrder = InboxList.Items.Cast<InboxListItemView>()
                .Select(item => item.DisplayName).ToList();
            string message;
            bool currentTarget = _mainWindow.GetManualInboxGroups().Contains(group);
            if (currentTarget && selectedItems.Count == 1)
            {
                InboxListItemView selected = selectedItems[0];
                bool succeeded = _mainWindow.TryValidateInboxReview(selected, checkSuggestion: false, out message) &&
                    _mainWindow.TryMoveInboxItemToManualGroup(
                        selected.DisplayName, group.Id, selected.ExpectedIdentity, out message);
                Refresh(succeeded ? null : selected.DisplayName, selectedIndex);
            }
            else
            {
                if (currentTarget) _ = _mainWindow.TryMoveInboxItemsToManualGroup(selectedItems, group.Id, out message);
                else message = "目标手工分组已变化，请核对分组后重试。";
                Refresh(fallbackIndex: selectedIndex, previousDisplayOrder: previousDisplayOrder);
                RestoreRemainingBatchSelection(selectedItems);
            }
            if (InboxList.SelectedItem != null)
            {
                InboxList.ScrollIntoView(InboxList.SelectedItem);
                InboxList.Focus();
            }
            StatusText.Text = message;
        }

        private void RestoreRemainingBatchSelection(IReadOnlyList<InboxListItemView> previousSelection)
        {
            var names = previousSelection.Select(item => item.DisplayName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            List<InboxListItemView> survivors = InboxList.Items.Cast<InboxListItemView>()
                .Where(item => names.Contains(item.DisplayName)).ToList();
            if (survivors.Count == 0) return;
            _suppressInboxSelectionChange = true;
            try
            {
                InboxList.SelectedItems.Clear();
                foreach (InboxListItemView item in survivors) InboxList.SelectedItems.Add(item);
            }
            finally { _suppressInboxSelectionChange = false; }
            UpdateButtons();
        }

        private delegate bool InboxAction(
            string displayName, DesktopItemIdentityInfo expectedIdentity, out string message);

        private bool TryExecuteKeyboardAction(InboxKeyboardAction action)
        {
            if (Selected == null || action == InboxKeyboardAction.None)
            {
                return false;
            }

            ExecuteSelectedAction(action);
            return true;
        }

        internal static InboxKeyboardAction ResolveKeyboardAction(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat)
        {
            if (key != Key.Enter || isRepeat)
            {
                return InboxKeyboardAction.None;
            }

            return modifiers switch
            {
                ModifierKeys.None => InboxKeyboardAction.AcceptSuggestion,
                ModifierKeys.Control => InboxKeyboardAction.LeaveOnDesktop,
                ModifierKeys.Shift => InboxKeyboardAction.Defer,
                _ => InboxKeyboardAction.None
            };
        }

        internal static bool ShouldSaveTagsFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat) =>
            key == Key.S &&
            modifiers == ModifierKeys.Control &&
            !isRepeat;

        internal static bool ShouldFocusTagsFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool canEditTags) =>
            key == Key.F2 &&
            modifiers == ModifierKeys.None &&
            !isRepeat &&
            canEditTags;

        internal static bool ShouldReturnFocusToInboxList(
            bool listRefreshed,
            bool hasSelection) =>
            listRefreshed && hasSelection;

        internal static bool HasUnsavedTagEditorText(
            string? loadedText,
            string? currentText) =>
            !string.Equals(
                loadedText ?? string.Empty,
                currentText ?? string.Empty,
                StringComparison.Ordinal);

        private bool TryBlockActionForUnsavedTags()
        {
            if (!HasUnsavedTagEditorText(_loadedTagEditorText, TagEditorBox.Text))
            {
                return false;
            }

            StatusText.Text = UnsavedTagEditorMessage;
            TagEditorBox.Focus();
            return true;
        }

        private void InboxWindow_Closing(
            object? sender,
            System.ComponentModel.CancelEventArgs e)
        {
            bool editorDirty = HasUnsavedTagEditorText(
                _loadedTagEditorText,
                TagEditorBox.Text);
            if (!editorDirty)
            {
                return;
            }

            MessageBoxResult confirmation = MessageBox.Show(
                this,
                "标签编辑内容尚未保存。关闭窗口并放弃这些修改？",
                "放弃未保存标签",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Cancel);
            e.Cancel = ShouldCancelCloseWithUnsavedTags(editorDirty, confirmation);
            if (e.Cancel)
            {
                StatusText.Text = UnsavedTagEditorMessage;
                TagEditorBox.Focus();
            }
        }

        internal static bool ShouldCancelCloseWithUnsavedTags(
            bool editorDirty,
            MessageBoxResult confirmation) =>
            editorDirty && confirmation != MessageBoxResult.OK;

        internal static int FindManualGroupSelectionIndex(
            IReadOnlyList<ManualGroupChoice> groups,
            string? selectedGroupId)
        {
            ArgumentNullException.ThrowIfNull(groups);
            if (!string.IsNullOrWhiteSpace(selectedGroupId))
            {
                for (int index = 0; index < groups.Count; index++)
                {
                    if (string.Equals(
                            groups[index].Id,
                            selectedGroupId,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return index;
                    }
                }
            }

            return groups.Count > 0 ? 0 : -1;
        }

        internal static int ResolvePostActionSelectionIndex(
            int previousIndex,
            int itemCount) =>
            itemCount > 0
                ? Math.Clamp(previousIndex, 0, itemCount - 1)
                : -1;

        internal static string? ResolvePostBulkActionSelectionName(
            IReadOnlyList<string> previousDisplayOrder,
            int selectedIndex,
            IReadOnlyList<string> remainingDisplayNames)
        {
            if (selectedIndex < 0 || selectedIndex >= previousDisplayOrder.Count)
            {
                return null;
            }

            var remainingNames = new HashSet<string>(
                remainingDisplayNames,
                StringComparer.OrdinalIgnoreCase);
            for (int index = selectedIndex; index < previousDisplayOrder.Count; index++)
            {
                if (remainingNames.Contains(previousDisplayOrder[index]))
                {
                    return previousDisplayOrder[index];
                }
            }
            for (int index = selectedIndex - 1; index >= 0; index--)
            {
                if (remainingNames.Contains(previousDisplayOrder[index]))
                {
                    return previousDisplayOrder[index];
                }
            }
            return null;
        }

        internal static bool ShouldAcceptAllReliableFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat,
            bool canAcceptAll) =>
            key == Key.Enter &&
            modifiers == (ModifierKeys.Control | ModifierKeys.Shift) &&
            !isRepeat &&
            canAcceptAll;

        private void RunSelectedAction(InboxAction action, bool checkSuggestion)
        {
            InboxListItemView? selected = Selected;
            if (selected == null)
            {
                StatusText.Text = "请先选择一个待整理项目。";
                return;
            }

            if (TryBlockActionForUnsavedTags())
            {
                return;
            }

            int selectedIndex = InboxList.SelectedIndex;
            bool succeeded = _mainWindow.TryValidateInboxReview(selected, checkSuggestion, out string message) &&
                action(selected.DisplayName, selected.ExpectedIdentity, out message);
            if (succeeded)
            {
                StatusText.Text = message;
                Refresh(fallbackIndex: selectedIndex);
            }
            else
            {
                Refresh(selected.DisplayName, selectedIndex);
                StatusText.Text = message;
            }
        }

        private void ExecuteSelectedAction(InboxKeyboardAction action)
        {
            InboxAction? selectedAction = action switch
            {
                InboxKeyboardAction.AcceptSuggestion => _mainWindow.TryAcceptInboxSuggestion,
                InboxKeyboardAction.LeaveOnDesktop => _mainWindow.TryLeaveInboxItemOnDesktop,
                InboxKeyboardAction.Defer => _mainWindow.TryDeferInboxItem,
                _ => null
            };
            if (selectedAction != null)
            {
                RunSelectedAction(selectedAction, checkSuggestion: action == InboxKeyboardAction.AcceptSuggestion);
            }
        }

    }
}
