using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupCardGestureTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Drag_UsesReleasePositionForPlacementAndPortalCheck(bool blocked)
    {
        using var f = CreateFixture();
        var group = f.Layout.Groups.Single();
        var card = Card(f);
        PrepareDrag(f, group, card);
        if (blocked)
            f.Layout.FolderPortals.Add(new FolderPortalInfo { X = 590, Y = 405, Width = 300, Height = 210 });
        f.Set("_groupDragLastCanvasPoint", new Point(620, 410));
        f.Invoke("CompleteGroupDrag", true);

        Assert.AreEqual(blocked ? 40d : 600d, group.X);
        Assert.AreEqual(blocked ? 40d : 400d, group.Y);
        Assert.AreEqual(group.X, Canvas.GetLeft(card));
        Assert.AreEqual(group.Y, Canvas.GetTop(card));
        Assert.AreEqual(!blocked, f.Field<bool>("_layoutDirty"));
        Assert.AreEqual(blocked, f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsNull(f.Field<object?>("_draggedElement"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Drag_NarrowMonitorChangesSizeOnlyAfterValidDrop(bool blocked)
    {
        using var f = CreateFixture();
        var group = f.Layout.Groups.Single();
        var card = Card(f);
        var second = new Rect(1200, 0, 230, 600);
        f.Set("_desktopGeometry", new DesktopGeometry([
            f.Field<DesktopGeometry>("_desktopGeometry").PrimaryMonitor,
            new DesktopMonitorRegion { DeviceName = "narrow", Bounds = second, WorkArea = second }
        ]));
        PrepareDrag(f, group, card);
        Canvas.SetLeft(card, 1200);
        Canvas.SetTop(card, 80);
        f.Set("_groupDragLastCanvasPoint", new Point(1220, 90));
        if (blocked) f.Layout.FolderPortals.Add(new FolderPortalInfo { X = 1200, Y = 100 });
        f.Invoke("CompleteGroupDrag", true);
        Assert.AreEqual(blocked ? 40d : 1200d, group.X);
        Assert.AreEqual(blocked ? 280d : 230d, group.Width);
        Assert.AreEqual(group.Width, Outer(f).Width);
        Assert.AreEqual(!blocked, f.Field<bool>("_layoutDirty"));
        Assert.AreEqual(blocked, f.Window.UndoSmartLayoutButton.IsEnabled);
    }

    [STATestMethod]
    public void Drag_LateReleaseFromAnotherHeaderCannotFinishCurrentGesture()
    {
        using var f = CreateFixture();
        var card = Card(f);
        PrepareDrag(f, f.Layout.Groups.Single(), card);
        var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = UIElement.MouseLeftButtonUpEvent };
        f.Invoke("GroupHeader_MouseLeftButtonUp", new Border(), up);
        Assert.IsFalse(up.Handled);
        Assert.AreSame(card, f.Field<UIElement>("_draggedElement"));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        f.Invoke("CompleteGroupDrag", false);
    }

    [STATestMethod]
    public void Drag_ReplacedCardCannotSaveOverCurrentLayout()
    {
        using var f = CreateFixture();
        var group = f.Layout.Groups.Single();
        var old = Card(f);
        PrepareDrag(f, group, old);
        group.Name = "替换卡片";
        group.X = 200;
        f.Rebuild();
        Assert.AreNotSame(old, Card(f));
        f.Invoke("CompleteGroupDrag", true);
        Assert.AreEqual(200d, group.X);
        Assert.AreEqual(group.X, Canvas.GetLeft(Card(f)));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.IsNull(f.Field<object?>("_draggedElement"));
    }

    [STATestMethod]
    [DataRow("cancel")]
    [DataRow("reset")]
    [DataRow("return")]
    [DataRow("click")]
    [DataRow("locked")]
    public void Resize_OnlyCompletedChangesCanInvalidateUndoOrScheduleSave(string end)
    {
        using var f = CreateFixture();
        var thumb = Handle(f);
        var group = f.Layout.Groups.Single();
        var undo = f.Field<object>("_lastSmartLayoutSnapshot");
        thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
        if (end != "click") thumb.RaiseEvent(new DragDeltaEventArgs(70, 30));
        if (end == "return") thumb.RaiseEvent(new DragDeltaEventArgs(-70, -30));
        if (end == "reset") f.Invoke("ResetAllInteractionState", true);
        if (end == "locked") f.Layout.IsEditMode = false;
        thumb.RaiseEvent(new DragCompletedEventArgs(70, 30, end == "cancel"));

        Assert.AreEqual(280d, group.Width);
        Assert.AreEqual(200d, group.Height);
        Assert.AreEqual(group.Width, Outer(f).Width);
        Assert.AreEqual(group.Height, Outer(f).Height);
        Assert.AreSame(undo, f.Field<object?>("_lastSmartLayoutSnapshot"));
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
    }

    [STATestMethod]
    public void Resize_PreviewsChangesWithoutPublishingIntermediateDimensions()
    {
        using var f = CreateFixture();
        var thumb = Handle(f);
        var group = f.Layout.Groups.Single();
        thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
        Assert.IsTrue((bool)f.Invoke("IsUserInteractionActive")!);
        thumb.RaiseEvent(new DragDeltaEventArgs(30, 10));
        thumb.RaiseEvent(new DragDeltaEventArgs(40, 20));
        Assert.AreEqual(350d, Outer(f).Width);
        Assert.AreEqual(230d, Outer(f).Height);
        Assert.AreEqual(280d, group.Width);
        Assert.AreEqual(200d, group.Height);
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        thumb.RaiseEvent(new DragCompletedEventArgs(70, 30, false));
        Assert.AreEqual(350d, group.Width);
        Assert.AreEqual(230d, group.Height);
        Assert.IsFalse(f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsTrue(f.Field<bool>("_layoutDirty"));
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
    }

    [STATestMethod]
    public void Resize_ReplacedThumbCannotChangeSizeOrSaveNewCard()
    {
        using var f = CreateFixture();
        var old = Handle(f);
        var group = f.Layout.Groups.Single();
        old.RaiseEvent(new DragStartedEventArgs(0, 0));
        group.Name = "已更新";
        f.Rebuild();
        Assert.AreNotSame(old, Handle(f));
        old.RaiseEvent(new DragDeltaEventArgs(60, 30));
        old.RaiseEvent(new DragCompletedEventArgs(60, 30, false));
        Assert.AreEqual(280d, group.Width);
        Assert.AreEqual(200d, group.Height);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsFalse((bool)f.Invoke("IsUserInteractionActive")!);
    }

    [STATestMethod]
    public void Resize_CancelRestoresScrollOffsetClampedDuringPreview()
    {
        using var f = CreateFixture(items: 12);
        var thumb = Handle(f);
        var panel = f.Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels")["card"];
        panel.Measure(new Size(280, 120));
        panel.SetVerticalOffset(96);
        f.Set("_layoutDirty", false);
        thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
        thumb.RaiseEvent(new DragDeltaEventArgs(84, 400));
        panel.Measure(new Size(364, 540));
        Assert.AreEqual(0d, panel.VerticalOffset);
        thumb.RaiseEvent(new DragCompletedEventArgs(84, 400, true));
        panel.Measure(new Size(280, 120));
        Assert.AreEqual(96d, f.Layout.GroupScrollOffsets["card"]);
        Assert.AreEqual(96d, panel.VerticalOffset);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    private static Fixture CreateFixture(int items = 0)
    {
        var f = new Fixture(iconLoadService: new ShellIconLoadService((_, _) => null));
        f.Set("_desktopSnapshotInitialized", true);
        f.Set("_desktopGeometry", new DesktopGeometry([new DesktopMonitorRegion
        {
            DeviceName = "test", Bounds = new Rect(0, 0, 1200, 800),
            WorkArea = new Rect(0, 0, 1200, 800), IsPrimary = true
        }]));
        f.Layout.IsEditMode = true;
        var group = new GroupInfo { Id = "card", IsSizeLocked = true, X = 40, Y = 40, Width = 280, Height = 200 };
        for (int index = 0; index < items; index++)
        {
            var name = $"item-{index}.txt";
            f.Items[name] = Path.Combine(f.UserA, name);
            group.ItemNames.Add(name);
        }
        f.Layout.Groups.Clear();
        f.Layout.Groups.Add(group);
        f.Rebuild();
        f.Invoke("SetSmartLayoutUndoSnapshot", f.Invoke("CaptureGroupLayoutSnapshot")!);
        f.Set("_layoutDirty", false);
        return f;
    }

    private static Border Card(Fixture f) =>
        (Border)f.Field<Dictionary<string, FrameworkElement>>("_groupVisuals")["card"];

    private static Grid Outer(Fixture f) => (Grid)Card(f).Child;
    private static Thumb Handle(Fixture f) => Outer(f).Children.OfType<Thumb>().Single();

    private static void PrepareDrag(Fixture f, GroupInfo group, Border card)
    {
        f.Set("_draggedElement", card);
        f.Set("_draggedGroup", group);
        f.Set("_draggedIsGroup", true);
        f.Set("_groupDragMoved", true);
        f.Set("_groupDragCaptureElement", Outer(f).Children[0]);
        f.Set("_groupDragStartPosition", new Point(group.X, group.Y));
        f.Set("_dragStartOffset", new Point(20, 10));
        Canvas.SetLeft(card, 220);
        Canvas.SetTop(card, 120);
    }
}
