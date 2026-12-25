using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupRefreshTests
{
    public TestContext TestContext { get; set; } = null!;

    [STATestMethod]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(5)]
    public void Rebuild_KnownTypesAvoidRepeatedFileSystemQueries(int sortMode)
    {
        int queries = 0;
        var types = new DesktopItemTypeLookup(_ => { queries++; return false; }, _ => { queries++; return false; });
        using var fixture = new Fixture(types);
        var known = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 1000; index++)
        {
            string name = $"Item{index:D4}.txt";
            string path = Path.Combine(fixture.Root, name);
            fixture.AddItem(name, path);
            known[path] = index % 10 == 0;
        }
        fixture.Group.SortMode = (GroupSortMode)sortMode;
        fixture.Rebuild();
        int fallbackQueries = queries;
        Assert.IsGreaterThanOrEqualTo(1000, fallbackQueries, "没有扫描类型时应查询文件系统。");

        types.ReplaceSnapshot(known);
        queries = 0;
        fixture.Rebuild();
        FrameworkElement visual = fixture.Visual;
        fixture.Rebuild();

        Assert.AreEqual(0, queries, "分组指纹和排序应复用已读取的文件类型。");
        Assert.AreSame(visual, fixture.Visual);
        Assert.HasCount(1000, fixture.Panel.GetItemNamesSnapshot());
        TestContext.WriteLine($"1000 项分组刷新，排序 {sortMode}：未知类型回退 {fallbackQueries} 次查询；已知类型连续两次刷新 {queries} 次查询。");
    }

    [STATestMethod]
    [DataRow(0, "zeta.txt,beta.bin,folder,alpha.txt,shell folder,shell item,missing.txt")]
    [DataRow(1, "alpha.txt,beta.bin,folder,missing.txt,shell folder,shell item,zeta.txt")]
    [DataRow(2, "folder,shell folder,beta.bin,shell item,alpha.txt,missing.txt,zeta.txt")]
    [DataRow(3, "folder,alpha.txt,beta.bin,zeta.txt,missing.txt,shell folder,shell item")]
    [DataRow(4, "folder,alpha.txt,beta.bin,zeta.txt,missing.txt,shell folder,shell item")]
    [DataRow(5, "folder,shell folder,alpha.txt,beta.bin,missing.txt,shell item,zeta.txt")]
    public void Rebuild_PreservesSortOrderAndReusesStableGroup(int sortMode, string expected)
    {
        using var fixture = new Fixture();
        fixture.SeedSortItems();
        fixture.Group.SortMode = (GroupSortMode)sortMode;
        fixture.Group.ItemNames.Add("not in snapshot");

        fixture.Rebuild();

        CollectionAssert.AreEqual(expected.Split(','), fixture.Panel.GetItemNamesSnapshot().ToArray());
        Assert.IsFalse(fixture.Group.ItemNames.Contains("not in snapshot"));
        FrameworkElement visual = fixture.Visual;
        VirtualizingGroupPanel panel = fixture.Panel;
        fixture.Rebuild();
        Assert.AreSame(visual, fixture.Visual);
        Assert.AreSame(panel, fixture.Panel);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Rebuild_ResortsAfterFileTimeChangesOnTheNextRefresh(bool creation)
    {
        using var fixture = new Fixture();
        fixture.SeedSortItems();
        fixture.Group.SortMode = creation ? GroupSortMode.CreatedTime : GroupSortMode.ModifiedTime;
        fixture.Rebuild();
        FrameworkElement before = fixture.Visual;
        Assert.AreEqual("folder", fixture.Panel.GetItemNamesSnapshot()[0]);

        string path = fixture.Items["zeta.txt"];
        DateTime changed = new(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        if (creation) File.SetCreationTimeUtc(path, changed);
        else File.SetLastWriteTimeUtc(path, changed);
        fixture.Rebuild();

        Assert.AreNotSame(before, fixture.Visual);
        Assert.AreEqual("zeta.txt", fixture.Panel.GetItemNamesSnapshot()[0]);
        FrameworkElement after = fixture.Visual;
        fixture.Rebuild();
        Assert.AreSame(after, fixture.Visual);
    }

    [STATestMethod]
    public void Rebuild_RefreshesChangedPathsEvenWhenNamesAndOrderMatch()
    {
        using var fixture = new Fixture();
        fixture.AddItem("same.txt", Path.Combine(fixture.Root, "old.txt"));
        fixture.Rebuild();
        FrameworkElement before = fixture.Visual;

        string newPath = Path.Combine(fixture.Root, "new.txt");
        fixture.Items["same.txt"] = newPath;
        fixture.Rebuild();

        Assert.AreNotSame(before, fixture.Visual);
        Assert.IsTrue(fixture.Panel.MatchesItems([new GroupVirtualItem("same.txt", newPath)]));
    }

    [STATestMethod]
    public void Rebuild_ReplacesGroupWithAnUnstableDragPanel()
    {
        using var fixture = new Fixture();
        fixture.AddItem("same.txt", Path.Combine(fixture.Root, "same.txt"));
        fixture.Rebuild();
        FrameworkElement before = fixture.Visual;
        // 用轻量控件模拟面板的真实拖拽抑制，无需图标加载或窗口显示。
        var dragPanel = new VirtualizingGroupPanel(
            [new GroupVirtualItem("same.txt", fixture.Items["same.txt"])],
            _ => new Border(), _ => { }, 1, 80, 80, 0);
        dragPanel.Measure(new Size(80, 80));
        Assert.IsTrue(dragPanel.DetachForDrag((FrameworkElement)dragPanel.Children[0]));
        fixture.Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels")[fixture.Group.Id] = dragPanel;

        fixture.Rebuild();

        Assert.AreNotSame(before, fixture.Visual);
        Assert.IsTrue(fixture.Panel.IsStable);
        CollectionAssert.AreEqual(new[] { "same.txt" }, fixture.Panel.GetItemNamesSnapshot().ToArray());
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CachedGroupMenu_UpdatesMainGroupToggleWhenAnotherGroupChangesRole(bool hasMainGroup)
    {
        using var fixture = new Fixture();
        fixture.Group.DesktopRole = DesktopZoneRole.Other;
        fixture.Group.IsSizeLocked = false;
        var other = new GroupInfo
        {
            Id = "other-group", Name = "另一个分组", IsCollapsed = true, IsSizeLocked = hasMainGroup,
            DesktopRole = hasMainGroup ? DesktopZoneRole.None : DesktopZoneRole.Other
        };
        fixture.Layout.Groups.Add(other);
        fixture.Rebuild();
        FrameworkElement cachedVisual = fixture.Visual;
        ContextMenu menu = ((Border)((Grid)((Border)cachedVisual).Child).Children[0]).ContextMenu;
        MenuItem toggle = menu.Items.OfType<MenuItem>()
            .Single(item => ((string?)item.Header)?.EndsWith("主要分组", StringComparison.Ordinal) == true);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreEqual(hasMainGroup, toggle.IsEnabled);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));

        other.DesktopRole = hasMainGroup ? DesktopZoneRole.Other : DesktopZoneRole.None;
        other.IsSizeLocked = !hasMainGroup;
        fixture.Rebuild();
        Assert.AreSame(cachedVisual, fixture.Visual, "未变化的分组应继续复用原视觉和菜单。");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreEqual(!hasMainGroup, toggle.IsEnabled, "菜单应按当前主要分组更新可用状态。");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
    }

    [STATestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    [DataRow(3)]
    [DataRow(4)]
    [DataRow(5)]
    public void CachedGroupMenu_RechecksCurrentSortModeAfterSelectingItAgain(int sortMode)
    {
        using var fixture = new Fixture();
        fixture.SeedSortItems();
        fixture.Group.SortMode = (GroupSortMode)sortMode;
        fixture.Rebuild();
        FrameworkElement visual = fixture.Visual;
        string[] order = fixture.Panel.GetItemNamesSnapshot().ToArray();
        ContextMenu menu = ((Border)((Grid)((Border)visual).Child).Children[0]).ContextMenu;
        MenuItem sorting = menu.Items.OfType<MenuItem>().Single(item => (string?)item.Header == "排序");
        MenuItem current = sorting.Items.OfType<MenuItem>().Single(item => (GroupSortMode)item.Tag == (GroupSortMode)sortMode);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(current.IsChecked);

        var status = (TextBlock)fixture.Window.FindName("StatusText");
        status.Text = string.Empty;
        // 走真实菜单点击入口，包含 WPF 对可勾选项的切换，而非仅发送 Click 事件。
        typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(current, null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        fixture.Window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));

        StringAssert.Contains(status.Text, fixture.Group.Name, "应完成菜单的排序动作。");
        Assert.AreEqual((GroupSortMode)sortMode, fixture.Group.SortMode);
        Assert.AreSame(visual, fixture.Visual, "重复选择相同排序应继续复用分组视觉和菜单。");
        CollectionAssert.AreEqual(order, fixture.Panel.GetItemNamesSnapshot().ToArray());
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(current.IsChecked, "重新打开菜单时，当前生效的排序方式应保持勾选。");
        Assert.AreEqual(1, sorting.Items.OfType<MenuItem>().Count(item => item.IsChecked));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
    }

    [STATestMethod]
    public void Rebuild_NameSortingStaysWithinOneSortAllocationBudget()
    {
        using var fixture = new Fixture();
        for (int index = 999; index >= 0; index--)
        {
            string name = $"Item{index:D5}.txt";
            fixture.AddItem(name, Path.Combine(fixture.Root, name));
            fixture.Layout.ItemIdentities[name] = new DesktopItemIdentityInfo { IsDirectory = false };
        }

        fixture.Group.SortMode = GroupSortMode.Custom;
        long customBytes = AllocatedBytesPerRefresh(fixture);
        fixture.Group.SortMode = GroupSortMode.Name;
        long nameBytes = AllocatedBytesPerRefresh(fixture);

        TestContext.WriteLine($"1000 项稳定分组刷新：自定义顺序 {customBytes} 字节，名称排序 {nameBytes} 字节，排序增量 {nameBytes - customBytes} 字节");
        // 单次排序需要项目/键/索引缓冲；预算留出余量，但不容纳第二次完整排序。
        Assert.IsLessThan(32_000L, nameBytes - customBytes,
            "同一轮稳定刷新应共享一次排序结果，不重复分配整组的排序缓冲。");
    }

    [STATestMethod]
    [DataRow("manual", false)]
    [DataRow("auto", true)]
    [DataRow("rule", false)]
    public void GroupTitleHint_ShowsFullNameOriginAndCurrentHeaderActions(string origin, bool editing)
    {
        using var fixture = new Fixture();
        var group = fixture.Group;
        group.Name = string.Concat(Enumerable.Repeat("专业课程讲义与课堂笔记", 8));
        group.IsAutoCategory = origin == "auto";
        fixture.AddItem("笔记.txt", Path.Combine(fixture.Root, "笔记.txt"));
        if (origin == "rule")
        {
            var rule = new UserOrganizationRuleInfo { Id = "header-rule", Name = "课程笔记", Extensions = [".txt"] };
            fixture.Layout.UserRules.Add(rule);
            group.UserRuleId = rule.Id;
        }
        fixture.Layout.IsEditMode = editing;
        fixture.Rebuild();

        var header = (Border)((Grid)((Border)fixture.Visual).Child).Children[0];
        var label = TextBlocks(header).Single(text => text.Text == group.Name);
        var tip = (ToolTip)header.ToolTip;
        Assert.IsNull(label.ToolTip, "标题应与标题栏空白处共用同一提示。");
        var reference = DesktopContextMenuAppearance.CreateToolTip("对照");
        Assert.IsNotNull(tip.Style);
        Assert.AreSame(reference.Style, tip.Style);
        var content = (FrameworkElement)tip.Content;
        content.Measure(new Size(tip.MaxWidth - tip.Padding.Left - tip.Padding.Right, double.PositiveInfinity));
        var lines = TextBlocks(content).ToArray();
        var fullName = lines.Single(text => text.Text == group.Name);
        Assert.AreEqual(TextWrapping.Wrap, fullName.TextWrapping);
        Assert.AreEqual(TextTrimming.None, fullName.TextTrimming);
        Assert.IsTrue(fullName.DesiredSize.Height > fullName.FontSize * 2, "完整名称在提示宽度内应实际换行。");
        string help = string.Join("\n", lines.Select(line => line.Text));
        StringAssert.Contains(help, editing ? "自动适应尺寸" : "收起或展开");
        StringAssert.Contains(help, "Ctrl");
        if (origin == "auto")
        {
            StringAssert.Contains(help, "自动");
            StringAssert.Contains(help, "重命名");
        }
        if (origin == "rule")
        {
            StringAssert.Contains(help, "用户规则");
            StringAssert.Contains(help, "真实文件");
        }

        var buttons = ((Grid)header.Child).Children.OfType<Grid>().Single().Children.OfType<Button>();
        foreach (var (symbol, expected) in new[] { ("▸", "展开分组"), ("⋯", "分组菜单"), ("×", "删除分组") })
        {
            var button = buttons.Single(button => Equals(symbol, button.Content));
            var buttonHint = (ToolTip)button.ToolTip;
            Assert.AreSame(tip.Style, buttonHint.Style);
            Assert.AreEqual(expected, buttonHint.Content);
        }
    }

    [STATestMethod]
    public void DeleteRule_RefreshesGroupBadgeAndTooltipWithoutRemovingItems()
    {
        using var fixture = new Fixture();
        var rule = new UserOrganizationRuleInfo { Id = "test-rule", Name = "资料规则", Extensions = [".txt"] };
        fixture.Layout.UserRules.Add(rule);
        fixture.Layout.IsEditMode = true;
        fixture.Group.Width = 320;
        fixture.Group.UserRuleId = rule.Id;
        fixture.AddItem("notes.txt", Path.Combine(fixture.Root, "notes.txt"));
        fixture.Rebuild();
        Assert.IsTrue(TextBlocks(fixture.Visual).Any(text => text.Text == "用户规则"));

        Assert.IsTrue(fixture.Window.TryDeleteUserRule(rule.Id, out string error), error);

        TextBlock[] labels = TextBlocks(fixture.Visual).ToArray();
        CollectionAssert.Contains(labels.Select(text => text.Text).ToArray(), "分类");
        TextBlock badge = labels.Single(text => text.Text == "分类");
        var badgeHint = (ToolTip)((Border)badge.Parent).ToolTip;
        StringAssert.Contains(((TextBlock)badgeHint.Content).Text, "虚拟分类");
        var header = (Border)((Grid)((Border)fixture.Visual).Child).Children[0];
        var headerHint = (ToolTip)header.ToolTip;
        Assert.AreSame(headerHint.Style, badgeHint.Style);
        Assert.IsFalse(labels.Any(text => text.Text == "用户规则"));
        Assert.IsFalse(TextBlocks((FrameworkElement)headerHint.Content).Any(text => text.Text.Contains("用户规则")));
        Assert.IsNull(fixture.Group.UserRuleId);
        CollectionAssert.AreEqual(new[] { "notes.txt" }, fixture.Panel.GetItemNamesSnapshot().ToArray());
        FrameworkElement visual = fixture.Visual;
        fixture.Rebuild();
        Assert.AreSame(visual, fixture.Visual, "规则删除后的稳定刷新仍应复用视觉。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void SearchLocate_UsesPanelOrderAfterAnInterveningRefresh(bool compact)
    {
        using var fixture = new Fixture(new DesktopItemTypeLookup(_ => false, _ => false));
        fixture.Layout.CompactGroupLayout = compact;
        fixture.Group.Width = 352;
        fixture.Group.Height = 220;
        fixture.Group.IsCollapsed = false;
        fixture.Group.SortMode = GroupSortMode.Custom;
        fixture.Field<Dictionary<string, System.Windows.Media.Imaging.BitmapSource?>>("_iconCache")["ext:.txt"] = null;
        for (int index = 0; index < 100; index++)
        {
            string name = $"Item{index:D3}.txt";
            fixture.AddItem(name, Path.Combine(fixture.Root, name));
        }
        const string target = "Item099.txt";
        Assert.IsTrue(fixture.Window.LocateDesktopSearchResult(target));

        // 搜索定位已排队但尚未滚动；模拟此前到达的刷新改变了当前面板顺序。
        fixture.Group.ItemNames.Reverse();
        fixture.Rebuild();
        fixture.Panel.Measure(new Size(320, 120));
        fixture.Panel.Arrange(new Rect(0, 0, 320, 120));
        fixture.Panel.SetVerticalOffset(500);
        fixture.Window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));

        Assert.AreEqual(target, fixture.Panel.GetItemNamesSnapshot()[0]);
        Assert.AreEqual(0d, fixture.Panel.VerticalOffset, 0.001,
            "应按当前面板把目标第一行滚入视野，不能把旧行号应用到新面板。");
    }

    [STATestMethod]
    public void SearchLocate_ReusesTheRebuiltTypeSortWithoutAdditionalTypeQueries()
    {
        int queries = 0;
        using var fixture = new Fixture(new DesktopItemTypeLookup(_ => { queries++; return false; }, _ => false));
        fixture.Group.IsCollapsed = false;
        fixture.Group.SortMode = GroupSortMode.Type;
        for (int index = 0; index < 1000; index++)
        {
            string name = $"Item{index:D4}.txt";
            fixture.AddItem(name, Path.Combine(fixture.Root, name));
        }
        fixture.Rebuild();
        queries = 0;
        fixture.Rebuild();
        int rebuildQueries = queries;

        queries = 0;
        Assert.IsTrue(fixture.Window.LocateDesktopSearchResult("Item0999.txt"));
        fixture.Window.Dispatcher.Invoke(DispatcherPriority.Loaded, new Action(() => { }));

        TestContext.WriteLine($"1000 项类型排序分组：稳定重建 {rebuildQueries} 次查询，搜索定位 {queries} 次查询。");
        Assert.AreEqual(rebuildQueries, queries, "搜索定位应复用重建后的项目顺序，不再额外查询一次整组类型。");
    }

    private static IEnumerable<TextBlock> TextBlocks(DependencyObject root)
    {
        if (root is TextBlock text) yield return text;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (TextBlock child in TextBlocks(VisualTreeHelper.GetChild(root, index)))
                yield return child;
    }

    private static long AllocatedBytesPerRefresh(Fixture fixture)
    {
        for (int warmup = 0; warmup < 5; warmup++) fixture.Rebuild();
        FrameworkElement visual = fixture.Visual;
        const int iterations = 8;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < iterations; iteration++) fixture.Rebuild();
        long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
        Assert.AreSame(visual, fixture.Visual, "测量稳定刷新，排除视觉重建的分配。");
        return bytes;
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExpandAll_OnlyInvalidatesUndoWhenSomeGroupExpands(bool includeSmallGroup)
    {
        using var fixture = new Fixture();
        fixture.Set("_desktopGeometry", new DesktopGeometry([
            new DesktopMonitorRegion { DeviceName = "TEST", IsPrimary = true,
                Bounds = new Rect(0, 0, 600, 800), WorkArea = new Rect(0, 0, 600, 800) }
        ]));
        fixture.Window.ControlPanel.Visibility = Visibility.Collapsed;
        fixture.Window.RecycleBinWidget.Visibility = Visibility.Collapsed;
        fixture.Group.X = 300;
        fixture.Group.Y = 16;
        fixture.Group.Height = 300;
        fixture.Layout.FolderPortals.Add(new FolderPortalInfo {
            RootPath = fixture.Root, RootIdentity = "test-root", X = 0, Y = 180, Width = 600, Height = 620
        });
        GroupInfo? smallGroup = includeSmallGroup ? new GroupInfo {
            Id = "small-group", X = 300, Y = 80, Width = 180, Height = 140,
            IsCollapsed = true, IsSizeLocked = true
        } : null;
        if (smallGroup != null) fixture.Layout.Groups.Add(smallGroup);

        // 先走实际智能布局入口，产生可撤销的有效快照。
        fixture.Invoke("SmartArrangeGroupsButton_Click", fixture.Window, new RoutedEventArgs());
        object snapshot = fixture.Field<object>("_lastSmartLayoutSnapshot");
        Assert.IsNotNull(snapshot);
        Assert.IsTrue(fixture.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.AreNotEqual(300d, fixture.Group.X);
        Assert.HasCount(1, fixture.Layout.FolderPortals);
        var before = fixture.Layout.Groups.Select(group =>
            (group.X, group.Y, group.Width, group.Height, group.IsCollapsed, group.IsSizeLocked)).ToArray();

        fixture.Invoke("ToggleAllGroupsCollapsed");

        Assert.IsTrue(fixture.Group.IsCollapsed, "300 高的组无法放进入口上方的 180 高空带。");
        StringAssert.Contains(fixture.Window.StatusText.Text, "详情");
        if (smallGroup != null)
        {
            Assert.IsFalse(smallGroup.IsCollapsed, "部分组仍有空间展开，应提交实际变化。");
            Assert.IsNull(fixture.Field<object?>("_lastSmartLayoutSnapshot"));
            Assert.IsFalse(fixture.Window.UndoSmartLayoutButton.IsEnabled);
        }
        else
        {
            CollectionAssert.AreEqual(before, fixture.Layout.Groups.Select(group =>
                (group.X, group.Y, group.Width, group.Height, group.IsCollapsed, group.IsSizeLocked)).ToArray());
            Assert.AreSame(snapshot, fixture.Field<object>("_lastSmartLayoutSnapshot"));
            Assert.IsTrue(fixture.Window.UndoSmartLayoutButton.IsEnabled);
            fixture.Invoke("UndoSmartLayoutButton_Click", fixture.Window, new RoutedEventArgs());
            Assert.AreEqual(new Point(300, 16), new Point(fixture.Group.X, fixture.Group.Y));
            Assert.AreEqual(300d, fixture.Group.Height);
            Assert.IsTrue(fixture.Group.IsCollapsed);
            Assert.IsTrue(fixture.Group.IsSizeLocked);
        }
    }

    [STATestMethod]
    public void Rebuild_NewFreeIconPreventsOldLayoutUndoFromCoveringIt()
    {
        using var fixture = new Fixture();
        fixture.Set("_desktopGeometry", new DesktopGeometry([
            new DesktopMonitorRegion { DeviceName = "TEST", IsPrimary = true,
                Bounds = new Rect(0, 0, 1200, 800), WorkArea = new Rect(0, 0, 1200, 800) }
        ]));
        fixture.Window.ControlPanel.Visibility = Visibility.Collapsed;
        fixture.Window.RecycleBinWidget.Visibility = Visibility.Collapsed;
        fixture.Group.X = 20;
        fixture.Group.Y = 70;
        fixture.Group.Width = 190;
        fixture.Group.Height = 130;
        fixture.Invoke("SmartArrangeGroupsButton_Click", fixture.Window, new RoutedEventArgs());
        object snapshot = fixture.Field<object>("_lastSmartLayoutSnapshot");
        Assert.IsNotNull(snapshot);
        Point arranged = new(fixture.Group.X, fixture.Group.Y);
        Assert.AreNotEqual(new Point(20, 70), arranged);

        fixture.Rebuild();
        Assert.AreSame(snapshot, fixture.Field<object>("_lastSmartLayoutSnapshot"),
            "没有布局变化的刷新应保留撤销。");
        fixture.Items.Add("new.txt", Path.Combine(fixture.Root, "new.txt"));
        fixture.Rebuild();
        IconPosition position = fixture.Layout.FreeIcons["new.txt"];
        Assert.AreEqual(new Point(20, 70), new Point(position.X, position.Y));

        fixture.Invoke("UndoSmartLayoutButton_Click", fixture.Window, new RoutedEventArgs());

        Assert.IsFalse(new Rect(fixture.Group.X, fixture.Group.Y, fixture.Group.Width, 38)
            .IntersectsWith(new Rect(position.X, position.Y, 90, 90)),
            "旧撤销不能把分组移回新增自由图标的位置并遮住它。");
        Assert.AreEqual(arranged, new Point(fixture.Group.X, fixture.Group.Y));
        Assert.IsNull(fixture.Field<object?>("_lastSmartLayoutSnapshot"));
        Assert.IsFalse(fixture.Window.UndoSmartLayoutButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow("wheel")]
    [DataRow("offset")]
    [DataRow("removed")]
    [DataRow("measure")]
    public void RetiredGroup_PanelCannotOverwriteScrollOrRegisterOldIcons(string callback)
    {
        using var fixture = new Fixture();
        fixture.Group.IsCollapsed = false;
        for (int i = 0; i < 48; i++)
        {
            string name = $"item-{i}.txt";
            fixture.AddItem(name, Path.Combine(fixture.Root, name));
        }
        fixture.Rebuild();
        var old = fixture.Panel;
        var viewport = new Size(300, 160);
        old.Measure(viewport);
        old.SetVerticalOffset(96);
        old.ScrollMouseWheel(-120, 3, animate: true);
        Assert.IsTrue(old.IsWheelScrolling);

        if (callback == "removed") fixture.Layout.Groups.Clear();
        else fixture.Group.Name = "重建后的分组";
        fixture.Rebuild();
        if (callback != "removed")
        {
            Assert.AreNotSame(old, fixture.Panel);
            fixture.Panel.Measure(viewport);
            fixture.Panel.SetVerticalOffset(220);
            fixture.Panel.Measure(viewport);
        }
        var icons = fixture.Field<Dictionary<string, FrameworkElement>>("_allIconVisuals");
        var current = icons.ToArray();
        Assert.IsNotEmpty(current);
        fixture.Set("_layoutDirty", false);

        if (callback == "wheel") old.AdvanceWheelScroll(TimeSpan.FromSeconds(1));
        else if (callback == "measure") old.Measure(new Size(300, 1000));
        else old.SetVerticalOffset(60);

        if (callback == "removed") Assert.IsFalse(fixture.Layout.GroupScrollOffsets.ContainsKey(fixture.Group.Id));
        else Assert.AreEqual(220d, fixture.Layout.GroupScrollOffsets[fixture.Group.Id]);
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        Assert.HasCount(current.Length, icons);
        foreach (var (name, icon) in current) Assert.AreSame(icon, icons[name]);
        Assert.IsFalse(old.IsWheelScrolling);
        Assert.IsNull(old.ScrollOwner);
        Assert.HasCount(0, old.Children);
    }

    [STATestMethod]
    public void RetiredGroup_OldHeaderCloseCannotCancelCurrentPreview()
    {
        using var fixture = new Fixture();
        fixture.AddItem("item.txt", Path.Combine(fixture.Root, "item.txt"));
        fixture.Rebuild();
        static ContextMenu Menu(FrameworkElement card) => ((Border)((Grid)((Border)card).Child).Children[0]).ContextMenu;
        var old = Menu(fixture.Visual);
        fixture.Group.Name = "同一分组重新创建";
        fixture.Rebuild();
        var current = Menu(fixture.Visual);
        Assert.AreNotSame(old, current);
        current.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        old.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreSame(current, fixture.Field<ContextMenu>("_openGroupContextMenu"));
        fixture.Invoke("RequestGroupPeek", fixture.Group.Id);
        var timer = fixture.Field<DispatcherTimer>("_groupPeekOpenTimer");
        Assert.IsTrue(timer.IsEnabled);

        old.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));

        Assert.AreEqual(fixture.Group.Id, fixture.Field<string?>("_pendingGroupPeekId"));
        Assert.IsTrue(timer.IsEnabled);
        current.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(fixture.Field<string?>("_pendingGroupPeekId"));
        Assert.IsFalse(timer.IsEnabled);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RetiredGroup_LateChildMenuCloseCannotReleaseAnotherMenu(bool rebuild)
    {
        using var fixture = new Fixture();
        fixture.Group.IsCollapsed = false;
        fixture.AddItem("one.txt", Path.Combine(fixture.Root, "one.txt"));
        fixture.AddItem("two.txt", Path.Combine(fixture.Root, "two.txt"));
        fixture.Rebuild();
        ContextMenu Menu(string name)
        {
            fixture.Panel.Measure(new Size(300, 160));
            var icon = fixture.Field<Dictionary<string, FrameworkElement>>("_allIconVisuals")[name];
            fixture.Invoke("EnsureIconContextMenu", icon);
            return icon.ContextMenu!;
        }
        var old = Menu("one.txt");
        old.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        if (rebuild)
        {
            fixture.Group.Name = "重建";
            fixture.Rebuild();
        }
        var latest = Menu("two.txt");
        latest.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        if (rebuild)
        {
            old.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.AreSame(latest, fixture.Field<ContextMenu>("_openGroupContextMenu"));
            Assert.IsTrue(fixture.Field<HashSet<string>>("_selectedItemNames").SetEquals(["two.txt"]));
        }
        old.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));

        Assert.AreEqual(fixture.Group.Id, fixture.Field<string?>("_groupPeekChildMenuGroupId"));
        latest.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(fixture.Field<string?>("_groupPeekChildMenuGroupId"));
    }

    [STATestMethod]
    public void Rebuild_WorkspaceRoundTripPreservesInactiveGroupScrollAndRestoresPanel()
    {
        using var fixture = new Fixture();
        fixture.Group.IsCollapsed = false;
        for (int index = 0; index < 30; index++)
        {
            string name = $"Item{index:D2}.txt";
            fixture.AddItem(name, Path.Combine(fixture.Root, name));
        }
        fixture.Layout.GroupScrollOffsets[fixture.Group.Id.ToUpperInvariant()] = 160;
        WorkspaceProfileInfo first = WorkspaceLayoutManager.CreateAndActivate(
            fixture.Layout, "工作", DateTime.UnixEpoch);
        var second = new WorkspaceProfileInfo { Id = "other-workspace", Name = "空白工作区" };
        fixture.Layout.Workspaces.Add(second);

        Assert.IsTrue(WorkspaceLayoutManager.TryActivate(
            fixture.Layout, second.Id, DateTime.UnixEpoch.AddMinutes(1)));
        fixture.Rebuild();

        Assert.IsTrue(fixture.Layout.GroupScrollOffsets.TryGetValue(fixture.Group.Id, out double savedOffset),
            "分组仍存在于非活动工作区时，刷新不能删除它的滚动位置。");
        Assert.AreEqual(160d, savedOffset);
        Assert.IsTrue(WorkspaceLayoutManager.TryActivate(
            fixture.Layout, first.Id, DateTime.UnixEpoch.AddMinutes(2)));
        fixture.Rebuild();

        VirtualizingGroupPanel restoredPanel = fixture.Panel;
        restoredPanel.Measure(new Size(300, 160));
        restoredPanel.Arrange(new Rect(0, 0, 300, 160));
        Assert.AreEqual(160d, restoredPanel.VerticalOffset,
            "切回工作区后，新建分组面板应恢复原有滚动位置。");
        Assert.AreEqual(160d, fixture.Layout.GroupScrollOffsets[fixture.Group.Id]);
    }

    [STATestMethod]
    public void Rebuild_RemovesScrollOffsetAfterLastWorkspaceReferenceIsDeleted()
    {
        using var fixture = new Fixture();
        var saved = new WorkspaceProfileInfo
        {
            Id = "saved-workspace",
            Name = "保留分组的工作区",
            Layout = WorkspaceLayoutManager.Capture(fixture.Layout)
        };
        fixture.Layout.Workspaces.Add(saved);
        fixture.Layout.Groups.Clear();
        fixture.Layout.GroupScrollOffsets[fixture.Group.Id] = 160;
        fixture.Layout.GroupScrollOffsets["orphan-group"] = 80;

        fixture.Rebuild();

        Assert.IsTrue(fixture.Layout.GroupScrollOffsets.ContainsKey(fixture.Group.Id),
            "非活动快照仍引用的分组应保留滚动位置。");
        Assert.IsFalse(fixture.Layout.GroupScrollOffsets.ContainsKey("orphan-group"));
        Assert.IsTrue(WorkspaceLayoutManager.Delete(fixture.Layout, saved.Id));
        fixture.Rebuild();

        Assert.IsFalse(fixture.Layout.GroupScrollOffsets.ContainsKey(fixture.Group.Id),
            "当前布局和全部工作区均无该分组时，应回收滚动位置。");
    }

    [STATestMethod]
    public void Rebuild_StaleActiveSnapshotDoesNotRetainDeletedGroupScrollOffset()
    {
        using var fixture = new Fixture();
        var active = new WorkspaceProfileInfo
        {
            Id = "active-workspace",
            Name = "当前工作区",
            Layout = WorkspaceLayoutManager.Capture(fixture.Layout)
        };
        fixture.Layout.Workspaces.Add(active);
        fixture.Layout.ActiveWorkspaceId = active.Id.ToUpperInvariant();
        fixture.Layout.GroupScrollOffsets[fixture.Group.Id] = 160;
        fixture.Layout.Groups.Clear();

        fixture.Rebuild();

        Assert.HasCount(1, active.Layout.Groups,
            "模拟保存防抖期间尚未更新的活动快照。");
        Assert.IsFalse(fixture.Layout.GroupScrollOffsets.ContainsKey(fixture.Group.Id),
            "当前根布局是活动工作区的权威状态，陈旧快照不能保留已删除分组的滚动位置。");
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public Dictionary<string, string> Items => Field<Dictionary<string, string>>("_desktopItems");
        public GroupInfo Group { get; } = new() { Id = "test-group", Name = "测试分组", IsSizeLocked = true, IsCollapsed = true };
        public FrameworkElement Visual => Field<Dictionary<string, FrameworkElement>>("_groupVisuals")[Group.Id];
        public VirtualizingGroupPanel Panel => Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels")[Group.Id];

        public Fixture(DesktopItemTypeLookup? types = null)
        {
            Directory.CreateDirectory(Root);
            var resolver = new DesktopPathResolver(_ => Root);
            // 不调用 Show/Loaded，不读写用户布局，也不启动桌面扫描或文件监听。
            Window = new MainWindow(false, _ => { }, resolver, desktopFileClipboard: new UnusedFileClipboard());
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            if (types != null) Set("_desktopItemTypes", types);
            Set("_desktopSnapshotInitialized", true);
            Set("_isSafeModeActive", true);
            Layout.Groups.Clear();
            Layout.Groups.Add(Group);
            Layout.FolderPortals.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Layout.SnapToGrid = false;
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!.SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
        }

        public void AddItem(string name, string path)
        {
            Group.ItemNames.Add(name);
            Items.Add(name, path);
        }

        public void SeedSortItems()
        {
            foreach ((string name, int day) in new[] { ("zeta.txt", 1), ("beta.bin", 2), ("folder", 4), ("alpha.txt", 3) })
            {
                string path = Path.Combine(Root, name);
                if (name == "folder") Directory.CreateDirectory(path);
                else File.WriteAllText(path, "test");
                DateTime time = new(2024, 1, day, 0, 0, 0, DateTimeKind.Utc);
                if (name == "folder")
                {
                    Directory.SetCreationTimeUtc(path, time);
                    Directory.SetLastWriteTimeUtc(path, time);
                }
                else
                {
                    File.SetCreationTimeUtc(path, time);
                    File.SetLastWriteTimeUtc(path, time);
                }
                AddItem(name, path);
            }
            AddItem("shell folder", ShellItemLocation.Encode("test-shell-folder", true));
            AddItem("shell item", ShellItemLocation.Encode("test-shell-item", false));
            AddItem("missing.txt", Path.Combine(Root, "missing.txt"));
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        public void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public void Invoke(string name, params object[] args) => typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);
        public void Rebuild() => Invoke("RebuildDesktopIconsCore", new HashSet<string>(), false);

        public void Dispose()
        {
            Set("_isClosing", true);
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Invoke("CancelScheduledDesktopRefresh");
            Invoke("StopDesktopWatchers");
            Field<RefreshCancellationEpoch>("_refreshCancellationEpoch").Dispose();
            Invoke("StopAsyncIconLoading");
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();

            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }

    private sealed class UnusedFileClipboard : IDesktopFileClipboard
    {
        public bool ContainsFiles => false;
        public uint Sequence => throw new AssertFailedException("不应读取真实剪贴板序列。");
        public string[] ReadFiles() => throw new AssertFailedException("不应读取真实剪贴板文件。");
        public void CopyFiles(string[] paths) => throw new AssertFailedException("不应复制真实文件。");
        public void Paste(string targetFolder, IntPtr owner, uint expectedSequence) =>
            throw new AssertFailedException("不应粘贴真实文件。");
    }
}
