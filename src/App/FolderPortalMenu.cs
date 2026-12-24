namespace DesktopOrganizer;

/// <summary>构造只读入口的两类菜单。界面只发出意图，执行前由宿主核验当前卡片与条目。</summary>
internal static class FolderPortalMenu
{
    public static ContextMenu ForEntry(bool directory, Action open, Action reveal, Action copy)
    {
        var menu = DesktopContextMenuAppearance.CreateMenu();
        menu.Items.Add(Command("打开", directory ? "\uE8DA" : "\uE8E5", open));
        menu.Items.Add(Command("在资源管理器中显示", "\uE838", reveal, "Shift+Enter"));
        menu.Items.Add(Command("复制路径", "\uE8C8", copy, "Ctrl+C"));
        return menu;
    }

    public static ContextMenu ForCard(FolderPortalInfo portal, bool editMode, Func<bool> isCurrent,
        Action openRoot, Action refresh, Action rename, Action<double, double> resize,
        Action toggleCollapsed, Action remove)
    {
        var menu = DesktopContextMenuAppearance.CreateMenu();
        System.Windows.Automation.AutomationProperties.SetName(menu, "只读文件夹入口");
        Action Guard(Action action) => () => { if (isCurrent()) action(); };
        menu.Items.Add(Command("在资源管理器中打开根目录", "\uE8DA", Guard(openRoot), tip: portal.RootPath));
        menu.Items.Add(Command("刷新入口", "\uE72C", Guard(refresh), "F5", "重新读取当前目录，读取失败时可再次手动刷新"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Command("重命名入口标题…", "\uE8AC", Guard(rename), tip: "修改卡片上显示的名称", enabled: editMode));

        var sizes = DesktopContextMenuAppearance.CreateItem("入口尺寸", "\uE9A6");
        sizes.IsEnabled = editMode;
        AddSize("紧凑", 300, 240);
        AddSize("标准", 340, 280);
        AddSize("宽大", 480, 400);
        menu.Items.Add(sizes);

        menu.Items.Add(portal.IsCollapsed
            ? Command("展开入口", "\uE70D", Guard(toggleCollapsed))
            : Command("收起入口", "\uE70E", Guard(toggleCollapsed)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Command("移除入口…", "\uE8DE", Guard(remove),
            tip: "从桌面移除这张卡片，保留文件夹和其中的内容", enabled: editMode));
        return menu;

        void AddSize(string label, int width, int height)
        {
            var item = new MenuItem
            {
                Header = $"{label} {width} × {height}",
                IsCheckable = true,
                IsChecked = Math.Abs(portal.Width - width) < 0.5 && Math.Abs(portal.Height - height) < 0.5
            };
            item.Click += (_, _) => { if (isCurrent()) resize(width, height); };
            sizes.Items.Add(item);
        }
    }

    private static MenuItem Command(string header, string icon, Action action, string gesture = "",
        string? tip = null, bool enabled = true)
    {
        var item = DesktopContextMenuAppearance.CreateItem(header, icon);
        item.IsEnabled = enabled;
        item.ToolTip = tip;
        item.InputGestureText = gesture;
        item.Click += (_, _) => action();
        return item;
    }
}
