namespace DesktopOrganizer;

public partial class MainWindow
{
    private FrameworkElement CreateFolderPortalNavigation(
        FolderPortalInfo portal,
        FolderPortalRuntimeState state)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (int direction in new[] { -1, 1 })
        {
            FolderPortalNavigationHistory.Visit? target = state.NavigationHistory.GetTarget(direction);
            string action = direction < 0 ? "后退" : "前进";
            string shortcut = direction < 0 ? "Alt+←" : "Alt+→";
            Button button = CreateFolderPortalHeaderButton(
                direction < 0 ? "←" : "→",
                target == null ? $"{action}（{shortcut}）：没有可回访目录" :
                    $"{action}（{shortcut}）：{FormatFolderPortalBreadcrumb(target.RelativePath)}",
                (_, _) => NavigateFolderPortalHistory(portal, direction));
            button.Name = direction < 0 ? "FolderPortalBackButton" : "FolderPortalForwardButton";
            button.IsEnabled = target != null;
            System.Windows.Automation.AutomationProperties.SetName(button, action);
            buttons.Children.Add(button);
        }
        row.Children.Add(buttons);

        string current = state.LastSuccessfulResult?.CurrentRelativePath ?? portal.CurrentRelativePath;
        var pathContent = new DockPanel();
        var arrow = new TextBlock { Text = " ▾", VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(arrow, Dock.Right);
        pathContent.Children.Add(arrow);
        pathContent.Children.Add(new TextBlock
        {
            Text = FormatFolderPortalBreadcrumb(current),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        var pathButton = new Button
        {
            Name = "FolderPortalBreadcrumbButton",
            Content = pathContent,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Height = 25,
            Margin = new Thickness(6, 0, 0, 0),
            Padding = new Thickness(5, 0, 5, 0),
            FontSize = 11,
            Foreground = WarmPaperTheme.SecondaryTextBrush,
            Background = WarmPaperTheme.SoftSurfaceBrush,
            BorderBrush = WarmPaperTheme.BorderBrush,
            IsEnabled = !string.IsNullOrEmpty(current),
            ToolTip = $"{Path.Combine(portal.RootPath, current)}\n点击路径，直接返回任一上级目录"
        };
        System.Windows.Automation.AutomationProperties.SetName(pathButton, "选择上级目录");
        var menu = DesktopContextMenuAppearance.CreateMenu();
        TrackGroupContextMenu(menu);
        foreach (string ancestor in GetFolderPortalAncestorPaths(current))
        {
            var item = new MenuItem
            {
                Header = new TextBlock
                {
                    Text = FormatFolderPortalBreadcrumb(ancestor),
                    MaxWidth = 420,
                    TextTrimming = TextTrimming.CharacterEllipsis
                },
                Tag = ancestor,
                ToolTip = Path.Combine(portal.RootPath, ancestor),
                IsEnabled = !string.Equals(ancestor, current, StringComparison.OrdinalIgnoreCase)
            };
            DesktopContextMenuAppearance.SetIcon(item, ancestor.Length == 0 ? "\uE80F" : "\uE8B7");
            item.Click += (_, _) => NavigateFolderPortalAncestor(portal, ancestor);
            menu.Items.Add(item);
        }
        pathButton.ContextMenu = menu;
        pathButton.Click += (_, _) => DesktopContextMenuAppearance.OpenBelow(menu, pathButton);
        Grid.SetColumn(pathButton, 1);
        row.Children.Add(pathButton);
        // 同目录刷新只需暂时禁用导航，控件和回访目标保持不变。
        row.IsEnabled = !state.IsLoading;
        return row;
    }

    private void NavigateFolderPortalHistory(FolderPortalInfo portal, int direction)
    {
        if (FindFolderPortalState(portal) is not { } state ||
            state.IsLoading || state.NavigationHistory.GetTarget(direction) is not { } target)
            return;
        StartFolderPortalRead(portal, target.RelativePath, preferredSelectionPath: null, target);
    }

    private static void RememberFolderPortalVisitSelection(FolderPortalRuntimeState state)
    {
        if (state.LastSuccessfulResult is not { } result) return;
        if (state.CurrentList != null)
            state.NavigationHistory.RememberSelection(result.CurrentRelativePath,
                (state.CurrentList.SelectedItem as ListBoxItem)?.Tag as PortalDirectoryEntry);
        else if (string.Equals(state.PendingSelectionRelativePath, result.CurrentRelativePath,
                     StringComparison.OrdinalIgnoreCase))
            state.NavigationHistory.RememberSelection(result.CurrentRelativePath,
                result.Entries.FirstOrDefault(entry => string.Equals(entry.FullPath,
                    state.PendingSelectionPath, StringComparison.OrdinalIgnoreCase)));
    }

    private void NavigateFolderPortalAncestor(FolderPortalInfo portal, string ancestor)
    {
        if (!IsCurrentFolderPortal(portal)) return;
        string current = portal.CurrentRelativePath;
        if (string.Equals(current, ancestor, StringComparison.OrdinalIgnoreCase) ||
            !GetFolderPortalAncestorPaths(current).Contains(ancestor, StringComparer.OrdinalIgnoreCase))
            return;
        string remainder = string.IsNullOrEmpty(ancestor) ? current : current[(ancestor.Length + 1)..];
        string branch = remainder.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        QueueFolderPortalRead(portal, ancestor, Path.Combine(portal.RootPath, ancestor, branch));
        // 路径菜单占用了键盘焦点；回到列表后，成功替换也会沿用现有焦点恢复。
        FindFolderPortalState(portal)?.CurrentList?.Focus();
    }

    internal static IReadOnlyList<string> GetFolderPortalAncestorPaths(string relativePath)
    {
        var paths = new List<string> { string.Empty };
        string ancestor = string.Empty;
        foreach (string part in relativePath.Split(
                     [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                     StringSplitOptions.RemoveEmptyEntries))
        {
            ancestor = Path.Combine(ancestor, part);
            paths.Add(ancestor);
        }
        return paths;
    }

    internal static int GetFolderPortalHistoryDirectionFromKeyboard(
        Key key, ModifierKeys modifiers, bool isRepeat) =>
        modifiers == ModifierKeys.Alt && !isRepeat
            ? key switch { Key.Left => -1, Key.Right => 1, _ => 0 }
            : 0;
}
