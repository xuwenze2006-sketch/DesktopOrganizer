namespace DesktopOrganizer;

/// <summary>同一入口目录内保留列表、选中行和滚动位置。导航或卡片结构变化时重新创建。</summary>
internal sealed class FolderPortalListView
{
    private readonly Func<PortalDirectoryEntry, ListBoxItem> _createRow;
    private readonly TextBlock _message = new()
    {
        FontSize = 10.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 34,
        TextTrimming = TextTrimming.CharacterEllipsis
    };
    private readonly Border _status = new()
    {
        Background = new SolidColorBrush(Color.FromRgb(255, 241, 214)),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 4, 7, 4),
        Margin = new Thickness(0, 0, 0, 6)
    };
    private readonly TextBlock _footer = new()
    {
        Foreground = WarmPaperTheme.MutedTextBrush, FontSize = 9.5,
        Margin = new Thickness(2, 5, 0, 0)
    };

    public Grid Body { get; } = new() { Margin = new Thickness(10, 0, 10, 10) };
    public ListBox List { get; }

    public FolderPortalListView(ListBox list, Func<PortalDirectoryEntry, ListBoxItem> createRow)
    {
        List = list;
        _createRow = createRow;
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _status.Child = _message;
        Grid.SetRow(list, 1);
        Grid.SetRow(_footer, 2);
        Body.Children.Add(_status);
        Body.Children.Add(list);
        Body.Children.Add(_footer);
    }

    public void Update(PortalReadResult? last, bool loading, string? error)
    {
        string? message = null;
        if (loading)
            message = last == null ? "正在读取文件夹内容…" : "正在刷新；当前仍显示上次成功内容…";
        else if (!string.IsNullOrWhiteSpace(error))
            message = last == null ? $"读取失败：{error}" : $"读取失败，以下为上次成功内容（已过期）：{error}";
        _message.Text = message;
        _message.ToolTip = message;
        _message.Foreground = message != null && !loading
            ? new SolidColorBrush(Color.FromRgb(151, 90, 32)) : WarmPaperTheme.MutedTextBrush;
        _status.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        _footer.Text = last == null ? "未读取 · F5 刷新"
            : $"{last.Entries.Count} 项" + (last.IsTruncated ? "（仅显示前 500 项）" : "") + " · F5 刷新";

        var entries = last?.Entries ?? Array.Empty<PortalDirectoryEntry>();
        if (entries.Count == 0)
        {
            List.Items.Clear();
            if (message == null)
                List.Items.Add(new ListBoxItem
                {
                    IsHitTestVisible = false, Focusable = false,
                    Content = new TextBlock
                    {
                        Text = "此文件夹为空", Foreground = WarmPaperTheme.MutedTextBrush,
                        Margin = new Thickness(8, 12, 8, 12), HorizontalAlignment = HorizontalAlignment.Center
                    }
                });
            return;
        }

        int first = 0;
        while (first < entries.Count && first < List.Items.Count && EntryAt(first) == entries[first]) first++;
        if (first == entries.Count && first == List.Items.Count) return;
        UpdateRows(entries, first);
    }

    private PortalDirectoryEntry? EntryAt(int index) =>
        ((ListBoxItem)List.Items[index]).Tag as PortalDirectoryEntry;

    private void UpdateRows(IReadOnlyList<PortalDirectoryEntry> entries, int first)
    {
        var selected = (List.SelectedItem as ListBoxItem)?.Tag as PortalDirectoryEntry;
        bool focused = List.IsKeyboardFocusWithin;
        var scroll = FindScrollViewer(List);
        int top = (int)(scroll?.VerticalOffset ?? 0);
        string? anchor = top < List.Items.Count ? EntryAt(top)?.FullPath : null;

        // 双击和菜单闭包捕获原条目。整条记录相等才能复用，不能仅替换 Tag。
        if (first < List.Items.Count)
        {
            var remaining = entries.Skip(first).ToHashSet();
            for (int i = List.Items.Count - 1; i >= first; i--)
                if (EntryAt(i) is not { } entry || !remaining.Contains(entry))
                    List.Items.RemoveAt(i);
        }
        for (int i = first; i < entries.Count; i++)
        {
            if (i == List.Items.Count) List.Items.Add(_createRow(entries[i]));
            else if (EntryAt(i) != entries[i]) List.Items.Insert(i, _createRow(entries[i]));
        }
        while (List.Items.Count > entries.Count) List.Items.RemoveAt(List.Items.Count - 1);

        if (selected != null)
        {
            int index = FindIndex(entries, selected.FullPath);
            List.SelectedIndex = index >= 0 && selected.IsSameItem(entries[index]) ? index : -1;
        }
        if (focused && !List.IsKeyboardFocusWithin) List.Focus();
        if (scroll != null && anchor != null)
        {
            int index = FindIndex(entries, anchor);
            scroll.ScrollToVerticalOffset(index < 0 ? top : index);
        }
    }

    private static int FindIndex(IReadOnlyList<PortalDirectoryEntry> entries, string path)
    {
        for (int i = 0; i < entries.Count; i++)
            if (string.Equals(entries[i].FullPath, path, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is ScrollViewer scroll) return scroll;
            if (FindScrollViewer(child) is { } nested) return nested;
        }
        return null;
    }
}
