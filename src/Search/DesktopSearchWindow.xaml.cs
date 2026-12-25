using System.Collections.ObjectModel;

namespace DesktopOrganizer
{
    internal enum DesktopSearchKeyboardAction
    {
        None,
        Locate,
        Open,
        Reveal,
        CopyPath
    }

    public partial class DesktopSearchWindow : Window
    {
        private readonly MainWindow _mainWindow;
        private readonly Action<string> _writeClipboardText;
        private readonly TimeProvider _timeProvider;
        private readonly Func<ModifierKeys> _readModifiers;
        private const int ResultBatchSize = 50;
        private readonly ObservableCollection<SearchListItem> _resultItems = new();
        private int _resultLimit = ResultBatchSize;
        private int _totalMatches;
        private string? _explicitSelectionDisplayName;
        private MainWindow.SearchTarget? _firstClick;
        private bool _isRefreshingResults;
        private bool _isCalculatorMode;
        private string? _calculationValue;

        private sealed record SmartViewChoice(DesktopSmartView View, string Name);

        private sealed record SearchListItem(DesktopSearchResult Result, MainWindow.SearchTarget Target)
        {
            public string DisplayName => Result.DisplayName;

            public string Summary
            {
                get
                {
                    var parts = new List<string>();
                    if (!string.IsNullOrWhiteSpace(Result.TypeDisplayName))
                    {
                        parts.Add(Result.TypeDisplayName);
                    }
                    if (!string.IsNullOrWhiteSpace(Result.GroupName))
                    {
                        parts.Add($"分组：{Result.GroupName}");
                    }
                    if (Result.Tags.Count > 0)
                    {
                        parts.Add($"标签：{string.Join("、", Result.Tags)}");
                    }
                    if (Result.IsPendingConfirmation)
                    {
                        parts.Add("待确认");
                    }
                    return parts.Count == 0 ? Result.Location : string.Join(" · ", parts);
                }
            }
        }

        internal DesktopSearchWindow(MainWindow mainWindow, Action<string>? writeClipboardText = null,
            TimeProvider? timeProvider = null, Func<ModifierKeys>? readModifiers = null,
            Action<DesktopSearchKeyboardAction, DesktopSearchResult, bool?>? runShellAction = null)
        {
            _mainWindow = mainWindow;
            _writeClipboardText = writeClipboardText ?? Clipboard.SetText;
            _timeProvider = timeProvider ?? TimeProvider.System;
            _readModifiers = readModifiers ?? (() => Keyboard.Modifiers);
            _runShellAction = runShellAction ?? mainWindow.RunSearchShellAction;
            Closed += (_, _) =>
            {
                _closed = true;
                CancelSearchAction();
            };
            InitializeComponent();
            ResultsList.ItemsSource = _resultItems;
            ViewSelector.ItemsSource = new[]
            {
                new SmartViewChoice(DesktopSmartView.All, "全部桌面项目"),
                new SmartViewChoice(DesktopSmartView.Unclassified, "未分类"),
                new SmartViewChoice(DesktopSmartView.RecentlyAdded, "近期新增"),
                new SmartViewChoice(DesktopSmartView.PendingConfirmation, "待确认"),
                new SmartViewChoice(DesktopSmartView.RecentlyMoved, "最近移动")
            };
            ViewSelector.SelectedIndex = 0;
            RefreshResults();
            Loaded += (_, _) => QueryBox.Focus();
        }

        private SearchListItem? Selected => ResultsList.SelectedItem as SearchListItem;

        private void DesktopSearchWindow_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (TryDismissFilters(e.Key))
            {
                e.Handled = true;
                return;
            }
            ModifierKeys modifiers = _readModifiers();
            if (e.Key == Key.F5 && modifiers == ModifierKeys.None && !_isCalculatorMode)
            {
                e.Handled = true;
                if (!e.IsRepeat) _ = RefreshFromDesktopAsync();
                return;
            }
            if (TryExecuteCalculatorShortcut(e.Key, modifiers, e.IsRepeat))
            {
                e.Handled = true;
                return;
            }

            if (ResolveKeyboardAction(e.Key, modifiers, e.IsRepeat) ==
                DesktopSearchKeyboardAction.CopyPath)
            {
                e.Handled = TryExecuteSelectedAction(DesktopSearchKeyboardAction.CopyPath);
                return;
            }

            if (!ShouldFocusQueryFromKeyboard(
                    e.Key,
                    modifiers,
                    e.IsRepeat) ||
                !QueryBox.Focus())
            {
                return;
            }

            QueryBox.SelectAll();
            e.Handled = true;
        }

        private void RefreshResults()
        {
            _resultLimit = ResultBatchSize;
            RefreshResultsCore(preserveViewport: false);
        }

        private void RefreshResultsCore(bool preserveViewport)
        {
            CancelSearchAction();
            ClearActionFeedback();
            string query = QueryBox.Text.TrimStart();
            _isCalculatorMode = query.StartsWith('=');
            CalculatorCard.Visibility = _isCalculatorMode ? Visibility.Visible : Visibility.Collapsed;
            SearchHeadingPanel.Visibility = _isCalculatorMode ? Visibility.Collapsed : Visibility.Visible;
            EmptyResultsCard.Visibility = Visibility.Collapsed;
            ResultsList.Visibility = _isCalculatorMode ? Visibility.Collapsed : Visibility.Visible;
            ResultActionPanel.Visibility = _isCalculatorMode ? Visibility.Collapsed : Visibility.Visible;
            ResultPagingPanel.Visibility = _isCalculatorMode ? Visibility.Collapsed : Visibility.Visible;
            ViewSelector.IsEnabled = !_isCalculatorMode;
            _calculationValue = null;
            CopyCalculationButton.IsEnabled = false;
            FilterButton.IsEnabled = !_isCalculatorMode;
            if (_isCalculatorMode)
            {
                FilterPopup.IsOpen = false;
                ActiveFilterPanel.Visibility = Visibility.Collapsed;
                SearchHelpText.Visibility = Visibility.Visible;
                _isRefreshingResults = true;
                try
                {
                    _resultItems.Clear();
                    ResultsList.ItemsSource = null;
                    ResultsList.SelectedIndex = -1;
                }
                finally
                {
                    _isRefreshingResults = false;
                }
                _explicitSelectionDisplayName = null;
                _totalMatches = 0;
                LoadMoreButton.Visibility = Visibility.Collapsed;
                LoadMoreButton.IsEnabled = false;
                RefreshCalculation(query[1..]);
                UpdateResultActionAvailability();
                return;
            }

            DesktopSearchIndex indexSnapshot = _mainWindow.GetLoadedDesktopSearchIndex();
            RefreshFilterChoices(indexSnapshot.GetFilterOptions());
            UpdateFilterSummary();
            var request = CurrentRequest();
            DesktopSearchPage page = indexSnapshot.SearchPage(request);
            List<SearchListItem> items = page.Items
                .Select(result => new SearchListItem(result, _mainWindow.CaptureSearchTarget(result.DisplayName)))
                .ToList();
            var previous = Selected;
            string? explicitSelectionDisplayName = _explicitSelectionDisplayName;
            int selectionIndex = ResolveRefreshedSelectionIndex(
                items.Select(item => item.DisplayName).ToList(),
                preserveViewport ? previous?.DisplayName : explicitSelectionDisplayName);
            // 翻页、刷新或展开筛选不是重新选择。查询改变时仍按排名推荐首项，但同名替换不得继承选择。
            bool outsideFirstPage = false;
            if (selectionIndex >= 0)
            {
                var next = items[selectionIndex];
                bool sameName = string.Equals(previous?.DisplayName, next.DisplayName, StringComparison.OrdinalIgnoreCase);
                outsideFirstPage = !preserveViewport && !sameName && page.HasMore && previous != null &&
                    explicitSelectionDisplayName != null &&
                    indexSnapshot.StillMatches(previous.Result, request, checkDisplayedFields: false);
                if (outsideFirstPage || ((sameName || preserveViewport && _resultItems.Count > 0) &&
                    previous?.Target.Matches(next.Target) != true)) selectionIndex = -1;
            }
            bool preservedExplicitSelection =
                explicitSelectionDisplayName is not null &&
                selectionIndex >= 0 &&
                items[selectionIndex].DisplayName.Equals(
                    explicitSelectionDisplayName,
                    StringComparison.OrdinalIgnoreCase);

            ScrollViewer? scroll = preserveViewport ? FindResultsScrollViewer(ResultsList) : null;
            double offset = scroll?.VerticalOffset ?? 0;
            _isRefreshingResults = true;
            try
            {
                if (ResultsList.ItemsSource == null)
                {
                    ResultsList.Items.Clear();
                    ResultsList.ItemsSource = _resultItems;
                }
                if (!preserveViewport) _resultItems.Clear();
                for (int index = 0; index < items.Count; index++)
                {
                    if (index >= _resultItems.Count) _resultItems.Add(items[index]);
                    else if (_resultItems[index].Result != items[index].Result ||
                             !_resultItems[index].Target.Matches(items[index].Target)) _resultItems[index] = items[index];
                }
                while (_resultItems.Count > items.Count) _resultItems.RemoveAt(_resultItems.Count - 1);
                ResultsList.SelectedIndex = selectionIndex;
                if (preservedExplicitSelection && !preserveViewport)
                {
                    ResultsList.ScrollIntoView(items[selectionIndex]);
                }
            }
            finally
            {
                _isRefreshingResults = false;
            }
            if (!preservedExplicitSelection)
            {
                _explicitSelectionDisplayName = null;
            }
            _totalMatches = page.TotalMatches;
            EmptyResultsCard.Visibility = page.TotalMatches == 0 ? Visibility.Visible : Visibility.Collapsed;
            ResultCountText.Text = page.HasMore ? $"已显示 {items.Count} / 共 {page.TotalMatches} 项" : $"共 {page.TotalMatches} 项";
            bool loadButtonHadFocus = LoadMoreButton.IsKeyboardFocusWithin;
            LoadMoreButton.Content = $"再显示 {Math.Min(ResultBatchSize, page.TotalMatches - items.Count)} 项";
            LoadMoreButton.IsEnabled = page.HasMore;
            LoadMoreButton.Visibility = page.HasMore ? Visibility.Visible : Visibility.Collapsed;
            if (loadButtonHadFocus && !page.HasMore)
            {
                if (selectionIndex >= 0) ResultsList.Focus();
                else QueryBox.Focus();
            }
            if (scroll != null)
            {
                ResultsList.UpdateLayout();
                scroll.ScrollToVerticalOffset(offset);
            }
            UpdateResultActionAvailability();
            if (outsideFirstPage)
                ShowActionProblem("原选择在后面的结果中。请点“再显示”或缩小范围后重新选择。");
            else if (selectionIndex < 0 && previous != null && items.Count > 0)
                ShowActionProblem("原选择已变化或不在结果中，请重新选择。");
        }

        private DesktopSearchRequest CurrentRequest() =>
            new(QueryBox.Text, (ViewSelector.SelectedItem as SmartViewChoice)?.View ?? DesktopSmartView.All,
                _timeProvider.GetUtcNow(), _resultLimit, Filters: SelectedFilters);

        private void LoadMore_Click(object sender, RoutedEventArgs e)
        {
            if (_isCalculatorMode || _resultItems.Count >= _totalMatches) return;
            _resultLimit = (int)Math.Min((long)_resultLimit + ResultBatchSize, _totalMatches);
            RefreshResultsCore(preserveViewport: true);
        }

        private static ScrollViewer? FindResultsScrollViewer(DependencyObject root)
        {
            for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, index);
                if (child is ScrollViewer scroll) return scroll;
                ScrollViewer? descendant = FindResultsScrollViewer(child);
                if (descendant != null) return descendant;
            }
            return null;
        }

        private void QueryBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshResults();

        private void QueryBox_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_isCalculatorMode)
            {
                e.Handled = TryExecuteCalculatorShortcut(e.Key, _readModifiers(), e.IsRepeat);
                return;
            }

            int direction = e.Key switch
            {
                Key.Up => -1,
                Key.Down => 1,
                _ => 0
            };
            if (direction != 0)
            {
                int nextIndex = GetNextSelectionIndex(
                    ResultsList.SelectedIndex,
                    ResultsList.Items.Count,
                    direction);
                if (nextIndex >= 0)
                {
                    ResultsList.SelectedIndex = nextIndex;
                    _explicitSelectionDisplayName = Selected?.DisplayName;
                    ResultsList.ScrollIntoView(ResultsList.Items[nextIndex]);
                    e.Handled = true;
                }
                return;
            }

            e.Handled = TryExecuteSelectedAction(
                ResolveKeyboardAction(e.Key, _readModifiers(), e.IsRepeat));
        }

        private void ResultsList_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // 在首尾行继续按方向键也表达了选择意图，即使 WPF 不触发 SelectionChanged。
            ModifierKeys modifiers = _readModifiers();
            if (modifiers == ModifierKeys.None &&
                e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
            {
                _explicitSelectionDisplayName = Selected?.DisplayName;
            }
            e.Handled = TryExecuteSelectedAction(
                ResolveKeyboardAction(e.Key, modifiers, e.IsRepeat));
        }

        private void ResultsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 1) _firstClick = null;
            if (e.ChangedButton == MouseButton.Left &&
                e.OriginalSource is DependencyObject source &&
                ItemsControl.ContainerFromElement(ResultsList, source) is ListBoxItem
                {
                    Content: SearchListItem item
                })
            {
                // 单击已选中的第一行不会改变选择，仍须记住用户明确点选的项目。
                if (e.ClickCount == 1) _firstClick = item.Target;
                _explicitSelectionDisplayName = item.DisplayName;
            }
        }

        private void ResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_isRefreshingResults)
            {
                CancelSearchAction();
                ClearActionFeedback();
                _explicitSelectionDisplayName = Selected?.DisplayName;
            }
            if (ResultActionPanel is not null)
            {
                UpdateResultActionAvailability();
            }
        }

        private void UpdateResultActionAvailability()
        {
            ResultActionPanel.IsEnabled = Selected is not null && !_refreshingDesktop && _verification == null;
            CopyPathButton.IsEnabled = CanCopyPath(Selected?.Result.Location);
        }

        private static bool CanCopyPath(string? location) =>
            !string.IsNullOrWhiteSpace(location) &&
            !ShellItemLocation.TryDecode(location, out _, out _) &&
            Path.IsPathFullyQualified(location);

        private void ViewSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoaded)
            {
                RefreshResults();
            }
        }

        private void Locate_Click(object sender, RoutedEventArgs e)
        {
            _ = TryExecuteSelectedAction(DesktopSearchKeyboardAction.Locate);
        }

        private void Open_Click(object sender, RoutedEventArgs e)
        {
            _ = TryExecuteSelectedAction(DesktopSearchKeyboardAction.Open);
        }

        private void Reveal_Click(object sender, RoutedEventArgs e)
        {
            _ = TryExecuteSelectedAction(DesktopSearchKeyboardAction.Reveal);
        }

        private void CopyPath_Click(object sender, RoutedEventArgs e)
        {
            _ = TryExecuteSelectedAction(DesktopSearchKeyboardAction.CopyPath);
        }

        private void CalculatorExample_Click(object sender, RoutedEventArgs e)
        {
            SetExampleQuery("= (128 + 36) / 4");
        }

        private void DateExample_Click(object sender, RoutedEventArgs e) => SetExampleQuery("= 日期 今天 + 30");

        private void DateDifferenceExample_Click(object sender, RoutedEventArgs e)
        {
            int year = _timeProvider.GetLocalNow().Year;
            SetExampleQuery($"= 日期 {year.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)}-12-31 - 今天");
        }

        private void SetExampleQuery(string query)
        {
            QueryBox.Text = query;
            QueryBox.Focus();
            QueryBox.CaretIndex = QueryBox.Text.Length;
        }

        private void RefreshCalculation(string expression)
        {
            DateOnly today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
            DesktopCalculation calculation = DesktopSearchCalculator.Evaluate(expression, today);
            _calculationValue = calculation.Value;
            CalculatorResultText.Text = calculation.Value ?? "—";
            CalculatorHintText.Text = calculation.Hint;
            CalculatorTitleText.Text = calculation.Title;
            CopyCalculationButton.IsEnabled = calculation.Value is not null;
            ResultCountText.Text = calculation.Title;
        }

        internal bool TryExecuteCalculatorShortcut(Key key, ModifierKeys modifiers, bool isRepeat)
        {
            bool copyGesture = (key == Key.Enter && modifiers == ModifierKeys.None) ||
                (key == Key.C && modifiers == (ModifierKeys.Control | ModifierKeys.Shift));
            if (!_isCalculatorMode || !copyGesture) return false;
            // 即使算式尚未完成或按键重复，也不让 Enter 落到隐藏的文件操作上。
            if (!isRepeat) CopyCalculationResult();
            return true;
        }

        private void CopyCalculation_Click(object sender, RoutedEventArgs e) => CopyCalculationResult();

        private void CopyCalculationResult()
        {
            if (!_isCalculatorMode) return;
            ClearActionFeedback();
            // 窗口可能跨午夜停留；复制前重新求值，让“今天”与本机日期一致。
            RefreshCalculation(QueryBox.Text.TrimStart()[1..]);
            if (_calculationValue is null) return;
            _mainWindow.BeginTextCopy();
            try
            {
                _writeClipboardText(_calculationValue);
                CopyFeedbackText.Text = "已复制计算结果。";
            }
            catch (ExternalException)
            {
                CopyFeedbackText.Text = "暂时无法复制结果，剪贴板可能正被占用，请稍后重试。";
            }
            CopyFeedbackText.Visibility = Visibility.Visible;
        }

        private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var row = e.OriginalSource is DependencyObject source
                ? ItemsControl.ContainerFromElement(ResultsList, source) as ListBoxItem : null;
            if (!ShouldLocateFromResultDoubleClick(
                    e.ChangedButton,
                    row != null))
            {
                return;
            }

            e.Handled = true;
            var firstClick = _firstClick;
            _firstClick = null;
            if (Selected is not { } selected || !ReferenceEquals(row?.Content, selected) ||
                firstClick?.Matches(selected.Target) == false)
            {
                ShowActionProblem("结果行已变化，请重新选择后再定位。");
                return;
            }
            Locate_Click(sender, e);
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        private void ClearActionFeedback()
        {
            if (LocateFeedbackCard is not null)
            {
                LocateFeedbackCard.Visibility = Visibility.Collapsed;
                LocateFeedbackText.Text = string.Empty;
            }
            if (CopyFeedbackText is not null)
            {
                CopyFeedbackText.Visibility = Visibility.Collapsed;
                CopyFeedbackText.Text = string.Empty;
            }
        }

        internal static bool ShouldCloseAfterAction(DesktopSearchKeyboardAction action) =>
            action == DesktopSearchKeyboardAction.Locate;

        internal static bool ShouldLocateFromResultDoubleClick(
            MouseButton changedButton,
            bool isResultItem) =>
            changedButton == MouseButton.Left && isResultItem;

        internal static DesktopSearchKeyboardAction ResolveKeyboardAction(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat)
        {
            if (isRepeat)
            {
                return DesktopSearchKeyboardAction.None;
            }

            if (key == Key.C && modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                return DesktopSearchKeyboardAction.CopyPath;
            }
            if (key != Key.Enter)
            {
                return DesktopSearchKeyboardAction.None;
            }

            return modifiers switch
            {
                ModifierKeys.None => DesktopSearchKeyboardAction.Locate,
                ModifierKeys.Control => DesktopSearchKeyboardAction.Open,
                ModifierKeys.Shift => DesktopSearchKeyboardAction.Reveal,
                _ => DesktopSearchKeyboardAction.None
            };
        }

        internal static bool ShouldFocusQueryFromKeyboard(
            Key key,
            ModifierKeys modifiers,
            bool isRepeat) =>
            key == Key.F &&
            modifiers == ModifierKeys.Control &&
            !isRepeat;

        internal static int GetNextSelectionIndex(
            int currentIndex,
            int itemCount,
            int direction)
        {
            if (itemCount <= 0)
            {
                return -1;
            }
            if (currentIndex < 0 || currentIndex >= itemCount)
            {
                return direction < 0 ? itemCount - 1 : 0;
            }
            return Math.Clamp(currentIndex + direction, 0, itemCount - 1);
        }

        internal static int ResolveRefreshedSelectionIndex(
            IReadOnlyList<string> displayNames,
            string? explicitSelectionDisplayName)
        {
            if (displayNames.Count == 0)
            {
                return -1;
            }
            if (explicitSelectionDisplayName is null)
            {
                return 0;
            }

            for (int index = 0; index < displayNames.Count; index++)
            {
                if (displayNames[index].Equals(
                        explicitSelectionDisplayName,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return index;
                }
            }
            return 0;
        }
    }
}
