using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalEntryMenuTests
{
    public TestContext TestContext { get; set; } = null!;

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Opening_CreatesCommandsOnceAndPreservesNormalRowRouting(bool keyboard)
    {
        using var fixture = new Fixture();
        ListBoxItem row = fixture.CreateRow(fixture.First, 1);
        ContextMenu placeholder = row.ContextMenu;
        Assert.IsNotNull(placeholder);
        Assert.IsTrue(placeholder.HasItems, "首次打开须保留 WPF 可定位的非空占位菜单。");
        Assert.HasCount(1, placeholder.Items);
        Assert.IsInstanceOfType<Separator>(placeholder.Items[0]);

        ContextMenuEventArgs first = RaiseOpening(row, keyboard);
        Assert.IsFalse(first.Handled, "不手动打开弹窗或接管 WPF 定位流程。");
        Assert.AreSame(row, typeof(ContextMenuEventArgs).GetProperty("TargetElement",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(first));
        ContextMenu menu = row.ContextMenu;
        Assert.AreNotSame(placeholder, menu);
        MenuItem[] commands = menu.Items.Cast<MenuItem>().ToArray();
        Assert.IsTrue(commands.All(item => item.Icon is TextBlock));
        CollectionAssert.AreEqual(new[] { "打开", "在资源管理器中显示", "复制路径" },
            commands.Select(command => (string)command.Header).ToArray());
        CollectionAssert.AreEqual(new[] { "", "Shift+Enter", "Ctrl+C" },
            commands.Select(command => command.InputGestureText).ToArray());

        RaiseOpening(row, keyboard);
        Assert.AreSame(menu, row.ContextMenu);
        CollectionAssert.AreEqual(commands, row.ContextMenu.Items.Cast<MenuItem>().ToArray(),
            "再次打开不能重复构建菜单项。");
        Assert.IsFalse(menu.IsOpen, "离线事件测试不显示原生弹窗。");
    }

    [STATestMethod]
    public void Commands_KeepEachRowsPortalAndRevalidateOwnershipOnEveryClick()
    {
        using var fixture = new Fixture();
        ListBoxItem first = fixture.CreateRow(fixture.First, 1);
        ListBoxItem second = fixture.CreateRow(fixture.Second, 2);
        Assert.AreNotSame(first.ContextMenu, second.ContextMenu);
        RaiseOpening(first, keyboard: false);
        RaiseOpening(second, keyboard: true);
        Assert.AreNotSame(first.ContextMenu, second.ContextMenu);

        fixture.Layout.FolderPortals.Add(fixture.First);
        AssertRejected(first, "入口根目录身份已改变", fixture);
        AssertRejected(second, "入口项目已不属于当前真实文件夹", fixture);

        // 复用菜单也须在点击时读取当前归属，而不是沿用首次打开时的校验结果。
        fixture.Layout.FolderPortals.Clear();
        fixture.Layout.FolderPortals.Add(fixture.Second);
        AssertRejected(first, "入口项目已不属于当前真实文件夹", fixture);
        AssertRejected(second, "入口根目录身份已改变", fixture);
    }

    [STATestMethod]
    public void FiveHundredRows_AvoidEagerCommandsAndOnlyPopulateTheOpenedRow()
    {
        using var fixture = new Fixture();
        for (int warmup = 0; warmup < 5; warmup++) fixture.CreateRow(fixture.First, warmup);
        var rows = new ListBoxItem[500];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int index = 0; index < rows.Length; index++)
            rows[index] = fixture.CreateRow(fixture.First, index);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        int initialCommands = rows.Sum(row => row.ContextMenu.Items.OfType<MenuItem>().Count());
        TestContext.WriteLine($"500 行构建分配：{allocated} 字节；提前创建菜单项：{initialCommands}");

        Assert.AreEqual(0, initialCommands, "未打开的行不应提前创建三个操作控件。");
        Assert.IsTrue(rows.All(row => row.ContextMenu.HasItems && row.ContextMenu.Items.Count == 1));
        RaiseOpening(rows[250], keyboard: false);
        Assert.AreEqual(3, rows.Sum(row => row.ContextMenu.Items.OfType<MenuItem>().Count()));
        Assert.IsTrue(rows.Where((_, index) => index != 250)
            .All(row => row.ContextMenu.Items[0] is Separator));
    }

    private static void AssertRejected(ListBoxItem row, string message, Fixture fixture)
    {
        Assert.HasCount(3, row.ContextMenu.Items);
        foreach (MenuItem command in row.ContextMenu.Items)
        {
            fixture.Window.StatusText.Text = "";
            command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            StringAssert.Contains(fixture.Window.StatusText.Text, message,
                "测试根目录不存在，命令必须在 Shell/剪贴板调用前被拒绝。");
        }
    }

    private static ContextMenuEventArgs RaiseOpening(ListBoxItem row, bool keyboard)
    {
        FrameworkElement source = keyboard ? row : (FrameworkElement)((Grid)row.Content).Children[1];
        var args = (ContextMenuEventArgs)Activator.CreateInstance(typeof(ContextMenuEventArgs),
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
            args: [source, true, keyboard ? -1d : 5d, keyboard ? -1d : 5d], culture: null)!;
        source.RaiseEvent(args);
        return args;
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly MethodInfo CreateEntry = typeof(MainWindow).GetMethod("CreateFolderPortalEntry", Private)!;
        public MainWindow Window { get; } = new(false, backgroundLayoutWriter: _ => { });
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public FolderPortalInfo First { get; }
        public FolderPortalInfo Second { get; }

        public Fixture()
        {
            string absentRoot = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
            Assert.IsFalse(Directory.Exists(absentRoot));
            First = new FolderPortalInfo { RootPath = Path.Combine(absentRoot, "first"), RootIdentity = "absent-test-root" };
            Second = new FolderPortalInfo { RootPath = Path.Combine(absentRoot, "second"), RootIdentity = "absent-test-root" };
            typeof(MainWindow).GetField("_layoutWriteProtected", Private)!.SetValue(Window, true);
        }

        public ListBoxItem CreateRow(FolderPortalInfo portal, int index)
        {
            var entry = new PortalDirectoryEntry($"item-{index}.txt", Path.Combine(portal.RootPath, $"item-{index}.txt"),
                IsDirectory: false, IsReparsePoint: false, DateTime.UnixEpoch);
            return (ListBoxItem)CreateEntry.Invoke(Window, [portal, entry])!;
        }

        private T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, Private)!.GetValue(Window)!;

        public void Dispose()
        {
            typeof(MainWindow).GetField("_isClosing", Private)!.SetValue(Window, true);
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
        }
    }
}
