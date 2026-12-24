using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalPlacementTests
{
    [STATestMethod]
    public void RepeatedGridAndPointerChecks_DoNotAllocatePerCell()
    {
        using var desktop = new Desktop();
        desktop.Layout.FolderPortals.Add(new FolderPortalInfo { X = 40, Y = 40 });
        var intersects = typeof(MainWindow).GetMethod("IntersectsFolderPortal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Rect, string?, bool>>(desktop.Window);
        var contains = typeof(MainWindow).GetMethod("IsPointOverFolderPortal", BindingFlags.Instance | BindingFlags.NonPublic)!
            .CreateDelegate<Func<Point, bool>>(desktop.Window);
        int CountHits()
        {
            int hits = 0;
            for (int i = 0; i < 1024; i++)
            {
                var point = new Point(i % 2 == 0 ? 50 : 500, 50);
                if (intersects(new Rect(point, new Size(90, 90)), null)) hits++;
                if (contains(point)) hits++;
            }
            return hits;
        }

        Assert.AreEqual(1024, CountHits());
        long before = GC.GetAllocatedBytesForCurrentThread();
        int actual = CountHits();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"1024 grid and pointer checks allocated {allocated} bytes.");
        Assert.AreEqual(1024, actual);
        Assert.IsLessThan(1024L, allocated, "网格搜索和鼠标命中不能为每次检查创建迭代器或委托。");
    }

    [TestMethod]
    public void OneSearch_ReadsObstaclesOnceAndNextSearchSeesChanges()
    {
        int reads = 0;
        var area = new Rect(0, 0, 1920, 1080);
        var geometry = new DesktopGeometry([new DesktopMonitorRegion { Bounds = area, WorkArea = area }]);
        bool occupied = true;
        IEnumerable<Rect> Capture()
        {
            reads++;
            if (occupied) yield return area;
        }

        var first = new FolderPortalPlacementPolicy(Capture());
        occupied = false;
        Assert.IsNull(first.FindAvailablePosition(geometry, 340, 280));
        Assert.AreEqual(1, reads);
        var next = new FolderPortalPlacementPolicy(Capture());
        Assert.AreEqual(new Point(24, 70), next.FindAvailablePosition(geometry, 340, 280));
        Assert.AreEqual(2, reads);
    }

    [TestMethod]
    public void Search_UsesEachWorkAreaWithoutSpanningTheGapOrTaskbar()
    {
        var geometry = new DesktopGeometry([
            new DesktopMonitorRegion { IsPrimary = true, Bounds = new Rect(0, 0, 700, 370), WorkArea = new Rect(0, 0, 700, 349) },
            new DesktopMonitorRegion { Bounds = new Rect(800, 0, 400, 400), WorkArea = new Rect(836, 50, 364, 350) }
        ]);
        var policy = new FolderPortalPlacementPolicy([]);
        Assert.AreEqual(new Point(860, 120), policy.FindAvailablePosition(geometry, 340, 280));
        Assert.IsNull(policy.FindAvailablePosition(geometry, 341, 280));
    }

    [TestMethod]
    public void CollapsingAnEntry_ChangesOnlyVisibleHeightAndPreservesItsExpandedSize()
    {
        var portal = new FolderPortalInfo { X = 3, Y = 8, Width = 367, Height = 412, IsCollapsed = true };
        Assert.AreEqual(new Rect(3, 8, 367, 112), FolderPortalPlacementPolicy.Bounds(portal));
        portal.IsCollapsed = false;
        Assert.AreEqual(new Rect(3, 8, 367, 412), FolderPortalPlacementPolicy.Bounds(portal));
    }

    [STATestMethod]
    public void InitialPosition_ScansPrimaryByRowThenSecondaryAndClampsFallback()
    {
        using var desktop = new Desktop();
        var first = new Rect(100, 20, 408, 394);
        var second = new Rect(650, 0, 364, 350);
        desktop.SetScreens(second, first);
        Assert.AreEqual(new Point(124, 90), desktop.Find());

        desktop.Layout.Groups.Add(new GroupInfo { X = 0, Y = 90, Width = 150, Height = 140, IsSizeLocked = true });
        Assert.AreEqual(new Point(168, 90), desktop.Find());
        desktop.Layout.Groups.Clear();
        desktop.Layout.FreeIcons["top"] = new IconPosition { X = 230, Y = 30 };
        Assert.AreEqual(new Point(124, 134), desktop.Find());
        desktop.Layout.FreeIcons["bottom"] = new IconPosition { X = 230, Y = 160 };
        Assert.AreEqual(new Point(674, 70), desktop.Find());
        desktop.Layout.FreeIcons["other"] = new IconPosition { X = 700, Y = 80 };
        Assert.AreEqual(new Point(132, 100), desktop.Find());
        desktop.SetScreens(new Rect(40, 20, 300, 200));
        Assert.AreEqual(new Point(40, 20), desktop.Find());
    }

    [STATestMethod]
    public void Drag_UsesCollapsedBoundsAndGapButDropAndPointerUseExactEdges()
    {
        using var desktop = new Desktop();
        var portal = new FolderPortalInfo { Id = "Self", X = 10, Y = 20, IsCollapsed = true };
        desktop.Layout.FolderPortals.Add(portal);
        var touchingGap = new Rect(30, 139, 10, 10);
        Assert.IsFalse(desktop.Available(touchingGap));
        Assert.IsTrue(desktop.Available(new Rect(30, 139.1, 10, 10)));
        Assert.IsTrue(desktop.Available(touchingGap, "SELF"));
        Assert.IsFalse(desktop.Available(touchingGap, " "));
        Assert.IsFalse(desktop.Invoke<bool>("IntersectsFolderPortal", touchingGap, null));
        Assert.IsTrue(desktop.Invoke<bool>("IsPointOverFolderPortal", new Point(30, 132)));
        Assert.IsFalse(desktop.Invoke<bool>("IsPointOverFolderPortal", new Point(30, 133)));
        portal.IsCollapsed = false;
        Assert.IsTrue(desktop.Invoke<bool>("IntersectsFolderPortal", touchingGap, null));
        desktop.Layout.FolderPortals.Add(new FolderPortalInfo { X = 25, Y = 130 });
        Assert.IsFalse(desktop.Available(touchingGap, "self"));
    }

    [STATestMethod]
    public void Placement_RechecksVisiblePanelAndRecycleBinAtDropTime()
    {
        using var desktop = new Desktop();
        var atPanel = new Rect(210, 210, 25, 25);
        var panel = desktop.Window.ControlPanel;
        panel.Margin = new Thickness(200, 200, 0, 0);
        panel.Width = 320;
        panel.Height = 150;
        Assert.IsTrue(desktop.Available(atPanel));
        panel.Visibility = Visibility.Visible;
        Assert.IsFalse(desktop.Available(atPanel));
        Assert.IsTrue(desktop.Invoke<bool>("IsInteractiveClientPoint", new Point(210, 210)));
        panel.Visibility = Visibility.Collapsed;
        Assert.IsTrue(desktop.Available(atPanel));

        desktop.Layout.RecycleBinWidget.IsVisible = true;
        desktop.Window.RecycleBinWidget.Visibility = Visibility.Visible;
        desktop.Window.RecycleBinWidget.Margin = new Thickness(250, 200, 0, 0);
        Assert.IsFalse(desktop.Available(atPanel), "回收站外扩 8，入口外扩 7，恰好相接。");
        Assert.IsTrue(desktop.Available(new Rect(209, 210, 25, 25)));
        desktop.Layout.RecycleBinWidget.IsVisible = false;
        Assert.IsTrue(desktop.Available(atPanel));
    }

    private sealed class Desktop : IDisposable
    {
        private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
        public MainWindow Window { get; } = new(false, _ => { });
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");

        public Desktop()
        {
            Layout.Groups.Clear();
            Layout.FreeIcons.Clear();
            Layout.FolderPortals.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Window.ControlPanel.Visibility = Visibility.Collapsed;
            Window.RecycleBinWidget.Visibility = Visibility.Collapsed;
        }

        public void SetScreens(params Rect[] areas) =>
            typeof(MainWindow).GetField("_desktopGeometry", Instance)!.SetValue(Window,
                new DesktopGeometry(areas.Select((area, index) => new DesktopMonitorRegion
                {
                    Bounds = area, WorkArea = area, IsPrimary = index == areas.Length - 1
                }).ToArray()));

        public Point Find() => Invoke<Point>("FindInitialFolderPortalPosition", 340d, 280d);
        public bool Available(Rect bounds, string? except = null) =>
            Invoke<bool>("IsFolderPortalPlacementAvailable", bounds, except);
        public T Invoke<T>(string name, params object?[] args) =>
            (T)typeof(MainWindow).GetMethod(name, Instance)!.Invoke(Window, args)!;
        private T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, Instance)!.GetValue(Window)!;

        public void Dispose()
        {
            Window.DisposeFocusCountdown();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
        }
    }
}
