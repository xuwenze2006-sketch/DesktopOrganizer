using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class SmartLayoutUndoTests
{
    [STATestMethod]
    [DataRow(true, 329.9, 0.1, 4)]
    [DataRow(true, 330.0, -0.1, 3)]
    [DataRow(false, 329.9, 0.1, 3)]
    public void ResizeThumb_UpdatesIconColumnsBeforeDragCompletes(
        bool compact, double width, double change, int expectedColumns)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture(iconLoadService: new ShellIconLoadService((_, _) => null));
        var window = fixture.Window;
        DispatcherTimer timer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            var layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.CompactGroupLayout = compact;
            layout.IsEditMode = true;
            group.Width = width;
            group.ItemNames.AddRange(Enumerable.Range(0, 12).Select(i => $"item-{i}.txt"));
            var thumb = CreateResizeThumb(window, group);
            var panel = GetField<Dictionary<string, VirtualizingGroupPanel>>(window, "_groupItemPanels")[group.Id];
            panel.Measure(new Size(width - 20, 156));
            panel.Arrange(new Rect(0, 0, width - 20, 156));
            var first = (FrameworkElement)panel.Children[0];
            var fourth = (FrameworkElement)panel.Children[3];

            thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
            thumb.RaiseEvent(new DragDeltaEventArgs(change, 0));
            panel.Measure(new Size(width + change - 20, 156));
            panel.Arrange(new Rect(0, 0, width + change - 20, 156));

            Assert.AreEqual(expectedColumns == 4 ? 0d : compact ? 88d : 90d,
                fourth.TranslatePoint(new Point(), first).Y, 0.01);
            Assert.AreEqual(width + change - 20, panel.Width, 0.01);
            Assert.AreEqual(width, group.Width);
            Assert.IsFalse(group.IsSizeLocked);
            Assert.AreSame(panel,
                GetField<Dictionary<string, VirtualizingGroupPanel>>(window, "_groupItemPanels")[group.Id]);
            Assert.IsFalse(timer.IsEnabled); // 拖动预览不触发布局保存。
            thumb.RaiseEvent(new DragCompletedEventArgs(change, 0, false));
            Assert.IsTrue(group.IsSizeLocked);
            Assert.AreEqual(width + change, group.Width, 0.01);
        }
        finally
        {
            timer.Stop();
        }
    }

    [STATestMethod]
    public void CompleteGroupDrag_CommittedMoveInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            var draggedElement = new Border();
            Canvas.SetLeft(draggedElement, 180);
            Canvas.SetTop(draggedElement, 160);
            PrepareGroupDrag(window, group, draggedElement, moved: true);

            InvokeCompleteGroupDrag(window, commit: true);

            Assert.AreEqual(180, group.X, 0.01);
            Assert.AreEqual(160, group.Y, 0.01);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            Assert.IsNotNull(snapshot);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CompleteGroupDrag_CanceledMovePreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            var draggedElement = new Border();
            Canvas.SetLeft(draggedElement, 180);
            Canvas.SetTop(draggedElement, 160);
            PrepareGroupDrag(window, group, draggedElement, moved: true);

            InvokeCompleteGroupDrag(window, commit: false);

            Assert.AreEqual(40, group.X, 0.01);
            Assert.AreEqual(40, group.Y, 0.01);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CompleteGroupDrag_ReturnedToStartPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            var draggedElement = new Border();
            Canvas.SetLeft(draggedElement, 40);
            Canvas.SetTop(draggedElement, 40);
            PrepareGroupDrag(window, group, draggedElement, moved: true);

            InvokeCompleteGroupDrag(window, commit: true);

            Assert.AreEqual(40, group.X, 0.01);
            Assert.AreEqual(40, group.Y, 0.01);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ResizeThumb_DimensionChangeInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            GetField<AppLayoutData>(window, "_appLayout").IsEditMode = true;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            ResizeGroup(window, group, horizontalChange: 24, verticalChange: 18);

            Assert.AreEqual(304, group.Width, 0.01);
            Assert.AreEqual(218, group.Height, 0.01);
            Assert.IsTrue(group.IsSizeLocked);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            Assert.IsNotNull(snapshot);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ResizeThumb_ZeroDimensionChangePreservesLockAndUndo(bool initiallyLocked)
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            group.IsSizeLocked = initiallyLocked;
            GetField<AppLayoutData>(window, "_appLayout").IsEditMode = true;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            ResizeGroup(window, group, horizontalChange: 0, verticalChange: 0);

            Assert.AreEqual(280, group.Width, 0.01);
            Assert.AreEqual(200, group.Height, 0.01);
            Assert.AreEqual(initiallyLocked, group.IsSizeLocked);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
            Assert.IsFalse(layoutSaveTimer.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ResizeThumb_SubpixelChangeOnLockedGroupInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            group.IsSizeLocked = true;
            GetField<AppLayoutData>(window, "_appLayout").IsEditMode = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            ResizeGroup(window, group, horizontalChange: 0.005, verticalChange: 0);

            Assert.AreEqual(280.005, group.Width, 0.0001);
            Assert.AreEqual(200, group.Height, 0.0001);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ToggleGroupCollapsed_InvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareGroup(window);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokePrivateMethod(window, "ToggleGroupCollapsed", group);

            Assert.IsTrue(group.IsCollapsed);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            Assert.IsNotNull(snapshot);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ToggleAllGroupsCollapsed_InvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo firstGroup = PrepareGroup(window);
            GroupInfo secondGroup = new()
            {
                Id = "second-group",
                Name = "已收起分类",
                X = 340,
                Y = 40,
                Width = 280,
                Height = 200,
                IsCollapsed = true
            };
            GetField<AppLayoutData>(window, "_appLayout").Groups.Add(secondGroup);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokePrivateMethod(window, "ToggleAllGroupsCollapsed");

            Assert.IsTrue(firstGroup.IsCollapsed);
            Assert.IsTrue(secondGroup.IsCollapsed);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            Assert.IsNotNull(snapshot);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    [DataRow(true, true)]
    [DataRow(false, false)]
    public void LocateDesktopSearchResult_OnlyInvalidatesUndoWhenItExpandsGroup(
        bool initiallyCollapsed,
        bool shouldInvalidateUndo)
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Located.txt";
            GroupInfo group = PrepareGroup(window);
            group.IsCollapsed = initiallyCollapsed;
            group.IsSizeLocked = true;
            group.ItemNames = [itemName];
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            window.LocateDesktopSearchResult(itemName);

            Assert.IsFalse(group.IsCollapsed);
            if (shouldInvalidateUndo)
            {
                Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
                Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            }
            else
            {
                Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
                Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
            }
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AutoFitGroupAndUnlock_LockStateChangeInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            double fittedWidth = group.Width;
            double fittedHeight = group.Height;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeAutoFitGroupAndUnlock(window, group);

            Assert.AreEqual(fittedWidth, group.Width);
            Assert.AreEqual(fittedHeight, group.Height);
            Assert.IsFalse(group.IsSizeLocked);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AutoFitGroupAndUnlock_SubpixelDimensionChangeInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            double fittedWidth = group.Width;
            group.Width += 0.25;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeAutoFitGroupAndUnlock(window, group);

            Assert.AreEqual(fittedWidth, group.Width);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AutoFitGroupAndUnlock_PositionClampInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            double fittedWidth = group.Width;
            double fittedHeight = group.Height;
            group.X = 1_000_000;
            group.Y = 1_000_000;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeAutoFitGroupAndUnlock(window, group);

            Assert.AreEqual(fittedWidth, group.Width);
            Assert.AreEqual(fittedHeight, group.Height);
            Assert.AreEqual(1200 - fittedWidth, group.X, 0.001);
            Assert.AreEqual(800 - fittedHeight, group.Y, 0.001);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AutoFitGroupAndUnlock_UnchangedLayoutPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeAutoFitGroupAndUnlock(window, group);

            Assert.IsFalse(group.IsSizeLocked);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AutoFitGroupAndUnlock_RebuildSizeChangeInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            group.ItemNames = ["Missing-A.txt", "Missing-B.txt"];
            InvokeAutoFitGroup(window, group);
            Assert.AreEqual(220, group.Width);
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeAutoFitGroupAndUnlock(window, group);

            Assert.IsEmpty(group.ItemNames);
            Assert.AreEqual(190, group.Width);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CompactGroupLayoutToggle_SizeChangeInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            Assert.AreEqual(190, group.Width);
            Assert.AreEqual(142, group.Height);
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            window.CompactGroupLayoutToggle.IsChecked = true;

            InvokeCompactGroupLayoutToggle(window);

            Assert.IsTrue(GetField<AppLayoutData>(window, "_appLayout").CompactGroupLayout);
            Assert.AreEqual(180, group.Width);
            Assert.AreEqual(140, group.Height);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CompactGroupLayoutToggle_UnchangedLockedGroupPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, group);
            group.IsSizeLocked = true;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            window.CompactGroupLayoutToggle.IsChecked = true;

            InvokeCompactGroupLayoutToggle(window);

            Assert.IsTrue(GetField<AppLayoutData>(window, "_appLayout").CompactGroupLayout);
            Assert.AreEqual(40, group.X);
            Assert.AreEqual(40, group.Y);
            Assert.AreEqual(190, group.Width);
            Assert.AreEqual(142, group.Height);
            Assert.IsFalse(group.IsCollapsed);
            Assert.IsTrue(group.IsSizeLocked);
            Assert.HasCount(1, GetField<AppLayoutData>(window, "_appLayout").Groups);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CompactGroupLayoutToggle_CollisionRearrangementInvalidatesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo firstGroup = PrepareAutoFitGroup(window);
            InvokeAutoFitGroup(window, firstGroup);
            firstGroup.IsSizeLocked = true;
            var secondGroup = new GroupInfo
            {
                Id = "second-group",
                Name = "重叠分类",
                X = firstGroup.X,
                Y = firstGroup.Y,
                Width = firstGroup.Width,
                Height = firstGroup.Height,
                IsSizeLocked = true
            };
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.Groups.Add(secondGroup);
            layout.ReserveTemporaryWorkspace = false;
            layout.RecycleBinWidget.IsVisible = false;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            window.CompactGroupLayoutToggle.IsChecked = true;

            InvokeCompactGroupLayoutToggle(window);

            Assert.IsTrue(layout.CompactGroupLayout);
            Assert.IsFalse(new Rect(
                firstGroup.X,
                firstGroup.Y,
                firstGroup.Width,
                firstGroup.Height).IntersectsWith(new Rect(
                    secondGroup.X,
                    secondGroup.Y,
                    secondGroup.Width,
                    secondGroup.Height)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void AddManualGroup_InvalidatesUndoWhenNewGroupOccupiesSnapshotPosition()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.Groups.Clear();
            layout.FolderPortals.Clear();
            layout.CompactGroupLayout = false;
            layout.RecycleBinWidget.IsVisible = false;
            SetField(
                window,
                "_desktopGeometry",
                new DesktopGeometry(
                [
                    new DesktopMonitorRegion
                    {
                        DeviceName = "TEST",
                        Bounds = new Rect(0, 0, 1200, 800),
                        WorkArea = new Rect(0, 0, 1200, 800),
                        IsPrimary = true
                    }
                ]));
            var existingGroup = new GroupInfo
            {
                Id = "existing-group",
                Name = "现有分类",
                X = 20,
                Y = 112,
                Width = 190,
                Height = 134,
                IsSizeLocked = true
            };
            layout.Groups.Add(existingGroup);
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;

            InvokePrivateMethod(window, "AddManualGroup", "后来新增");

            GroupInfo newGroup = layout.Groups.Single(group =>
                !group.Id.Equals(existingGroup.Id, StringComparison.OrdinalIgnoreCase));
            Assert.AreEqual(20, newGroup.X, 0.001);
            Assert.AreEqual(112, newGroup.Y, 0.001);
            Assert.AreEqual(500, existingGroup.X, 0.001);
            Assert.AreEqual(400, existingGroup.Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                112,
                existingGroup.Width,
                existingGroup.Height).IntersectsWith(new Rect(
                    newGroup.X,
                    newGroup.Y,
                    newGroup.Width,
                    newGroup.Height)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void DeleteGroup_InvalidatesUndoWhenReleasedIconOccupiesSnapshotPosition()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Released.txt";
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.Groups.Clear();
            layout.FolderPortals.Clear();
            layout.SnapToGrid = false;
            layout.CompactGroupLayout = false;
            layout.RecycleBinWidget.IsVisible = false;
            SetField(
                window,
                "_desktopGeometry",
                new DesktopGeometry(
                [
                    new DesktopMonitorRegion
                    {
                        DeviceName = "TEST",
                        Bounds = new Rect(0, 0, 1200, 800),
                        WorkArea = new Rect(0, 0, 1200, 800),
                        IsPrimary = true
                    }
                ]));
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            var remainingGroup = new GroupInfo
            {
                Id = "remaining-group",
                Name = "保留分类",
                X = 20,
                Y = 256,
                Width = 190,
                Height = 134,
                IsSizeLocked = true
            };
            var deletedGroup = new GroupInfo
            {
                Id = "deleted-group",
                Name = "待删除分类",
                X = 500,
                Y = 400,
                Width = 190,
                Height = 134,
                IsSizeLocked = true,
                ItemNames = [itemName]
            };
            layout.Groups.Add(remainingGroup);
            layout.Groups.Add(deletedGroup);
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            remainingGroup.X = 500;
            remainingGroup.Y = 400;
            deletedGroup.X = 20;
            deletedGroup.Y = 112;

            InvokePrivateMethod(window, "DeleteGroup", deletedGroup);

            Assert.HasCount(1, layout.Groups);
            Assert.AreSame(remainingGroup, layout.Groups[0]);
            Assert.AreEqual(500, remainingGroup.X, 0.001);
            Assert.AreEqual(400, remainingGroup.Y, 0.001);
            Assert.IsTrue(layout.FreeIcons.TryGetValue(itemName, out IconPosition? releasedPosition));
            Assert.IsNotNull(releasedPosition);
            Assert.AreEqual(20, releasedPosition.X, 0.001);
            Assert.AreEqual(256, releasedPosition.Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                256,
                remainingGroup.Width,
                remainingGroup.Height).Contains(new Point(
                    releasedPosition.X,
                    releasedPosition.Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RemoveFromGroup_InvalidatesUndoAfterAutoFitChangesGroupSize()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.SnapToGrid = false;
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in new[] { "A.txt", "B.txt", "C.txt" })
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }

            group.ItemNames = ["A.txt", "B.txt", "C.txt"];
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.IsSizeLocked = false;
            InvokeAutoFitGroup(window, group);
            Assert.AreEqual(280, group.Width, 0.001);

            InvokePrivateMethod(window, "RemoveFromGroup", group, "C.txt");

            CollectionAssert.AreEqual(new[] { "A.txt", "B.txt" }, group.ItemNames);
            Assert.IsTrue(layout.FreeIcons.ContainsKey("C.txt"));
            Assert.AreEqual(220, group.Width, 0.001);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RemoveFromLockedGroup_InvalidatesUndoWhenReleasedIconOccupiesSnapshotPosition()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Released.txt";
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.SnapToGrid = false;
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            group.ItemNames = [itemName];
            group.X = 222;
            group.Y = 112;
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.X = 20;

            InvokePrivateMethod(window, "RemoveFromGroup", group, itemName);

            Assert.IsEmpty(group.ItemNames);
            Assert.AreEqual(20, group.X, 0.001);
            Assert.AreEqual(190, group.Width, 0.001);
            Assert.IsTrue(layout.FreeIcons.TryGetValue(itemName, out IconPosition? releasedPosition));
            Assert.IsNotNull(releasedPosition);
            Assert.AreEqual(222, releasedPosition.X, 0.001);
            Assert.AreEqual(112, releasedPosition.Y, 0.001);
            Assert.IsTrue(new Rect(
                222,
                112,
                group.Width,
                group.Height).Contains(new Point(
                    releasedPosition.X,
                    releasedPosition.Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RemoveSelectedItemsFromLockedGroup_InvalidatesUndoBeforeReleasedIconsOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string existingFreeName = "Existing.txt";
            const string firstName = "Released-A.txt";
            const string secondName = "Released-B.txt";
            const string remainingName = "Remaining.txt";
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.SnapToGrid = false;
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            layout.FreeIcons[existingFreeName] = new IconPosition { X = 250, Y = 640 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in new[]
                     {
                         existingFreeName,
                         firstName,
                         secondName,
                         remainingName
                     })
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }

            group.ItemNames = [firstName, secondName, remainingName];
            group.ManuallyAssignedItemNames = [firstName, secondName, remainingName];
            group.X = 250;
            group.Y = 460;
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.X = 48;
            group.Y = 640;
            HashSet<string> selectedItemNames = GetField<HashSet<string>>(
                window,
                "_selectedItemNames");
            selectedItemNames.Add(firstName);
            selectedItemNames.Add(secondName);

            InvokePrivateMethod(window, "RemoveSelectedItemsFromGroups");

            CollectionAssert.AreEqual(new[] { remainingName }, group.ItemNames);
            CollectionAssert.AreEqual(new[] { remainingName }, group.ManuallyAssignedItemNames);
            Assert.IsEmpty(selectedItemNames);
            Assert.AreEqual(250, layout.FreeIcons[existingFreeName].X, 0.001);
            Assert.AreEqual(640, layout.FreeIcons[existingFreeName].Y, 0.001);
            Assert.AreEqual(250, layout.FreeIcons[firstName].X, 0.001);
            Assert.AreEqual(550, layout.FreeIcons[firstName].Y, 0.001);
            Assert.AreEqual(250, layout.FreeIcons[secondName].X, 0.001);
            Assert.AreEqual(460, layout.FreeIcons[secondName].Y, 0.001);
            Assert.AreEqual(
                90,
                layout.FreeIcons[firstName].Y - layout.FreeIcons[secondName].Y,
                0.001);
            var snapshotBounds = new Rect(250, 460, 190, 134);
            Assert.IsTrue(snapshotBounds.Contains(new Point(
                layout.FreeIcons[firstName].X,
                layout.FreeIcons[firstName].Y)));
            Assert.IsTrue(snapshotBounds.Contains(new Point(
                layout.FreeIcons[secondName].X,
                layout.FreeIcons[secondName].Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void MoveSelectedItemsToGroup_InvalidatesUndoAfterTargetAutoFitChangesSize()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo targetGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in new[] { "A.txt", "B.txt", "C.txt" })
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }

            targetGroup.ItemNames = ["A.txt"];
            targetGroup.Width = 190;
            targetGroup.Height = 134;
            targetGroup.IsSizeLocked = true;
            layout.FreeIcons["B.txt"] = new IconPosition { X = 400, Y = 120 };
            layout.FreeIcons["C.txt"] = new IconPosition { X = 500, Y = 120 };
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            targetGroup.IsSizeLocked = false;
            HashSet<string> selectedItemNames = GetField<HashSet<string>>(
                window,
                "_selectedItemNames");
            selectedItemNames.Clear();
            selectedItemNames.UnionWith(["B.txt", "C.txt"]);

            InvokePrivateMethod(window, "MoveSelectedItemsToGroup", targetGroup);

            Assert.IsTrue(targetGroup.ItemNames.ToHashSet(StringComparer.OrdinalIgnoreCase)
                .SetEquals(["A.txt", "B.txt", "C.txt"]));
            Assert.IsFalse(layout.FreeIcons.ContainsKey("B.txt"));
            Assert.IsFalse(layout.FreeIcons.ContainsKey("C.txt"));
            Assert.IsEmpty(selectedItemNames);
            Assert.AreEqual(280, targetGroup.Width, 0.001);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void MoveSelectedItemsToGroup_WhenSelectionAlreadyInTarget_PreservesUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Already-grouped.txt";
            GroupInfo targetGroup = PrepareAutoFitGroup(window);
            targetGroup.ItemNames = [itemName];
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            HashSet<string> selectedItemNames = GetField<HashSet<string>>(
                window,
                "_selectedItemNames");
            selectedItemNames.Clear();
            selectedItemNames.Add(itemName);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokePrivateMethod(window, "MoveSelectedItemsToGroup", targetGroup);

            CollectionAssert.AreEqual(new[] { itemName }, targetGroup.ItemNames);
            Assert.IsTrue(selectedItemNames.SetEquals([itemName]));
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyVirtualGroupDrop_FromFreeIconInvalidatesUndoBeforeGroupsCanOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string freeName = "C.txt";
            GroupInfo targetGroup = PrepareAutoFitGroup(window);
            var neighborGroup = new GroupInfo
            {
                Id = "neighbor-group",
                Name = "相邻分类",
                X = 252,
                Y = 100,
                Width = 190,
                Height = 134,
                IsSizeLocked = true
            };
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.Groups.Add(neighborGroup);
            layout.FreeIcons.Clear();
            layout.FreeIcons[freeName] = new IconPosition { X = 700, Y = 100 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in new[] { "A.txt", "B.txt", freeName })
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }

            targetGroup.ItemNames = ["A.txt", "B.txt"];
            targetGroup.X = 20;
            targetGroup.Y = 100;
            targetGroup.Width = 220;
            targetGroup.Height = 134;
            targetGroup.IsSizeLocked = false;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            targetGroup.X = 500;

            GroupItemDropResult result = (GroupItemDropResult)(InvokePrivateMethod(
                window,
                "ApplyVirtualGroupDrop",
                freeName,
                null!,
                targetGroup,
                2,
                new[] { "A.txt", "B.txt" })
                ?? throw new AssertFailedException("虚拟归组没有返回结果。"));

            Assert.IsTrue(result.Applied);
            Assert.IsTrue(result.Changed);
            CollectionAssert.AreEqual(
                new[] { "A.txt", "B.txt", freeName },
                targetGroup.ItemNames);
            Assert.IsFalse(layout.FreeIcons.ContainsKey(freeName));
            Assert.AreEqual(280, targetGroup.Width, 0.001);
            Assert.IsTrue(new Rect(
                20,
                100,
                targetGroup.Width,
                targetGroup.Height).IntersectsWith(new Rect(
                    neighborGroup.X,
                    neighborGroup.Y,
                    neighborGroup.Width,
                    neighborGroup.Height)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyVirtualGroupDrop_SameGroupReorderPreservesUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            GetField<AppLayoutData>(window, "_appLayout").FreeIcons.Clear();
            group.ItemNames = ["A.txt", "B.txt", "C.txt"];
            group.SortMode = GroupSortMode.Custom;
            group.IsSizeLocked = true;
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in group.ItemNames)
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            GroupItemDropResult result = (GroupItemDropResult)(InvokePrivateMethod(
                window,
                "ApplyVirtualGroupDrop",
                "B.txt",
                group,
                group,
                3,
                new[] { "A.txt", "B.txt", "C.txt" })
                ?? throw new AssertFailedException("虚拟归组没有返回结果。"));

            Assert.IsTrue(result.Applied);
            Assert.IsTrue(result.Changed);
            Assert.IsFalse(result.MovedBetweenGroups);
            CollectionAssert.AreEqual(
                new[] { "A.txt", "C.txt", "B.txt" },
                group.ItemNames);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CommitFreeIconDrop_FromGroupInvalidatesUndoBeforeIconCanBeCovered()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Released.txt";
            GroupInfo sourceGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            sourceGroup.ItemNames = [itemName];
            sourceGroup.ManuallyAssignedItemNames = [itemName];
            sourceGroup.X = 222;
            sourceGroup.Y = 112;
            sourceGroup.Width = 190;
            sourceGroup.Height = 134;
            sourceGroup.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            sourceGroup.X = 20;
            var releasedPosition = new IconPosition { X = 222, Y = 112 };

            bool changed = (bool)(InvokePrivateMethod(
                window,
                "CommitFreeIconDrop",
                itemName,
                sourceGroup,
                releasedPosition) ?? false);

            Assert.IsTrue(changed);
            Assert.IsEmpty(sourceGroup.ItemNames);
            Assert.IsEmpty(sourceGroup.ManuallyAssignedItemNames);
            Assert.AreSame(releasedPosition, layout.FreeIcons[itemName]);
            Assert.AreEqual(20, sourceGroup.X, 0.001);
            Assert.IsTrue(new Rect(
                222,
                112,
                sourceGroup.Width,
                sourceGroup.Height).Contains(new Point(
                    releasedPosition.X,
                    releasedPosition.Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    [DataRow("all")]
    [DataRow("single")]
    [DataRow("enable-snap")]
    public void GridAlignment_MovedIconInvalidatesUndoBeforeOldGroupCanCoverIt(string entry)
    {
        MainWindow window = PrepareGridAlignmentUndo(out GroupInfo group, out AppLayoutData layout);
        try
        {
            var oldGroupBounds = new Rect(560, 135, 190, 134);
            group.X = oldGroupBounds.X;
            group.Y = oldGroupBounds.Y;
            group.Width = oldGroupBounds.Width;
            group.Height = oldGroupBounds.Height;
            layout.FreeIcons["Align.txt"] = new IconPosition { X = 560, Y = 30 };
            Assert.IsFalse(oldGroupBounds.IntersectsWith(new Rect(560, 30, 90, 90)));
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.X = 20;
            group.Y = 400;

            InvokeGridAlignment(window, entry);

            IconPosition aligned = layout.FreeIcons["Align.txt"];
            Assert.AreEqual(560, aligned.X, 0.001);
            Assert.AreEqual(70, aligned.Y, 0.001);
            Assert.IsTrue(oldGroupBounds.IntersectsWith(new Rect(aligned.X, aligned.Y, 90, 90)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
            InvokePrivateMethod(window, "UndoSmartLayoutButton_Click", window.UndoSmartLayoutButton, new RoutedEventArgs());
            Assert.AreEqual(20, group.X, 0.001);
            Assert.AreEqual(400, group.Y, 0.001);
        }
        finally { DisposeGridAlignmentWindow(window); }
    }

    [STATestMethod]
    [DataRow("all", false)]
    [DataRow("single", false)]
    [DataRow("all", true)]
    [DataRow("single", true)]
    public void GridAlignment_UnchangedOrUnavailablePositionPreservesUndo(string entry, bool blocked)
    {
        MainWindow window = PrepareGridAlignmentUndo(out GroupInfo group, out AppLayoutData layout);
        try
        {
            group.X = group.Y = 0;
            group.Width = blocked ? 1200 : 190;
            group.Height = blocked ? 800 : 134;
            var original = new IconPosition { X = 560, Y = blocked ? 30 : 70 };
            layout.FreeIcons["Align.txt"] = original;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokeGridAlignment(window, entry);

            Assert.AreEqual(original.X, layout.FreeIcons["Align.txt"].X, 0.001);
            Assert.AreEqual(original.Y, layout.FreeIcons["Align.txt"].Y, 0.001);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally { DisposeGridAlignmentWindow(window); }
    }

    [STATestMethod]
    public void GridAlignment_EmptyBatchPreservesUndo()
    {
        MainWindow window = PrepareGridAlignmentUndo(out _, out _);
        try
        {
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            var result = ((int AlignedCount, int SkippedCount))InvokePrivateMethod(window, "ApplyGridAlignmentToFreeIcons")!;

            Assert.AreEqual((0, 0), result);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally { DisposeGridAlignmentWindow(window); }
    }

    private static MainWindow PrepareGridAlignmentUndo(out GroupInfo group, out AppLayoutData layout)
    {
        var window = new MainWindow(false, backgroundLayoutWriter: _ => { });
        group = PrepareAutoFitGroup(window);
        group.IsSizeLocked = true;
        layout = GetField<AppLayoutData>(window, "_appLayout");
        layout.SnapToGrid = false;
        layout.RecycleBinWidget.IsVisible = false;
        layout.FreeIcons.Clear();
        GetField<Dictionary<string, string>>(window, "_desktopItems")["Align.txt"] = @"C:\Desktop\Align.txt";
        return window;
    }

    private static void InvokeGridAlignment(MainWindow window, string entry)
    {
        if (entry == "single") InvokePrivateMethod(window, "AlignSingleIconToGrid", "Align.txt");
        else if (entry == "enable-snap")
        {
            window.SnapToGridToggle.IsChecked = true;
            InvokePrivateMethod(window, "SnapToGridToggle_Click", window.SnapToGridToggle, new RoutedEventArgs());
        }
        else InvokePrivateMethod(window, "AlignFreeIconsToGrid", true);
    }

    private static void DisposeGridAlignmentWindow(MainWindow window)
    {
        SetField(window, "_isClosing", true);
        GetField<DispatcherTimer>(window, "_layoutSaveTimer").Stop();
        GetField<CancellationTokenSource>(window, "_lifetimeCts").Cancel();
        GetField<FileOperationService>(window, "_fileOperationService").Dispose();
        GetField<ShellIconLoadService>(window, "_shellIconLoadService").Dispose();
    }

    [STATestMethod]
    public void CommitFreeIconDrop_FreeIconMovedIntoSnapshotGroupPositionInvalidatesUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Moved.txt";
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            group.X = 222;
            group.Y = 112;
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.X = 20;
            group.Y = 400;
            var finalPosition = new IconPosition { X = 222, Y = 112 };

            bool changed = (bool)(InvokePrivateMethod(
                window,
                "CommitFreeIconDrop",
                itemName,
                null!,
                finalPosition) ?? false);

            Assert.IsTrue(changed);
            Assert.AreSame(finalPosition, layout.FreeIcons[itemName]);
            Assert.IsTrue(new Rect(
                222,
                112,
                190,
                134).Contains(new Point(finalPosition.X, finalPosition.Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CommitFreeIconDrop_FreeIconReturnedToSamePositionPreservesUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Unchanged.txt";
            PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            bool changed = (bool)(InvokePrivateMethod(
                window,
                "CommitFreeIconDrop",
                itemName,
                null!,
                new IconPosition { X = 700, Y = 100 }) ?? true);

            Assert.IsFalse(changed);
            Assert.AreEqual(700, layout.FreeIcons[itemName].X, 0.001);
            Assert.AreEqual(100, layout.FreeIcons[itemName].Y, 0.001);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void TryCommitPushPreview_DraggedOnlyMoveInvalidatesUndoBeforeItCanBeCovered()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string draggedName = "Dragged.txt";
            const string stationaryName = "Stationary.txt";
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            layout.FreeIcons[draggedName] = new IconPosition { X = 700, Y = 100 };
            layout.FreeIcons[stationaryName] = new IconPosition { X = 900, Y = 100 };
            group.X = 222;
            group.Y = 112;
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.X = 20;
            group.Y = 400;
            var originalPositions = new Dictionary<string, IconPosition>(
                StringComparer.OrdinalIgnoreCase)
            {
                [draggedName] = new IconPosition { X = 700, Y = 100 },
                [stationaryName] = new IconPosition { X = 900, Y = 100 }
            };
            var previewPositions = new Dictionary<string, IconPosition>(
                StringComparer.OrdinalIgnoreCase)
            {
                [draggedName] = new IconPosition { X = 222, Y = 112 },
                [stationaryName] = new IconPosition { X = 900, Y = 100 }
            };
            SetField(window, "_pushPreviewOriginalPositions", originalPositions);
            SetField(window, "_pushPreviewPositions", previewPositions);
            SetField(window, "_pushPreviewDraggedName", draggedName);
            var dragged = new Border();
            object[] arguments = [draggedName, dragged, -1];

            bool committed = (bool)(InvokePrivateMethod(
                window,
                "TryCommitPushPreview",
                arguments) ?? false);

            Assert.IsTrue(committed);
            Assert.AreEqual(0, (int)arguments[2]);
            Assert.AreEqual(222, layout.FreeIcons[draggedName].X, 0.001);
            Assert.AreEqual(112, layout.FreeIcons[draggedName].Y, 0.001);
            Assert.IsTrue(new Rect(
                222,
                112,
                190,
                134).Contains(new Point(
                    layout.FreeIcons[draggedName].X,
                    layout.FreeIcons[draggedName].Y)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RebuildDesktopIcons_MissingGroupItemInvalidatesStaleLockedUndoSize()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            group.ItemNames = ["A.txt", "B.txt", "C.txt"];
            group.Width = 190;
            group.Height = 134;
            group.IsSizeLocked = true;
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in group.ItemNames)
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            group.IsSizeLocked = false;
            InvokeAutoFitGroup(window, group);
            Assert.AreEqual(280, group.Width, 0.001);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
            desktopItems.Remove("C.txt");

            InvokePrivateMethod(window, "RebuildDesktopIconsAndSaveLayout");

            CollectionAssert.AreEqual(new[] { "A.txt", "B.txt" }, group.ItemNames);
            Assert.AreEqual(220, group.Width, 0.001);
            Assert.IsFalse(group.IsSizeLocked);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RebuildDesktopIcons_UnchangedGroupPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            GroupInfo group = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            group.ItemNames = ["A.txt", "B.txt"];
            group.Width = 220;
            group.Height = 142;
            group.IsSizeLocked = false;
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            foreach (string name in group.ItemNames)
            {
                desktopItems[name] = $@"C:\Desktop\{name}";
            }
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokePrivateMethod(window, "RebuildDesktopIconsAndSaveLayout");

            CollectionAssert.AreEqual(new[] { "A.txt", "B.txt" }, group.ItemNames);
            Assert.AreEqual(220, group.Width, 0.001);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyRulePlan_NewGroupInvalidatesUndoBeforeOldLocationCanOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "RuleItem.txt";
            const string itemPath = @"C:\Desktop\RuleItem.txt";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = itemPath;
            existingGroup.X = 20;
            existingGroup.Y = 112;
            existingGroup.Width = 190;
            existingGroup.Height = 134;
            existingGroup.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;
            var rule = new UserOrganizationRuleInfo
            {
                Id = "rule-1",
                Name = "文档规则"
            };
            var plan = new OrganizationRuleExecutionPlan(
                rule.Id,
                [
                    new OrganizationRulePlannedAction(
                        itemName,
                        itemPath,
                        OrganizationRuleAction.AddToVirtualGroup(rule.Id, "规则文档"),
                        "扩展名命中")
                ]);

            (bool applied, bool changed, string error) = InvokeRulePlan(window, rule, plan);

            GroupInfo createdGroup = layout.Groups.Single(group =>
                group.UserRuleId == rule.Id);
            Assert.IsTrue(applied);
            Assert.IsTrue(changed);
            Assert.AreEqual(string.Empty, error);
            Assert.AreEqual(20, createdGroup.X, 0.001);
            Assert.AreEqual(112, createdGroup.Y, 0.001);
            CollectionAssert.Contains(createdGroup.ItemNames, itemName);
            Assert.IsFalse(layout.FreeIcons.ContainsKey(itemName));
            Assert.IsTrue(new Rect(
                20,
                112,
                190,
                134).IntersectsWith(new Rect(
                    createdGroup.X,
                    createdGroup.Y,
                    createdGroup.Width,
                    createdGroup.Height)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyRulePlan_MoveBetweenGroupsInvalidatesBeforeDeferredSourceAutoFit()
    {
        var window = new MainWindow(startQuietly: false);
        SetField(window, "_desktopSnapshotInitialized", true);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string remainingName = "A.txt";
            const string movedName = "B.txt";
            GroupInfo sourceGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            sourceGroup.Name = "源规则组";
            sourceGroup.UserRuleId = "source-rule";
            sourceGroup.ItemNames = [remainingName, movedName];
            sourceGroup.Width = 220;
            sourceGroup.Height = 134;
            sourceGroup.IsSizeLocked = false;
            var rule = new UserOrganizationRuleInfo
            {
                Id = "target-rule",
                Name = "迁移规则"
            };
            var targetGroup = new GroupInfo
            {
                Id = "target-group",
                Name = "目标规则组",
                UserRuleId = rule.Id,
                X = 500,
                Y = 400,
                Width = 190,
                Height = 134,
                IsSizeLocked = true
            };
            layout.Groups.Add(targetGroup);
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[remainingName] = $@"C:\Desktop\{remainingName}";
            desktopItems[movedName] = $@"C:\Desktop\{movedName}";
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            var plan = new OrganizationRuleExecutionPlan(
                rule.Id,
                [
                    new OrganizationRulePlannedAction(
                        movedName,
                        desktopItems[movedName],
                        OrganizationRuleAction.AddToVirtualGroup(rule.Id, targetGroup.Name),
                        "规则迁移")
                ]);

            (bool applied, bool changed, string error) = InvokeRulePlan(window, rule, plan);

            Assert.IsTrue(applied);
            Assert.IsTrue(changed);
            Assert.AreEqual(string.Empty, error);
            CollectionAssert.AreEqual(new[] { remainingName }, sourceGroup.ItemNames);
            CollectionAssert.AreEqual(new[] { movedName }, targetGroup.ItemNames);
            Assert.AreEqual(220, sourceGroup.Width, 0.001);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);

            InvokePrivateMethod(window, "RebuildDesktopIconsAndSaveLayout");

            Assert.AreEqual(190, sourceGroup.Width, 0.001);
            Assert.IsTrue(targetGroup.IsSizeLocked);
            Assert.AreEqual(190, targetGroup.Width, 0.001);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyRulePlan_TagOnlyChangePreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "RuleItem.txt";
            const string itemPath = @"C:\Desktop\RuleItem.txt";
            PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.ItemTags.Clear();
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = itemPath;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            var rule = new UserOrganizationRuleInfo
            {
                Id = "rule-tag",
                Name = "标签规则"
            };
            var plan = new OrganizationRuleExecutionPlan(
                rule.Id,
                [
                    new OrganizationRulePlannedAction(
                        itemName,
                        itemPath,
                        OrganizationRuleAction.AddTag("重要"),
                        "名称命中")
                ]);

            (bool applied, bool changed, string error) = InvokeRulePlan(window, rule, plan);

            Assert.IsTrue(applied);
            Assert.IsTrue(changed);
            Assert.AreEqual(string.Empty, error);
            CollectionAssert.Contains(layout.ItemTags[itemName], "重要");
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyRulePlan_TargetRenameOnlyPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "RuleItem.txt";
            const string itemPath = @"C:\Desktop\RuleItem.txt";
            GroupInfo targetGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            var rule = new UserOrganizationRuleInfo
            {
                Id = "rule-rename",
                Name = "重命名规则"
            };
            targetGroup.Name = "旧名称";
            targetGroup.UserRuleId = rule.Id;
            targetGroup.ItemNames = [itemName];
            targetGroup.Width = 190;
            targetGroup.Height = 134;
            targetGroup.IsSizeLocked = true;
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = itemPath;
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            var plan = new OrganizationRuleExecutionPlan(
                rule.Id,
                [
                    new OrganizationRulePlannedAction(
                        itemName,
                        itemPath,
                        OrganizationRuleAction.AddToVirtualGroup(rule.Id, "新名称"),
                        "规则名称更新")
                ]);

            (bool applied, bool changed, string error) = InvokeRulePlan(window, rule, plan);

            Assert.IsTrue(applied);
            Assert.IsTrue(changed);
            Assert.AreEqual(string.Empty, error);
            Assert.AreEqual("新名称", targetGroup.Name);
            CollectionAssert.AreEqual(new[] { itemName }, targetGroup.ItemNames);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void RestoreLayoutAfterUndo_RecreatedCurrentGroupInvalidatesUndoBeforeOverlap()
    {
        string testDirectory = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", "workspace-undo-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string activeWorkspaceId = "active";
            const string itemName = "Restored.txt";
            const string restoredGroupId = "restored-auto-group";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            layout.Workspaces.Clear();
            layout.ActiveWorkspaceId = activeWorkspaceId;
            layout.Workspaces.Add(new WorkspaceProfileInfo
            {
                Id = activeWorkspaceId,
                Name = "当前",
                Layout = new WorkspaceLayoutState()
            });
            GetField<HashSet<string>>(window, "_canceledAutoCategoryGroupIds").Clear();
            existingGroup.X = 20;
            existingGroup.Y = 112;
            existingGroup.Width = 190;
            existingGroup.Height = 134;
            existingGroup.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;
            object undoRecord = CreateWorkspaceUndoRecord(
                window,
                activeWorkspaceId,
                itemName,
                restoredGroupId,
                testDirectory);

            bool currentWorkspaceRestored = (bool)(InvokePrivateMethod(
                window,
                "RestoreLayoutAfterUndo",
                undoRecord) ?? false);

            GroupInfo restoredGroup = layout.Groups.Single(group =>
                group.Id == restoredGroupId);
            Assert.IsTrue(currentWorkspaceRestored);
            CollectionAssert.AreEqual(new[] { itemName }, restoredGroup.ItemNames);
            Assert.AreEqual(20, restoredGroup.X, 0.001);
            Assert.AreEqual(112, restoredGroup.Y, 0.001);
            Assert.AreEqual(500, existingGroup.X, 0.001);
            Assert.AreEqual(400, existingGroup.Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                112,
                190,
                134).IntersectsWith(new Rect(
                    restoredGroup.X,
                    restoredGroup.Y,
                    restoredGroup.Width,
                    restoredGroup.Height)));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
            string cleanupPath = Path.GetFullPath(testDirectory);
            string testRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            Assert.IsTrue(cleanupPath.StartsWith(testRoot, StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(cleanupPath)) Directory.Delete(cleanupPath, recursive: true);
        }
    }

    [STATestMethod]
    public void RestoreLayoutAfterUndo_InactiveWorkspaceOnlyPreservesSmartLayoutUndo()
    {
        string testDirectory = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", "workspace-undo-" + Guid.NewGuid().ToString("N"));
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string activeWorkspaceId = "active";
            const string inactiveWorkspaceId = "inactive";
            const string itemName = "Restored.txt";
            const string restoredGroupId = "restored-auto-group";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.FreeIcons.Clear();
            layout.Workspaces.Clear();
            layout.ActiveWorkspaceId = activeWorkspaceId;
            layout.Workspaces.Add(new WorkspaceProfileInfo
            {
                Id = activeWorkspaceId,
                Name = "当前",
                Layout = new WorkspaceLayoutState()
            });
            var inactiveWorkspace = new WorkspaceProfileInfo
            {
                Id = inactiveWorkspaceId,
                Name = "非当前",
                Layout = new WorkspaceLayoutState()
            };
            layout.Workspaces.Add(inactiveWorkspace);
            GetField<HashSet<string>>(window, "_canceledAutoCategoryGroupIds").Clear();
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            object undoRecord = CreateWorkspaceUndoRecord(
                window,
                inactiveWorkspaceId,
                itemName,
                restoredGroupId,
                testDirectory);

            bool currentWorkspaceRestored = (bool)(InvokePrivateMethod(
                window,
                "RestoreLayoutAfterUndo",
                undoRecord) ?? true);

            Assert.IsFalse(currentWorkspaceRestored);
            Assert.HasCount(1, layout.Groups);
            Assert.AreSame(existingGroup, layout.Groups[0]);
            GroupInfo restoredGroup = inactiveWorkspace.Layout.Groups.Single(group =>
                group.Id == restoredGroupId);
            CollectionAssert.AreEqual(new[] { itemName }, restoredGroup.ItemNames);
            Assert.IsFalse(layout.FreeIcons.ContainsKey(itemName));
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
            string cleanupPath = Path.GetFullPath(testDirectory);
            string testRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            Assert.IsTrue(cleanupPath.StartsWith(testRoot, StringComparison.OrdinalIgnoreCase));
            if (Directory.Exists(cleanupPath)) Directory.Delete(cleanupPath, recursive: true);
        }
    }

    [STATestMethod]
    public void ApplyAutoClassification_NewGroupInvalidatesUndoBeforeOldLocationCanOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "AutoItem.txt";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            existingGroup.X = 20;
            existingGroup.Y = 112;
            existingGroup.Width = 190;
            existingGroup.Height = 134;
            existingGroup.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;
            var category = new DesktopCategoryDefinition("documents", "文档", 10);
            var plan = new Dictionary<DesktopCategoryDefinition, List<string>>
            {
                [category] = [itemName]
            };

            InvokePrivateMethod(window, "ApplyAutoClassification", plan, desktopItems);

            GroupInfo createdGroup = layout.Groups.Single(group =>
                group.IsAutoCategory &&
                group.AutoCategoryKey == category.Key);
            Assert.AreEqual(20, createdGroup.X, 0.001);
            Assert.AreEqual(112, createdGroup.Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                112,
                190,
                134).IntersectsWith(new Rect(
                    createdGroup.X,
                    createdGroup.Y,
                    createdGroup.Width,
                    createdGroup.Height)));
            CollectionAssert.Contains(createdGroup.ItemNames, itemName);
            Assert.IsFalse(layout.FreeIcons.ContainsKey(itemName));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyAutoClassification_UnchangedPlanPreservesSmartLayoutUndo()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "AutoItem.txt";
            PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            var category = new DesktopCategoryDefinition("documents", "文档", 10);
            var plan = new Dictionary<DesktopCategoryDefinition, List<string>>
            {
                [category] = [itemName]
            };
            InvokePrivateMethod(window, "ApplyAutoClassification", plan, desktopItems);
            GroupInfo autoGroup = layout.Groups.Single(group =>
                group.IsAutoCategory &&
                group.AutoCategoryKey == category.Key);
            object snapshot = CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;

            InvokePrivateMethod(window, "ApplyAutoClassification", plan, desktopItems);

            GroupInfo rebuiltGroup = layout.Groups.Single(group =>
                group.IsAutoCategory &&
                group.AutoCategoryKey == category.Key);
            Assert.AreEqual(autoGroup.Id, rebuiltGroup.Id);
            Assert.AreEqual(autoGroup.X, rebuiltGroup.X, 0.001);
            Assert.AreEqual(autoGroup.Y, rebuiltGroup.Y, 0.001);
            Assert.AreEqual(autoGroup.Width, rebuiltGroup.Width, 0.001);
            Assert.AreEqual(autoGroup.Height, rebuiltGroup.Height, 0.001);
            CollectionAssert.AreEqual(autoGroup.ItemNames, rebuiltGroup.ItemNames);
            Assert.AreSame(snapshot, GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsTrue(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void CommitClearAutoClassification_RestoredIconInvalidatesUndoBeforeOldLocationCanOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "AutoItem.txt";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            existingGroup.X = 20;
            existingGroup.Y = 112;
            existingGroup.Width = 190;
            existingGroup.Height = 134;
            existingGroup.IsSizeLocked = true;
            var autoGroup = new GroupInfo
            {
                Id = "auto-documents",
                Name = "文档",
                X = 700,
                Y = 400,
                Width = 190,
                Height = 134,
                IsSizeLocked = true,
                IsAutoCategory = true,
                AutoCategoryKey = "documents",
                ItemNames = [itemName]
            };
            layout.Groups.Add(autoGroup);
            layout.AutoClassificationOriginalPositions.Clear();
            layout.AutoClassificationOriginalPositions[itemName] =
                new IconPosition { X = 20, Y = 112 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[itemName] = $@"C:\Desktop\{itemName}";
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;
            var restoredPositions = new Dictionary<string, IconPosition>(
                StringComparer.OrdinalIgnoreCase)
            {
                [itemName] = new IconPosition { X = 20, Y = 112 }
            };

            InvokePrivateMethod(
                window,
                "CommitClearAutoClassification",
                new List<GroupInfo> { autoGroup },
                restoredPositions);

            Assert.IsFalse(layout.Groups.Any(group => group.IsAutoCategory));
            Assert.AreEqual(500, existingGroup.X, 0.001);
            Assert.AreEqual(400, existingGroup.Y, 0.001);
            Assert.AreEqual(20, layout.FreeIcons[itemName].X, 0.001);
            Assert.AreEqual(112, layout.FreeIcons[itemName].Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                112,
                190,
                134).Contains(new Point(
                    layout.FreeIcons[itemName].X,
                    layout.FreeIcons[itemName].Y)));
            Assert.HasCount(0, layout.AutoClassificationOriginalPositions);
            CollectionAssert.Contains(
                GetField<HashSet<string>>(window, "_canceledAutoCategoryGroupIds").ToList(),
                autoGroup.Id);
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void ApplyInboxAcceptancePlan_NewGroupInvalidatesUndoBeforeOldLocationCanOverlap()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string itemName = "Incoming.txt";
            GroupInfo existingGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            existingGroup.X = 20;
            existingGroup.Y = 112;
            existingGroup.Width = 190;
            existingGroup.Height = 134;
            existingGroup.IsSizeLocked = true;
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            existingGroup.X = 500;
            existingGroup.Y = 400;
            DesktopItemIdentityInfo identity = PrepareInboxItem(layout, itemName);
            layout.FreeIcons[itemName] = new IconPosition { X = 700, Y = 100 };
            var plan = new InboxAcceptancePlan(
                itemName,
                new DesktopCategoryDefinition("documents", "文档", 10),
                identity);

            bool applied = (bool)(InvokePrivateMethod(
                window,
                "ApplyInboxAcceptancePlan",
                plan, true) ?? false);

            GroupInfo createdGroup = layout.Groups.Single(group =>
                group.IsAutoCategory &&
                group.AutoCategoryKey == "documents");
            Assert.IsTrue(applied);
            Assert.AreEqual(20, createdGroup.X, 0.001);
            Assert.AreEqual(112, createdGroup.Y, 0.001);
            Assert.IsTrue(new Rect(
                20,
                112,
                190,
                134).IntersectsWith(new Rect(
                    createdGroup.X,
                    createdGroup.Y,
                    createdGroup.Width,
                    createdGroup.Height)));
            CollectionAssert.Contains(createdGroup.ItemNames, itemName);
            Assert.IsFalse(layout.InboxItems.ContainsKey(itemName));
            Assert.IsFalse(layout.FreeIcons.ContainsKey(itemName));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    [STATestMethod]
    public void MoveInboxItemToManualGroup_AutoFitInvalidatesStaleUndoSize()
    {
        var window = new MainWindow(startQuietly: false);
        DispatcherTimer layoutSaveTimer = GetField<DispatcherTimer>(window, "_layoutSaveTimer");
        try
        {
            const string existingName = "Existing.txt";
            const string incomingName = "Incoming.txt";
            GroupInfo targetGroup = PrepareAutoFitGroup(window);
            AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
            layout.RecycleBinWidget.IsVisible = false;
            layout.FreeIcons.Clear();
            targetGroup.ItemNames = [existingName];
            targetGroup.ManuallyAssignedItemNames = [existingName];
            targetGroup.X = 20;
            targetGroup.Y = 112;
            targetGroup.Width = 190;
            targetGroup.Height = 134;
            targetGroup.IsSizeLocked = true;
            PrepareInboxItem(layout, incomingName);
            layout.FreeIcons[incomingName] = new IconPosition { X = 700, Y = 100 };
            Dictionary<string, string> desktopItems = GetField<Dictionary<string, string>>(
                window,
                "_desktopItems");
            desktopItems.Clear();
            desktopItems[existingName] = $@"C:\Desktop\{existingName}";
            desktopItems[incomingName] = $@"C:\Desktop\{incomingName}";
            CaptureSmartLayoutSnapshot(window);
            window.UndoSmartLayoutButton.IsEnabled = true;
            targetGroup.IsSizeLocked = false;
            targetGroup.X = 500;

            bool moved = window.TryMoveInboxItemToManualGroup(
                incomingName,
                targetGroup.Id,
                layout.ItemIdentities[incomingName],
                out _);

            Assert.IsTrue(moved);
            CollectionAssert.AreEqual(
                new[] { existingName, incomingName },
                targetGroup.ItemNames);
            CollectionAssert.AreEqual(
                new[] { existingName, incomingName },
                targetGroup.ManuallyAssignedItemNames);
            Assert.AreEqual(220, targetGroup.Width, 0.001);
            Assert.IsFalse(layout.InboxItems.ContainsKey(incomingName));
            Assert.IsFalse(layout.FreeIcons.ContainsKey(incomingName));
            Assert.IsNull(GetRawField(window, "_lastSmartLayoutSnapshot"));
            Assert.IsFalse(window.UndoSmartLayoutButton.IsEnabled);
        }
        finally
        {
            layoutSaveTimer.Stop();
        }
    }

    private static GroupInfo PrepareGroup(MainWindow window)
    {
        AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
        layout.Groups.Clear();
        layout.FolderPortals.Clear();
        var group = new GroupInfo
        {
            Id = "group",
            Name = "手工分类",
            X = 40,
            Y = 40,
            Width = 280,
            Height = 200
        };
        layout.Groups.Add(group);
        return group;
    }

    private static GroupInfo PrepareAutoFitGroup(MainWindow window)
    {
        AppLayoutData layout = GetField<AppLayoutData>(window, "_appLayout");
        layout.CompactGroupLayout = false;
        SetField(
            window,
            "_desktopGeometry",
            new DesktopGeometry(
            [
                new DesktopMonitorRegion
                {
                    DeviceName = "TEST",
                    Bounds = new Rect(0, 0, 1200, 800),
                    WorkArea = new Rect(0, 0, 1200, 800),
                    IsPrimary = true
                }
            ]));
        return PrepareGroup(window);
    }

    private static DesktopItemIdentityInfo PrepareInboxItem(
        AppLayoutData layout,
        string itemName)
    {
        var identity = new DesktopItemIdentityInfo
        {
            LastKnownPath = $@"C:\Desktop\{itemName}"
        };
        layout.ItemIdentities.Clear();
        layout.InboxItems.Clear();
        layout.ItemIdentities[itemName] = identity;
        layout.InboxItems[itemName] = new InboxItemInfo
        {
            Identity = identity,
            SuggestedCategoryKey = "documents",
            SuggestedCategoryName = "文档",
            SuggestedCategoryOrder = 10,
            Reliability = ClassificationReliability.Reliable,
            ReviewState = InboxReviewState.Pending
        };
        return identity;
    }

    private static (bool Applied, bool Changed, string Error) InvokeRulePlan(
        MainWindow window,
        UserOrganizationRuleInfo rule,
        OrganizationRuleExecutionPlan plan)
    {
        object[] arguments = [rule, plan, false, "not-written"];
        bool applied = (bool)(InvokePrivateMethod(
            window,
            "TryApplyRulePlan",
            arguments) ?? false);
        return (applied, (bool)arguments[2], (string)arguments[3]);
    }

    private static object CreateWorkspaceUndoRecord(
        MainWindow window,
        string workspaceId,
        string itemName,
        string groupId,
        string testDirectory)
    {
        Directory.CreateDirectory(testDirectory);
        string sourcePath = Path.Combine(testDirectory, itemName);
        File.WriteAllText(sourcePath, "restored original item");
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(sourcePath, out string itemIdentity),
            "临时原项必须具有可核验的真实文件身份。");
        var groupSnapshot = new FileOperationGroupSnapshot
        {
            Id = groupId,
            Name = "文档",
            X = 20,
            Y = 112,
            Width = 190,
            Height = 134,
            IsAutoCategory = true,
            AutoCategoryKey = "documents",
            IsSizeLocked = true,
            SortMode = nameof(GroupSortMode.Custom)
        };
        var placement = new FileOperationWorkspacePlacementSnapshot
        {
            WorkspaceId = workspaceId,
            SourceGroupId = groupId,
            SourceGroup = groupSnapshot,
            SourceGroupItemIndex = 0
        };
        var journalEntry = new FileOperationJournalEntry
        {
            Id = "move-entry",
            Kind = FileOperationJournalKind.MoveIntoFolder,
            State = FileOperationJournalState.Succeeded,
            DisplayName = itemName,
            SourcePath = sourcePath,
            DestinationPath = Path.Combine(testDirectory, "Archive", itemName),
            ExpectedIdentity = itemIdentity,
            ResultIdentity = itemIdentity,
            LayoutSnapshot = new FileOperationLayoutSnapshot
            {
                SourceWorkspaceId = workspaceId,
                SourceGroupId = groupId,
                SourceGroup = groupSnapshot,
                SourceGroupItemIndex = 0,
                WorkspacePlacements = [placement]
            }
        };
        FileOperationJournalData journal = GetField<FileOperationJournalData>(
            window,
            "_fileOperationJournal");
        journal.Entries.Clear();
        journal.Entries.Add(journalEntry);
        MethodInfo createRecord = typeof(MainWindow).GetMethod(
            "CreateUndoRecordFromJournalEntry",
            BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new AssertFailedException("未找到文件移动撤销记录入口。");
        return createRecord.Invoke(null, [journalEntry])
            ?? throw new AssertFailedException("未能创建文件移动撤销记录。");
    }

    private static object CaptureSmartLayoutSnapshot(MainWindow window)
    {
        MethodInfo captureMethod = typeof(MainWindow).GetMethod(
            "CaptureGroupLayoutSnapshot",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException("未找到分组布局快照入口。");
        object snapshot = captureMethod.Invoke(window, null)
            ?? throw new AssertFailedException("未能创建分组布局快照。");
        SetField(window, "_lastSmartLayoutSnapshot", snapshot);
        return snapshot;
    }

    private static void PrepareGroupDrag(
        MainWindow window,
        GroupInfo group,
        UIElement draggedElement,
        bool moved)
    {
        GetField<AppLayoutData>(window, "_appLayout").IsEditMode = true;
        GetField<Dictionary<string, FrameworkElement>>(window, "_groupVisuals")[group.Id] = (FrameworkElement)draggedElement;
        SetField(window, "_draggedElement", draggedElement);
        SetField(window, "_draggedGroup", group);
        SetField(window, "_draggedIsGroup", true);
        SetField(window, "_groupDragMoved", moved);
        SetField(window, "_groupDragStartPosition", new Point(group.X, group.Y));
    }

    private static void InvokeCompleteGroupDrag(MainWindow window, bool commit)
    {
        MethodInfo completeMethod = typeof(MainWindow).GetMethod(
            "CompleteGroupDrag",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException("未找到分组拖动完成入口。");
        completeMethod.Invoke(window, [commit]);
    }

    private static Thumb CreateResizeThumb(MainWindow window, GroupInfo group)
    {
        var existing = group.ItemNames.ToDictionary(name => name, name => Path.Combine(Path.GetTempPath(), name));
        var card = (Border)InvokePrivateMethod(window, "CreateGroupVisual", group, existing)!;
        return ((Grid)card.Child).Children.OfType<Thumb>().Single();
    }

    private static void ResizeGroup(
        MainWindow window,
        GroupInfo group,
        double horizontalChange,
        double verticalChange)
    {
        var thumb = CreateResizeThumb(window, group);
        thumb.RaiseEvent(new DragStartedEventArgs(0, 0));
        thumb.RaiseEvent(new DragDeltaEventArgs(horizontalChange, verticalChange));
        thumb.RaiseEvent(new DragCompletedEventArgs(horizontalChange, verticalChange, false));
    }

    private static object? InvokePrivateMethod(
        MainWindow window,
        string methodName,
        params object[] arguments)
    {
        MethodInfo method = typeof(MainWindow).GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException($"未找到入口 {methodName}。");
        return method.Invoke(window, arguments);
    }

    private static void InvokeAutoFitGroupAndUnlock(MainWindow window, GroupInfo group) =>
        InvokePrivateMethod(window, "AutoFitGroupAndUnlock", group);

    private static void InvokeAutoFitGroup(MainWindow window, GroupInfo group) =>
        InvokePrivateMethod(window, "AutoFitGroup", group, true);

    private static void InvokeCompactGroupLayoutToggle(MainWindow window) =>
        InvokePrivateMethod(
            window,
            "CompactGroupLayoutToggle_Click",
            window.CompactGroupLayoutToggle,
            new RoutedEventArgs());

    private static T GetField<T>(MainWindow window, string fieldName)
        where T : class
    {
        return GetRawField(window, fieldName) as T
            ?? throw new AssertFailedException($"字段 {fieldName} 尚未初始化。");
    }

    private static object? GetRawField(MainWindow window, string fieldName)
    {
        FieldInfo field = typeof(MainWindow).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException($"未找到字段 {fieldName}。");
        return field.GetValue(window);
    }

    private static void SetField(MainWindow window, string fieldName, object? value)
    {
        FieldInfo field = typeof(MainWindow).GetField(
            fieldName,
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertFailedException($"未找到字段 {fieldName}。");
        field.SetValue(window, value);
    }
}
