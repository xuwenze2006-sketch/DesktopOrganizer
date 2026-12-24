using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupTextListUiTests
{
    [STATestMethod]
    [DataRow((int)GroupSortMode.Custom, "z.txt\r\na.txt")]
    [DataRow((int)GroupSortMode.Name, "a.txt\r\nz.txt")]
    public void ActualMenu_CopiesDisplayedOrderWithoutChangingSelectionOrLayout(int sort, string expected)
    {
        using var fixture = new Fixture(["z.txt", "a.txt"], (GroupSortMode)sort);
        var selected = Field<HashSet<string>>(fixture.Window, "_selectedItemNames");
        selected.Add("z.txt");
        fixture.Open();
        Assert.IsTrue(fixture.CopyMenu.IsEnabled);
        fixture.Click(GroupTextListFormat.Names);

        Assert.AreEqual(expected, fixture.Copied.Single());
        CollectionAssert.AreEqual(new[] { "z.txt", "a.txt" }, fixture.Group.ItemNames);
        CollectionAssert.AreEquivalent(new[] { "z.txt" }, selected.ToArray());
        Assert.IsFalse(Field<bool>(fixture.Window, "_layoutDirty"));
    }

    [STATestMethod]
    public void CollapsedVirtualizedGroup_CopiesAllItemsWithoutRealizingIcons()
    {
        string[] names = Enumerable.Range(1, 240).Select(index => $"资料{index:000}.pdf").ToArray();
        using var fixture = new Fixture(names, collapsed: true);
        var panel = Field<Dictionary<string, VirtualizingGroupPanel>>(fixture.Window, "_groupItemPanels")[fixture.Group.Id];
        Assert.AreEqual(0, panel.Children.Count);
        fixture.Open();
        fixture.Click(GroupTextListFormat.Names);

        CollectionAssert.AreEqual(names, fixture.Copied.Single().Split("\r\n"));
        Assert.IsTrue(fixture.Group.IsCollapsed);
        Assert.AreEqual(0, panel.Children.Count);
    }

    [STATestMethod]
    public void Click_UsesCurrentGroupMembershipNameAndPaths()
    {
        using var fixture = new Fixture(["old.txt", "keep.txt", "stale.txt"]);
        fixture.Open();
        fixture.Layout.Groups.Clear();
        fixture.Layout.Groups.Add(new GroupInfo
        {
            Id = fixture.Group.Id, Name = "新分组名", ItemNames = ["KEEP.txt", "stale.txt"]
        });
        fixture.Desktop["keep.txt"] = @"E:\新目录\KEEP.txt";
        fixture.Desktop.Remove("stale.txt");
        fixture.Click(GroupTextListFormat.Checklist);
        Assert.AreEqual("## 新分组名（1 项）\r\n\r\n- [ ] KEEP.txt", fixture.Copied.Single());
        fixture.Click(GroupTextListFormat.Paths);
        Assert.AreEqual(@"E:\新目录\KEEP.txt", fixture.Copied.Last());
    }

    [STATestMethod]
    public void OldMenu_AfterVisualRefresh_UsesNewPanelOrderAndDeduplicates()
    {
        using var fixture = new Fixture(["a.txt", "b.txt"]);
        fixture.Open();
        fixture.Group.ItemNames = ["b.txt", "a.txt", "B.TXT"];
        fixture.CreateMenu(); // 保留原菜单句柄，模拟菜单打开期间发生视觉刷新。
        fixture.Click(GroupTextListFormat.Names);
        Assert.AreEqual("b.txt\r\na.txt", fixture.Copied.Single());
    }

    [STATestMethod]
    [DataRow("empty")]
    [DataRow("removed")]
    [DataRow("missing-panel")]
    [DataRow("closing")]
    public void UnavailableGroup_DisablesMenuAndPreservesClipboard(string reason)
    {
        using var fixture = new Fixture(["a.txt"]);
        fixture.Open();
        switch (reason)
        {
            case "empty": fixture.Group.ItemNames.Clear(); break;
            case "removed": fixture.Layout.Groups.Clear(); break;
            case "missing-panel": Field<Dictionary<string, VirtualizingGroupPanel>>(fixture.Window, "_groupItemPanels").Clear(); break;
            case "closing": typeof(MainWindow).GetField("_isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(fixture.Window, true); break;
        }
        fixture.Click(GroupTextListFormat.Names); // 陈旧的可用状态也必须在点击时再次核验。
        Assert.AreEqual(0, fixture.Copied.Count);
        fixture.Open();
        Assert.IsFalse(fixture.CopyMenu.IsEnabled);
    }

    [STATestMethod]
    public void Paths_SkipVirtualItemsAndExplainCount_WhileNamesStillIncludeThem()
    {
        using var fixture = new Fixture(["资料.pdf", "系统项目"]);
        fixture.Desktop["系统项目"] = ShellItemLocation.Encode("::{00000000-0000-0000-0000-000000000001}", true);
        fixture.Open();
        fixture.Click(GroupTextListFormat.Paths);
        Assert.AreEqual(@"D:\测试资料\资料.pdf", fixture.Copied.Single());
        StringAssert.Contains(fixture.Window.StatusText.Text, "已跳过 1 项");
        fixture.Click(GroupTextListFormat.Names);
        Assert.AreEqual("资料.pdf\r\n系统项目", fixture.Copied.Last());

        fixture.Group.ItemNames.Remove("资料.pdf");
        fixture.Open();
        Assert.IsTrue(fixture.CopyMenu.IsEnabled);
        Assert.IsFalse(fixture.Item(GroupTextListFormat.Paths).IsEnabled);
        fixture.Click(GroupTextListFormat.Paths);
        Assert.AreEqual(2, fixture.Copied.Count);
    }

    [STATestMethod]
    public void BusyClipboard_ShowsRetryHint_AndNextAttemptWorks()
    {
        int attempts = 0;
        string? copied = null;
        using var fixture = new Fixture(["a.txt"], writer: text =>
        {
            if (++attempts == 1) throw new ExternalException("clipboard busy");
            copied = text;
        });
        fixture.Open();
        fixture.Click(GroupTextListFormat.Names);
        StringAssert.Contains(fixture.Window.StatusText.Text, "请稍后重试");
        Assert.IsNull(copied);
        fixture.Click(GroupTextListFormat.Names);
        Assert.AreEqual("a.txt", copied);
        StringAssert.Contains(fixture.Window.StatusText.Text, "已复制");
        Assert.IsFalse(Field<bool>(fixture.Window, "_layoutDirty"));
    }

    private static T Field<T>(MainWindow window, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private sealed class Fixture : IDisposable
    {
        public MainWindow Window { get; }
        public GroupInfo Group { get; }
        public AppLayoutData Layout => Field<AppLayoutData>(Window, "_appLayout");
        public Dictionary<string, string> Desktop => Field<Dictionary<string, string>>(Window, "_desktopItems");
        public List<string> Copied { get; } = [];
        public ContextMenu Menu { get; }
        public MenuItem CopyMenu => Menu.Items.OfType<MenuItem>().Single(item => item.Items.OfType<MenuItem>()
            .Any(child => child.Tag is GroupTextListFormat));

        public Fixture(string[] names, GroupSortMode sort = GroupSortMode.Custom, bool collapsed = false, Action<string>? writer = null)
        {
            Window = new MainWindow(false, backgroundLayoutWriter: _ => Assert.Fail("复制清单不能写入布局"),
                desktopFileClipboard: new UnusedFileClipboard(), writeClipboardText: writer ?? Copied.Add);
            Group = new GroupInfo { Name = "资料", ItemNames = names.ToList(), SortMode = sort, IsCollapsed = collapsed, Width = 280, Height = 200 };
            Layout.Groups.Add(Group);
            foreach (string name in names) Desktop[name] = @"D:\测试资料\" + name;
            Menu = CreateMenu();
        }

        public ContextMenu CreateMenu()
        {
            var container = (Border)typeof(MainWindow).GetMethod("CreateGroupVisual", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Window, [Group, Desktop])!;
            return ((Border)((Grid)container.Child).Children[0]).ContextMenu;
        }

        public void Open() => Menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        public MenuItem Item(GroupTextListFormat format) => CopyMenu.Items.OfType<MenuItem>().Single(item => (GroupTextListFormat)item.Tag == format);
        public void Click(GroupTextListFormat format) => Item(format).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        public void Dispose()
        {
            Menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
            Window.DisposeFocusCountdown();
        }
    }

    private sealed class UnusedFileClipboard : IDesktopFileClipboard
    {
        public bool ContainsFiles => false;
        public uint Sequence => throw new AssertFailedException("不应读取文件剪贴板序列");
        public string[] ReadFiles() => throw new AssertFailedException("不应读取文件剪贴板");
        public void CopyFiles(string[] paths) => throw new AssertFailedException("不应复制真实文件");
        public void Paste(string targetFolder, IntPtr owner, uint expectedSequence) => throw new AssertFailedException("不应粘贴真实文件");
    }
}
