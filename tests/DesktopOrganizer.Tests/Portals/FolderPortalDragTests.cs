using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalDragTests
{
    [STATestMethod]
    public void Reuse_DuringDragKeepsPreviewUntilRelease()
    {
        using var f = new Fixture();
        var (portal, visual, _) = Preview(f);

        f.Invoke("EnsureFolderPortalVisuals");

        Assert.AreEqual(600d, Canvas.GetLeft(visual));
        Assert.AreEqual(600, Panel.GetZIndex(visual));
        Assert.AreEqual(40d, portal.X);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        f.Invoke("CancelFolderPortalDrag", true);
        Assert.AreEqual(600d, portal.X);
        Assert.AreEqual(120, Panel.GetZIndex(visual));
        Assert.IsTrue(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Detach_ReleasesDragBeforeOldHeaderCanCommit(bool remove)
    {
        using var f = new Fixture();
        var (portal, visual, header) = Preview(f);
        if (remove)
        {
            f.Layout.FolderPortals.Remove(portal);
            f.Invoke("EnsureFolderPortalVisuals");
        }
        else
        {
            portal.CurrentRelativePath = "another";
            f.Invoke("RefreshFolderPortalVisual", portal);
        }

        Assert.IsFalse(f.Window.IconCanvas.Children.Contains(visual));
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
        f.Invoke("FolderPortalHeader_MouseLeftButtonUp", header, Release());
        Assert.AreEqual(40d, portal.X);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    public void OldHeaderRelease_DoesNotCompleteAnotherDrag()
    {
        using var f = new Fixture();
        var (portal, visual, header) = Preview(f);
        var release = Release();
        f.Invoke("FolderPortalHeader_MouseLeftButtonUp", new Grid { Tag = portal }, release);

        Assert.IsFalse(release.Handled);
        Assert.AreSame(header, f.Field<FrameworkElement>("_folderPortalDragCaptureElement"));
        Assert.AreEqual(40d, portal.X);
        Assert.AreEqual(600d, Canvas.GetLeft(visual));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void LayoutMovedWhileDragging_NeitherCancelNorCommitOverwritesCurrentPosition(bool commit)
    {
        using var f = new Fixture();
        var (portal, visual, header) = Preview(f);
        portal.X = 100;
        portal.Y = 110;
        if (commit) f.Invoke("CancelFolderPortalDrag", true);
        else f.Invoke("FolderPortalHeader_LostMouseCapture", header, new MouseEventArgs(Mouse.PrimaryDevice, 0));

        Assert.AreEqual(new Point(100, 110), new Point(portal.X, portal.Y));
        Assert.AreEqual(new Point(100, 110), new Point(Canvas.GetLeft(visual), Canvas.GetTop(visual)));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
    }

    [STATestMethod]
    [DataRow("same")]
    [DataRow("invalid")]
    [DataRow("overlap")]
    [DataRow("paused")]
    public void Release_OnlySavesAnActualAllowedMove(string scenario)
    {
        using var f = new Fixture();
        var (portal, visual, _) = Preview(f);
        switch (scenario)
        {
            case "same": Canvas.SetLeft(visual, portal.X); break;
            case "invalid": Canvas.SetLeft(visual, double.NaN); break;
            case "overlap": f.Layout.FreeIcons["occupied"] = new IconPosition { X = 640, Y = 60 }; break;
            case "paused": f.Set("_organizerPaused", true); break;
        }
        f.Invoke("CancelFolderPortalDrag", true);
        Assert.AreEqual(40d, portal.X);
        Assert.AreEqual(40d, Canvas.GetLeft(visual));
        Assert.AreEqual(120, Panel.GetZIndex(visual));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
    }

    private static MouseButtonEventArgs Release() => new(Mouse.PrimaryDevice, 0, MouseButton.Left)
        { RoutedEvent = UIElement.MouseLeftButtonUpEvent };

    // 使用实际离屏卡片构造和更新路径，只注入已经越过拖动阈值的状态，不捕获真实鼠标。
    private static (FolderPortalInfo Portal, Border Visual, Grid Header) Preview(Fixture f)
    {
        f.Layout.IsEditMode = true;
        f.Window.ControlPanel.Visibility = Visibility.Collapsed;
        f.Layout.Groups.Clear();
        var area = new Rect(0, 0, 1200, 800);
        f.Set("_desktopGeometry", new DesktopGeometry([
            new DesktopMonitorRegion { IsPrimary = true, Bounds = area, WorkArea = area }
        ]));
        var portal = new FolderPortalInfo { RootPath = f.UserA, X = 40, Y = 40 };
        f.Layout.FolderPortals.Add(portal);
        f.Field<FolderPortalRefreshCoordinator>("_folderPortalRefresh").PrepareRead(portal);
        f.Invoke("RefreshFolderPortalVisual", portal);
        var visual = (Border)f.Field<Dictionary<string, FrameworkElement>>("_folderPortalVisuals")[portal.Id];
        var header = (Grid)((Grid)visual.Child).Children[0];
        f.Set("_draggedFolderPortal", portal);
        f.Set("_draggedFolderPortalVisual", visual);
        f.Set("_folderPortalDragCaptureElement", header);
        f.Set("_folderPortalDragStartPosition", new Point(portal.X, portal.Y));
        f.Set("_folderPortalDragMoved", true);
        Canvas.SetLeft(visual, 600);
        Panel.SetZIndex(visual, 600);
        return (portal, visual, header);
    }
}
