namespace DesktopOrganizer
{
    public partial class DesktopSearchWindow
    {
        private DesktopSearchFilterOptions? _filterOptions;
        private bool _updatingFilters;

        private sealed record FilterChoice(string? Value, string Name, int Count = 0, bool Missing = false)
        {
            public string Summary => Missing ? $"{Name}（已不存在）" : Name;
            public string Display => Value is null ? Name : $"{Summary} · {Count} 项";
        }

        private DesktopSearchFilters SelectedFilters => new(
            (TypeFilterSelector.SelectedItem as FilterChoice)?.Value,
            (GroupFilterSelector.SelectedItem as FilterChoice)?.Value,
            (TagFilterSelector.SelectedItem as FilterChoice)?.Value);

        private void RefreshFilterChoices(DesktopSearchFilterOptions options)
        {
            if (ReferenceEquals(_filterOptions, options)) return;
            _updatingFilters = true;
            try
            {
                SetFilterChoices(TypeFilterSelector, options.Types, "全部类型");
                SetFilterChoices(GroupFilterSelector, options.Groups, "全部分组");
                SetFilterChoices(TagFilterSelector, options.Tags, "全部标签");
                _filterOptions = options;
            }
            finally { _updatingFilters = false; }
        }

        private static void SetFilterChoices(ComboBox selector, IReadOnlyList<DesktopSearchFilterOption> options, string allName)
        {
            var previous = selector.SelectedItem as FilterChoice;
            var choices = new List<FilterChoice> { new(null, allName) };
            choices.AddRange(options.Select(option => new FilterChoice(option.Value, option.Name, option.Count)));
            FilterChoice? selected = previous?.Value is null ? choices[0] : choices.Find(choice =>
                string.Equals(choice.Value, previous.Value, StringComparison.OrdinalIgnoreCase));
            if (selected is null)
            {
                selected = previous! with { Count = 0, Missing = true };
                choices.Add(selected);
            }
            selector.ItemsSource = choices;
            selector.SelectedItem = selected;
        }

        private void UpdateFilterSummary()
        {
            var parts = new List<string>();
            Add(TypeFilterSelector, "类型");
            Add(GroupFilterSelector, "分组");
            Add(TagFilterSelector, "标签");
            ActiveFilterText.Text = string.Join(" · ", parts);
            ActiveFilterText.ToolTip = ActiveFilterText.Text;
            ActiveFilterPanel.Visibility = parts.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            SearchHelpText.Visibility = parts.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            FilterButton.Content = parts.Count > 0 ? $"筛选 ({parts.Count})" : "筛选";
            ClearFiltersButton.IsEnabled = parts.Count > 0;
            ClearPopupFiltersButton.IsEnabled = parts.Count > 0;

            void Add(ComboBox selector, string label)
            {
                if (selector.SelectedItem is FilterChoice { Value: not null } choice)
                    parts.Add($"{label}：{choice.Summary}");
            }
        }

        private void FilterSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_updatingFilters) RefreshResults();
        }

        private void Filters_Click(object sender, RoutedEventArgs e)
        {
            if (FilterPopup.IsOpen) { FilterPopup.IsOpen = false; return; }
            // 打开时刷新整个快照，选项和结果使用同一版本；保留当前已显示范围。
            RefreshResultsCore(preserveViewport: true);
            FilterPopup.IsOpen = true;
        }

        private void ClearFilters_Click(object sender, RoutedEventArgs e)
        {
            _updatingFilters = true;
            try
            {
                TypeFilterSelector.SelectedIndex = 0;
                GroupFilterSelector.SelectedIndex = 0;
                TagFilterSelector.SelectedIndex = 0;
            }
            finally { _updatingFilters = false; }
            RefreshResults();
        }

        private void FilterPopup_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (TryDismissFilters(e.Key)) e.Handled = true;
        }

        private void FilterPopup_Opened(object? sender, EventArgs e) => TypeFilterSelector.Focus();

        internal static bool ShouldDismissFilters(Key key, bool isPopupOpen, bool isSelectorOpen) =>
            key == Key.Escape && isPopupOpen && !isSelectorOpen;

        private bool TryDismissFilters(Key key)
        {
            if (!ShouldDismissFilters(key, FilterPopup.IsOpen,
                    TypeFilterSelector.IsDropDownOpen || GroupFilterSelector.IsDropDownOpen || TagFilterSelector.IsDropDownOpen)) return false;
            FilterPopup.IsOpen = false;
            FilterButton.Focus();
            return true;
        }

        private void CloseFilters_Click(object sender, RoutedEventArgs e)
        {
            FilterPopup.IsOpen = false;
            FilterButton.Focus();
        }
    }
}
