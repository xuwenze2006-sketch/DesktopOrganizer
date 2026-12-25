using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    private static void SetDragField(CompletionFixture f, string field, object? value) =>
        typeof(MainWindow).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(f.Window, value);

    private static void ReleaseAt(CompletionFixture f, Point point) =>
        f.Invoke("CompleteIconDrop", point,
            (Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult>)
            ((_, _, _, _, _) => throw new AssertFailedException("该落点不应询问真实移动。")));

    [STATestMethod]
    [DataRow("source")]
    [DataRow("target")]
    [DataRow("identity")]
    [DataRow("revision")]
    [DataRow("old-desktop")]
    public void Gesture_ConfirmationCannotActOnFormerDisplayedItem(string change)
    {
        using var f = new CompletionFixture();
        f.PrepareFreeDragWithNeighborPreview();
        var paths = f.Field<DesktopPathSnapshot>("_desktopPaths");
        if (change == "old-desktop")
            SetDragField(f, "_desktopPaths", paths with
            {
                UserDesktop = paths.UserDesktop with { Path = f.Root },
                CommonDesktop = paths.CommonDesktop with { Path = f.Root }
            });
        f.Field<FileOperationService>("_fileOperationService").Dispose();
        f.Complete((_, _, _, _, _) =>
        {
            var items = f.Field<Dictionary<string, string>>("_desktopItems");
            switch (change)
            {
                case "source": items[CompletionFixture.SourceName] = f.SourcePath + ".other"; break;
                case "target": items["target"] = f.TargetPath + ".other"; break;
                case "identity": f.Layout.ItemIdentities[CompletionFixture.SourceName].FileId = "another"; break;
                case "revision": SetDragField(f, "_desktopPaths", paths with { Revision = paths.Revision + 1 }); break;
            }
            return MessageBoxResult.OK;
        });
        f.WaitForOperationsAndRefresh();
        f.AssertNoOperationOrSave();
        f.AssertSourceAndCollisionUnchanged(false);
        StringAssert.Contains(f.Window.StatusText.Text, "刷新");
    }

    [STATestMethod]
    [DataRow("path")]
    [DataRow("identity")]
    [DataRow("revision")]
    [DataRow("cancel")]
    public void RecycleConfirmation_ChangeToOneItemRejectsWholeBatchBeforeJournal(string change)
    {
        using var f = new CompletionFixture();
        f.Field<FileOperationService>("_fileOperationService").Dispose();
        f.Field<HashSet<string>>("_selectedItemNames").UnionWith([CompletionFixture.SourceName, "target"]);
        bool asked = false;
        MessageBoxResult Confirm(string message, string title, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult fallback)
        {
            asked = true;
            Assert.AreEqual(MessageBoxResult.No, fallback);
            switch (change)
            {
                case "path": f.Field<Dictionary<string, string>>("_desktopItems")["target"] = f.TargetPath + ".other"; break;
                case "identity": f.Layout.ItemIdentities["target"].FileId = "another"; break;
                case "revision": SetDragField(f, "_desktopPaths", null); break;
                case "cancel": return MessageBoxResult.No;
            }
            return MessageBoxResult.Yes;
        }
        var menu = f.Window.CreateIconContextMenu(f.SourcePath, CompletionFixture.SourceName, null, confirmRecycle: Confirm);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        ClickRecycle(menu, batch: true);
        Assert.IsTrue(asked);
        f.AssertNoOperationOrSave();
        f.AssertSourceAndCollisionUnchanged(false);
        if (change != "cancel") StringAssert.Contains(f.Window.StatusText.Text, "刷新");
    }

    private static void ClickRecycle(ContextMenu menu, bool batch)
    {
        var button = menu.Items.OfType<MenuItem>().Single(item =>
            item.Header is string title && title.EndsWith("移到回收站…", StringComparison.Ordinal) &&
            title.StartsWith("将所选", StringComparison.Ordinal) == batch);
        Assert.IsTrue(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    [STATestMethod]
    [DataRow(false, "replacement")]
    [DataRow(true, "replacement")]
    [DataRow(false, "selection")]
    [DataRow(true, "selection")]
    [DataRow(false, "reopen")]
    [DataRow(true, "reopen")]
    [DataRow(false, "new-menu")]
    public void RecycleMenu_UsesOpeningSelectionAndFileIdentity(bool batch, string change)
    {
        using var f = new CompletionFixture();
        f.Field<FileOperationService>("_fileOperationService").Dispose();
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.UnionWith([CompletionFixture.SourceName, "target"]);
        int prompts = 0;
        var menu = f.Window.CreateIconContextMenu(f.SourcePath, CompletionFixture.SourceName, null,
            confirmRecycle: (_, _, _, _, fallback) => { prompts++; return fallback; });
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        if (change == "new-menu")
            f.Window.CreateIconContextMenu(f.TargetPath, "target", null).RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        else if (change == "selection") selected.Remove("target");
        else
        {
            string previous = f.SourcePath + ".previous";
            System.IO.File.Move(f.SourcePath, previous);
            System.IO.File.WriteAllText(f.SourcePath, "replacement");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(f.SourcePath, out var fresh));
            var item = f.Layout.ItemIdentities[CompletionFixture.SourceName];
            Assert.AreNotEqual(item.FileId, fresh);
            item.FileId = fresh;
            if (change == "reopen") menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        }
        ClickRecycle(menu, batch);
        Assert.AreEqual(change == "reopen" ? 1 : 0, prompts);
        f.AssertNoOperationOrSave();
    }

    [STATestMethod]
    [DataRow("portal")]
    [DataRow("touching-portal")]
    [DataRow("locked")]
    [DataRow("origin")]
    [DataRow("outside")]
    [DataRow("pending")]
    [DataRow("removed")]
    [DataRow("new-path")]
    [DataRow("new-position")]
    public void Gesture_RejectedOrUnchangedDropRestoresVisualsWithoutWriting(string scenario)
    {
        using var f = new CompletionFixture();
        f.PrepareFreeDragWithNeighborPreview();
        var items = f.Field<Dictionary<string, string>>("_desktopItems");
        var dragged = f.Field<FrameworkElement>("_draggedElement");
        var point = new Point(500, 330);
        switch (scenario)
        {
            case "portal":
            case "touching-portal":
                f.Layout.FolderPortals.Add(new() { X = scenario == "portal" ? 470 : 530, Y = 300 });
                break;
            case "locked":
                f.Layout.IsEditMode = false;
                SetDragField(f, "_dragAllowsLayoutMove", false);
                break;
            case "origin": point = new Point(40, 50); break;
            case "outside": point = new Point(-60, 250); break;
            case "pending": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.SourcePath); break;
            case "removed":
                items.Remove(CompletionFixture.SourceName);
                f.Layout.FreeIcons.Remove(CompletionFixture.SourceName);
                break;
            case "new-path": items[CompletionFixture.SourceName] = f.SourcePath + ".new"; break;
            case "new-position": f.Layout.FreeIcons[CompletionFixture.SourceName].X = 225; break;
        }
        var undo = f.CaptureUndo();
        string before = f.LayoutJson;
        ReleaseAt(f, point);

        f.AssertInteractionRestored();
        Assert.AreEqual(before, f.LayoutJson);
        f.AssertUndo(undo);
        if (scenario == "pending") Assert.IsTrue(f.Field<HashSet<string>>("_pendingFileOperationPaths").Remove(f.SourcePath));
        f.AssertNoOperationOrSave();
        if (scenario == "new-position") Assert.AreEqual(225, Canvas.GetLeft(dragged));
        else if (scenario != "removed") f.AssertFreeVisualsRestored();
    }

    [STATestMethod]
    [DataRow("panel")]
    [DataRow("disabled")]
    [DataRow("obscured")]
    public void Gesture_FolderUnderOverlayOrUnavailableCannotPromptForRealMove(string scenario)
    {
        using var f = new CompletionFixture();
        f.PrepareFreeDragWithNeighborPreview();
        var folder = new Border { Width = 100, Height = 100, Background = Brushes.Gold,
            Tag = new IconTag { DisplayName = "target", FullPath = f.TargetPath } };
        Canvas.SetLeft(folder, 600);
        Canvas.SetTop(folder, 480);
        f.Window.IconCanvas.Children.Add(folder);
        f.Field<Dictionary<string, FrameworkElement>>("_physicalFolderDropTargets")[f.TargetPath] = folder;
        var cover = new Border { Width = 120, Height = 120, Background = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        if (scenario == "panel")
        {
            cover.Margin = new Thickness(595, 475, 0, 0);
            f.Window.RootGrid.Children.Add(cover);
        }
        else if (scenario == "disabled") folder.IsHitTestVisible = false;
        else
        {
            Canvas.SetLeft(cover, 595);
            Canvas.SetTop(cover, 475);
            Panel.SetZIndex(cover, 450);
            f.Window.IconCanvas.Children.Add(cover);
        }
        int prompts = 0;
        f.Complete((_, _, _, _, _) => { prompts++; return MessageBoxResult.Cancel; });
        Assert.AreEqual(0, prompts);
        f.AssertSourceAndCollisionUnchanged(false);
        f.AssertInteractionRestored();
        f.AssertFreeVisualsRestored();
        f.AssertNoOperationOrSave();
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LeavingBlockedArea_ReplacesStaleFeedback(bool grouped)
    {
        using var f = new CompletionFixture();
        if (grouped) f.PrepareGroupedDrag();
        else f.PrepareFreeDragWithNeighborPreview();
        var dragged = f.Field<FrameworkElement>("_draggedElement");
        f.Invoke("UpdateIconDropPreview", dragged, new Point(-60, 250));
        StringAssert.Contains(f.Window.StatusText.Text, "可用区域");
        f.Invoke("UpdateIconDropPreview", dragged, new Point(780, 315));
        StringAssert.Contains(f.Window.StatusText.Text, grouped ? "移出当前分类框" : "放置图标");
        f.Invoke("ResetAllInteractionState", true);
        f.AssertNoOperationOrSave();
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ForegroundFreeFolder_ShieldsGroupAndUnderlyingFolderEvenWhenBusy(bool busy)
    {
        using var f = new PreviewFixture();
        var card = (Border)VisualTreeHelper.GetParent(f.Panel);
        var holder = (Canvas)VisualTreeHelper.GetParent(card);
        Panel.SetZIndex(card, 100);
        var foreground = new Border
        {
            Tag = new IconTag { FullPath = @"C:\Test\front", DisplayName = "front" },
            Width = 100, Height = 80, Background = Brushes.Transparent, IsHitTestVisible = !busy
        };
        Panel.SetZIndex(foreground, 200);
        holder.Children.Add(foreground);
        if (!busy)
            ((Dictionary<string, FrameworkElement>)f.Field("_physicalFolderDropTargets")!)[@"C:\Test\front"] = foreground;
        f.Layout();
        f.Preview(new Point(12, 30));
        Assert.IsNull(f.Field("_activeGroupDropTarget"));
        Assert.AreEqual(busy ? null : @"C:\Test\front", f.Field("_activePhysicalFolderDropPath"));
    }

    [STATestMethod]
    [DataRow("replaced")]
    [DataRow("removed")]
    [DataRow("restoring")]
    public void UnavailableGroupCard_BlocksFolderAndGroupDrop(string change)
    {
        using var f = new PreviewFixture();
        var layout = (AppLayoutData)f.Field("_appLayout")!;
        f.Preview(new Point(50, 30));
        f.AssertFolderSelected();
        if (change == "restoring")
        {
            f.Group.ItemNames.Add("undo.txt");
            layout.UndoItemsAwaitingScan.Add("undo.txt");
        }
        else
        {
            layout.Groups.Remove(f.Group);
            if (change == "replaced") layout.Groups.Add(new GroupInfo { Id = f.Group.Id });
        }
        f.Preview(new Point(50, 30));
        Assert.IsNull(f.Field("_activePhysicalFolderDropPath"));
        Assert.IsNull(f.Field("_activeGroupDropTarget"));
        f.Preview(new Point(215, 125));
        Assert.IsNull(f.Field("_activeGroupDropTarget"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Gesture_ForegroundGroupWinsOverCoveredFolderEvenWithDifferentRegistrationOrder(bool higherZ)
    {
        using var f = new PreviewFixture();
        var holder = (Canvas)VisualTreeHelper.GetParent(VisualTreeHelper.GetParent(f.Panel));
        var group = new GroupInfo { Id = "front", Name = "前景分组" };
        var card = new Border { Tag = group, Width = 240, Height = 150, Background = Brushes.White };
        var layout = (AppLayoutData)f.Field("_appLayout")!;
        if (higherZ) Panel.SetZIndex(card, 450);
        layout.Groups.Insert(0, group);
        holder.Children.Add(card);
        ((Dictionary<string, FrameworkElement>)f.Field("_groupDropTargets")!)[group.Id] = card;
        f.Layout();
        f.Preview(new Point(50, 30));
        Assert.IsNull(f.Field("_activePhysicalFolderDropPath"));
        Assert.AreSame(group, f.Field("_activeGroupDropTarget"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Gesture_EscapeCancelsCurrentDragWithoutClearingSelection(bool grouped)
    {
        using var f = new CompletionFixture();
        if (grouped) f.PrepareGroupedDrag();
        else f.PrepareFreeDragWithNeighborPreview();
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.Add(CompletionFixture.SourceName);
        string before = f.LayoutJson;
        Assert.IsTrue((bool)f.Invoke("DesktopKeyboardCommandReceived", NativeMethods.DesktopKeyboardCommand.ClearSelection)!);
        f.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        f.AssertInteractionRestored();
        Assert.AreEqual(before, f.LayoutJson);
        Assert.IsTrue(selected.SetEquals([CompletionFixture.SourceName]));
        if (grouped) f.AssertGroupedVisualRestored();
        else f.AssertFreeVisualsRestored();
        f.AssertNoOperationOrSave();
    }

    [STATestMethod]
    public void Gesture_EscapeWithoutSelectionAndLateCallbackCannotCancelAnotherDrag()
    {
        using var f = new CompletionFixture();
        f.PrepareFreeDragWithNeighborPreview();
        Assert.IsTrue((bool)f.Invoke("DesktopKeyboardCommandReceived", NativeMethods.DesktopKeyboardCommand.ClearSelection)!);
        f.Invoke("ResetAllInteractionState", true);
        f.PrepareFreeDragWithNeighborPreview();
        var next = f.Field<FrameworkElement>("_draggedElement");
        f.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.AreSame(next, f.Field<FrameworkElement>("_draggedElement"));
        f.Invoke("ResetAllInteractionState", true);
        f.AssertNoOperationOrSave();
    }

    [STATestMethod]
    public void Gesture_CancelledAutoGroupTransferRetainsOriginalPlacement()
    {
        using var f = new CompletionFixture();
        f.PrepareGroupedDrag();
        var source = f.Layout.Groups.Single();
        source.IsAutoCategory = true;
        var target = new GroupInfo { Id = "removed" };
        string before = f.LayoutJson;
        var result = (GroupItemDropResult)f.Invoke("ApplyVirtualGroupDrop", CompletionFixture.SourceName,
            source, target, 0, Array.Empty<string>())!;
        Assert.IsFalse(result.Applied);
        Assert.AreEqual(before, f.LayoutJson);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Gesture_ValidBlankDropCommitsPositionAndSchedulesSave(bool grouped)
    {
        using var f = new CompletionFixture();
        if (grouped) f.PrepareGroupedDrag();
        else f.PrepareFreeDragWithNeighborPreview();
        ReleaseAt(f, new Point(780, 315));
        f.AssertInteractionRestored();
        var saved = f.Layout.FreeIcons[CompletionFixture.SourceName];
        Assert.AreEqual(780, saved.X);
        Assert.AreEqual(315, saved.Y);
        Assert.IsTrue(f.Field<bool>("_layoutDirty"));
        Assert.IsTrue(f.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.IsFalse(f.Layout.Groups.Any(g => g.ItemNames.Contains(CompletionFixture.SourceName)));
        f.AssertSourceAndCollisionUnchanged(false);
    }
}
