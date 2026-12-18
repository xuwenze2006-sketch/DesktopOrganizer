namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly Action<string> _writeClipboardText;

    private MenuItem CreateGroupTextListMenu(string groupId)
    {
        var menu = DesktopContextMenuAppearance.CreateItem("复制资料清单", "\uE8C8");
        menu.ToolTip = "按当前排列复制整个分组的文字清单，包含未滚动到的项目";
        menu.IsEnabled = false;
        foreach (GroupTextListFormat format in Enum.GetValues<GroupTextListFormat>())
        {
            var item = format switch
            {
                GroupTextListFormat.Checklist => DesktopContextMenuAppearance.CreateItem("待办清单（Markdown）", "\uE9D5"),
                GroupTextListFormat.Names => DesktopContextMenuAppearance.CreateItem("文件名（每行一项）", "\uE8A5"),
                _ => DesktopContextMenuAppearance.CreateItem("完整路径（每行一项）", "\uE71B")
            };
            item.Tag = format;
            item.Click += (_, _) => CopyGroupTextList(groupId, format);
            menu.Items.Add(item);
        }
        return menu;
    }

    private void UpdateGroupTextListMenu(MenuItem menu, string groupId)
    {
        var (_, items) = GetGroupTextListSnapshot(groupId);
        menu.IsEnabled = items.Count > 0;
        menu.Header = items.Count == 0 ? "复制资料清单（暂无项目）" : $"复制资料清单（{items.Count} 项）";
        foreach (MenuItem item in menu.Items)
        {
            bool paths = (GroupTextListFormat)item.Tag == GroupTextListFormat.Paths;
            item.IsEnabled = paths ? items.Any(entry => GroupTextListFormatter.IsCopyablePath(entry.FullPath)) : items.Count > 0;
            item.ToolTip = paths
                ? "每行一个完整路径；没有真实文件路径的系统项目会跳过"
                : "复制文字，不复制或移动文件";
        }
    }

    private (string Name, List<GroupVirtualItem> Items) GetGroupTextListSnapshot(string groupId)
    {
        GroupInfo? group = _appLayout.Groups.FirstOrDefault(candidate => candidate.Id == groupId);
        if (_isClosing || group == null || !_groupItemPanels.TryGetValue(groupId, out var panel))
        {
            return (string.Empty, []);
        }

        var members = new HashSet<string>(group.ItemNames, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<GroupVirtualItem>(members.Count);
        // 面板持有完整排序，不依赖已生成的可见图标，也不重新访问文件系统排序。
        foreach (string displayedName in panel.GetItemNamesSnapshot())
        {
            if (members.TryGetValue(displayedName, out string? name) && seen.Add(name) &&
                _desktopItems.TryGetValue(name, out string? path))
            {
                items.Add(new GroupVirtualItem(name, path));
            }
        }
        return (group.Name, items);
    }

    private void CopyGroupTextList(string groupId, GroupTextListFormat format)
    {
        if (_isClosing)
        {
            return;
        }
        var (name, items) = GetGroupTextListSnapshot(groupId);
        GroupTextList list = GroupTextListFormatter.Create(name, items, format);
        if (list.ItemCount == 0)
        {
            StatusText.Text = "此分组当前没有可复制的清单内容";
            return;
        }
        try
        {
            _writeClipboardText(list.Text);
            string kind = format switch
            {
                GroupTextListFormat.Checklist => "待办清单",
                GroupTextListFormat.Names => "文件名",
                _ => "完整路径"
            };
            StatusText.Text = $"已复制“{name}”的{kind}（{list.ItemCount} 项）" +
                (list.SkippedCount > 0 ? $"，已跳过 {list.SkippedCount} 项无可用路径的项目" : string.Empty);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            StatusText.Text = "剪贴板暂时不可用，请稍后重试复制资料清单";
        }
    }
}
