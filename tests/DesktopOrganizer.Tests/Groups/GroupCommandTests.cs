using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Desktop = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupCommandTests
{
    [STATestMethod]
    [DataRow("selection")]
    [DataRow("workspace")]
    [DataRow("target")]
    [DataRow("renamed")]
    [DataRow("members")]
    [DataRow("source")]
    [DataRow("identity")]
    [DataRow("disk")]
    [DataRow("restoring")]
    [DataRow("later-menu")]
    [DataRow("retired")]
    [DataRow("pending")]
    [DataRow("paused")]
    public void Move_RejectsChangesSinceOpening(string change)
    {
        using var f = new Fixture();
        f.Desktop.Selected.Add("source.txt");
        ContextMenu menu = f.OpenGroup(f.Target);
        var item = Command(menu, "移入此分组");
        Assert.IsTrue(item.IsEnabled);
        Close(menu);
        switch (change)
        {
            case "selection": f.Desktop.Selected.Clear(); f.Desktop.Selected.Add("folder"); break;
            case "workspace": f.Layout.ActiveWorkspaceId = "different"; break;
            case "target": f.Layout.Groups[1] = new GroupInfo { Id = f.Target.Id, Name = f.Target.Name }; break;
            case "renamed": f.Target.Name = "另一组"; break;
            case "members": f.Target.ItemNames.Add("other.txt"); break;
            case "source": f.Source.ItemNames.Remove("source.txt"); break;
            case "identity": f.Layout.ItemIdentities["source.txt"].FileId = "new-id"; break;
            case "disk":
                File.Move(f.Desktop.Source, f.Desktop.Source + ".old");
                File.WriteAllText(f.Desktop.Source, "replacement");
                break;
            case "restoring": f.Layout.UndoItemsAwaitingScan.Add("source.txt"); break;
            case "later-menu": Close(f.OpenGroup(f.Source)); break;
            case "retired": f.Invoke("CreateGroupVisual", f.Target, f.Desktop.Items); break;
            case "pending": f.Desktop.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Desktop.Source); break;
            case "paused": f.Desktop.Set("_organizerPaused", true); break;
        }
        string[] before = f.Desktop.Selected.ToArray();
        string[] members = f.Layout.Groups[1].ItemNames.ToArray();
        f.Click(item);

        CollectionAssert.AreEqual(members, f.Layout.Groups[1].ItemNames);
        CollectionAssert.AreEquivalent(before, f.Desktop.Selected.ToArray());
        Assert.IsEmpty(f.Layout.ItemLastMovedUtcTicks);
    }

    [STATestMethod]
    public void Move_AfterMenuClosed_AppliesOnceToReviewedItemsOnly()
    {
        using var f = new Fixture();
        f.Desktop.Selected.Add("source.txt");
        ContextMenu menu = f.OpenGroup(f.Target);
        var item = Command(menu, "移入此分组");
        Close(menu);
        f.Click(item);
        CollectionAssert.AreEqual(new[] { "source.txt" }, f.Target.ItemNames);
        Assert.Contains("source.txt", f.Target.ManuallyAssignedItemNames);
        Assert.Contains("folder", f.Source.ItemNames);
        Assert.IsEmpty(f.Desktop.Selected);
        Assert.IsTrue(File.Exists(f.Desktop.Source));
        f.Desktop.Selected.Add("folder");
        f.Click(item);
        Assert.Contains("folder", f.Source.ItemNames);
    }

    [STATestMethod]
    [DataRow("members")]
    [DataRow("selection")]
    [DataRow("identity")]
    [DataRow("undo")]
    public void SelectGroup_DoesNotSwitchToANewSetOrReverseIntent(string change)
    {
        using var f = new Fixture();
        var menu = f.OpenGroup(f.Source);
        var command = Command(menu, "选择此分组");
        if (change == "members") f.Source.ItemNames.Remove("folder");
        if (change == "selection") f.Desktop.Selected.UnionWith(f.Source.ItemNames);
        if (change == "identity") f.Layout.ItemIdentities["folder"].FileId = "replacement";
        if (change == "undo") f.Layout.UndoItemsAwaitingScan.Add("folder");
        string[] before = f.Desktop.Selected.ToArray();
        f.Click(command);
        CollectionAssert.AreEquivalent(before, f.Desktop.Selected.ToArray());
    }

    [STATestMethod]
    [DataRow("keyboard")]
    [DataRow("menu")]
    [DataRow("header")]
    public void Select_ExcludesHiddenUndoPlaceholdersAndResetsRangeAnchor(string entry)
    {
        using var f = new Fixture();
        f.Layout.UndoItemsAwaitingScan.Add("folder");
        f.Desktop.Set("_groupRangeSelectionAnchor", new GroupRangeSelectionAnchor(f.Source.Id, "folder"));
        if (entry == "keyboard") f.Invoke("SelectAllItemsFromKeyboard");
        if (entry == "menu") f.Click(Command(f.OpenGroup(f.Source), "选择此分组"));
        if (entry == "header") f.Invoke("ToggleGroupItemSelection", f.Source);
        CollectionAssert.AreEquivalent(new[] { "source.txt" }, f.Desktop.Selected.ToArray());
        Assert.IsNull(f.Desktop.Field<GroupRangeSelectionAnchor?>("_groupRangeSelectionAnchor"));
    }

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("source")]
    [DataRow("identity")]
    [DataRow("undo")]
    [DataRow("disk")]
    [DataRow("workspace")]
    public void BatchRemoval_LeavesWholeSelectionIntactOnConflict(string change)
    {
        using var f = new Fixture();
        f.Desktop.Selected.UnionWith(f.Source.ItemNames);
        var menu = f.OpenIcon();
        var item = Command(menu, "将所选", "移出分类框");
        switch (change)
        {
            case "selection": f.Desktop.Selected.Remove("folder"); break;
            case "source": f.Source.ItemNames.Remove("folder"); f.Target.ItemNames.Add("folder"); break;
            case "identity": f.Layout.ItemIdentities["folder"].CreationTimeUtcTicks = 0; break;
            case "undo": f.Layout.UndoItemsAwaitingScan.Add("folder"); break;
            case "disk": File.Move(f.Desktop.Source, f.Desktop.Source + ".old"); break;
            case "workspace": f.Layout.ActiveWorkspaceId = "other"; break;
        }
        string[] before = f.Desktop.Selected.ToArray();
        f.Click(item);
        Assert.IsEmpty(f.Layout.FreeIcons);
        Assert.Contains("source.txt", f.Source.ItemNames);
        CollectionAssert.AreEquivalent(before, f.Desktop.Selected.ToArray());
        Assert.IsEmpty(f.Layout.ItemLastMovedUtcTicks);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Removal_RejectsStaleSourceEvenIfNameIsStillPresent(bool menu)
    {
        using var f = new Fixture();
        var item = f.OpenIcon().Items.OfType<MenuItem>().Single(i => Equals(i.Header, "移出分类框"));
        f.Source.ItemNames.Remove("source.txt");
        f.Target.ItemNames.Add("source.txt");
        if (menu) f.Click(item);
        else f.Invoke("RemoveFromGroup", f.Source, "source.txt");
        Assert.IsFalse(f.Layout.FreeIcons.ContainsKey("source.txt"));
        Assert.Contains("source.txt", f.Target.ItemNames);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Removal_PreservesNewFreePositionAfterStaleDragOrCommand(bool drag)
    {
        using var f = new Fixture();
        f.Source.ItemNames.Remove("source.txt");
        var saved = new IconPosition { X = 735, Y = 450 };
        f.Layout.FreeIcons["source.txt"] = saved;
        if (drag) f.Invoke("CommitFreeIconDrop", "source.txt", f.Source, new IconPosition());
        else f.Invoke("RemoveFromGroup", f.Source, "source.txt");
        Assert.AreSame(saved, f.Layout.FreeIcons["source.txt"]);
    }

    [STATestMethod]
    [DataRow("missing")]
    [DataRow("pending")]
    [DataRow("restored")]
    public void Delete_DoesNotDiscardAnUnconfirmedPlacement(string reason)
    {
        using var f = new Fixture();
        if (reason == "missing") f.Layout.Groups.Remove(f.Source);
        if (reason == "pending") f.Desktop.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Desktop.Source);
        if (reason == "restored")
        {
            f.Desktop.Items.Remove("source.txt");
            f.Layout.UndoItemsAwaitingScan.Add("source.txt");
        }
        f.Invoke("DeleteGroup", f.Source);
        Assert.AreEqual(reason != "missing", f.Layout.Groups.Contains(f.Source));
        Assert.IsEmpty(f.Layout.FreeIcons);
        Assert.IsEmpty(f.Layout.ItemLastMovedUtcTicks);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Removal_CompletesForUnchangedSelection(bool batch)
    {
        using var f = new Fixture();
        if (batch) f.Desktop.Selected.UnionWith(f.Source.ItemNames);
        var menu = f.OpenIcon();
        var item = batch ? Command(menu, "将所选", "移出分类框")
            : menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "移出分类框"));
        Close(menu);
        f.Click(item);
        Assert.IsTrue(f.Layout.FreeIcons.ContainsKey("source.txt"));
        Assert.AreEqual(batch, f.Layout.FreeIcons.ContainsKey("folder"));
        Assert.AreEqual(!batch, f.Source.ItemNames.Contains("folder"));
        Assert.IsTrue(File.Exists(f.Desktop.Source));
    }

    [STATestMethod]
    [DataRow("stale")]
    [DataRow("unconfirmed-source")]
    [DataRow("unconfirmed-target")]
    public void Drag_RejectsAReplacedSourceOrRestoringMember(string change)
    {
        using var f = new Fixture();
        if (change == "stale")
            f.Layout.Groups[0] = new GroupInfo { Id = f.Source.Id, ItemNames = ["source.txt"] };
        if (change == "unconfirmed-source") f.Layout.UndoItemsAwaitingScan.Add("source.txt");
        if (change == "unconfirmed-target")
        {
            f.Target.ItemNames.Add("restoring.txt");
            f.Layout.UndoItemsAwaitingScan.Add("restoring.txt");
        }
        var result = (GroupItemDropResult)f.Invoke("ApplyVirtualGroupDrop", "source.txt", f.Source,
            f.Target, 0, Array.Empty<string>())!;
        Assert.IsFalse(result.Applied);
        Assert.Contains("source.txt", f.Layout.Groups[0].ItemNames);
        Assert.DoesNotContain("source.txt", f.Target.ItemNames);
    }

    [STATestMethod]
    public void GroupAndIconMenus_ShowOnlyTheCountThatWillMove()
    {
        using var f = new Fixture();
        f.Source.ItemNames.Remove("folder");
        f.Layout.FreeIcons["folder"] = new IconPosition { X = 710, Y = 200 };
        f.Desktop.Selected.UnionWith(["source.txt", "folder"]);
        var menu = f.OpenIcon();
        StringAssert.Contains((string)Command(menu, "将所选", "移出分类框").Header, "1 项");
        Close(menu);
        StringAssert.Contains((string)Command(f.OpenGroup(f.Source), "移入此分组").Header, "1 项");
    }

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("restoring")]
    [DataRow("workspace")]
    [DataRow("identity")]
    [DataRow("unchanged")]
    public void IconUnselect_CannotToggleAnotherSelection(string change)
    {
        using var f = new Fixture();
        var menu = f.OpenIcon();
        var unselect = Command(menu, "取消选择");
        Close(menu);
        if (change == "selection") { f.Desktop.Selected.Clear(); f.Desktop.Selected.Add("folder"); }
        if (change == "restoring") f.Layout.UndoItemsAwaitingScan.Add("source.txt");
        if (change == "workspace") f.Layout.ActiveWorkspaceId = "other";
        if (change == "identity") f.Layout.ItemIdentities["source.txt"].FileId = "replacement";
        string[] expected = change == "unchanged" ? [] : f.Desktop.Selected.ToArray();
        f.Click(unselect);
        CollectionAssert.AreEquivalent(expected, f.Desktop.Selected.ToArray());
        f.Click(unselect);
        CollectionAssert.AreEquivalent(expected, f.Desktop.Selected.ToArray());
    }

    [STATestMethod]
    [DataRow("locked")]
    [DataRow("regrouped")]
    [DataRow("replaced")]
    [DataRow("repositioned")]
    public void Align_LeavesNewPositionAlone(string change)
    {
        using var f = new Fixture();
        f.Layout.IsEditMode = true;
        f.Source.ItemNames.Remove("source.txt");
        f.Layout.FreeIcons["source.txt"] = new IconPosition { X = 734, Y = 219 };
        var menu = f.Desktop.Window.CreateIconContextMenu(f.Desktop.Source, "source.txt", null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        if (change == "locked") f.Layout.IsEditMode = false;
        if (change == "regrouped") f.Source.ItemNames.Add("source.txt");
        if (change == "replaced") File.Move(f.Desktop.Source, f.Desktop.Source + ".old");
        if (change == "repositioned") f.Layout.FreeIcons["source.txt"].X = 833;
        double x = f.Layout.FreeIcons["source.txt"].X;
        f.Click(Command(menu, "对齐到网格"));
        Assert.AreEqual(x, f.Layout.FreeIcons["source.txt"].X);
        Assert.AreEqual(219, f.Layout.FreeIcons["source.txt"].Y);
    }

    [STATestMethod]
    [DataRow("drag")]
    [DataRow("workspace")]
    [DataRow("selection")]
    [DataRow("busy")]
    [DataRow("target")]
    [DataRow("menu")]
    public void Move_WhileWaitingForDisk_RevalidatesBeforeCommit(string change)
    {
        using var f = new Fixture();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var paths = f.Desktop.Field<DesktopPathSnapshot>("_desktopPaths");
        bool hold = false;
        var resolver = new DesktopPathResolver(folder =>
        {
            if (Volatile.Read(ref hold))
            {
                started.Set();
                release.Wait(TimeSpan.FromSeconds(10));
            }
            return (folder == Environment.SpecialFolder.DesktopDirectory
                ? paths.UserDesktop : paths.CommonDesktop).Path!;
        });
        f.Desktop.Set("_desktopPathResolver", resolver);
        f.Desktop.Set("_desktopPaths", resolver.Refresh());
        f.Desktop.Selected.Add("source.txt");
        var menu = f.OpenGroup(f.Target);
        Close(menu);
        Volatile.Write(ref hold, true);
        f.Desktop.RunFileCommand(() =>
        {
            Command(menu, "移入此分组").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            try
            {
                Assert.IsTrue(started.Wait(TimeSpan.FromSeconds(5)));
                switch (change)
                {
                    case "drag": f.Desktop.Set("_isControlPanelDragging", true); break;
                    case "workspace": f.Layout.ActiveWorkspaceId = "other"; break;
                    case "selection": f.Desktop.Selected.Add("folder"); break;
                    case "busy": f.Desktop.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Desktop.Source); break;
                    case "target": f.Target.Name = "新名称"; break;
                    case "menu": Close(f.OpenIcon()); break;
                }
            }
            finally { release.Set(); }
            return f.Desktop.Window.PendingIconAction;
        });
        Assert.IsEmpty(f.Target.ItemNames);
        Assert.Contains("source.txt", f.Source.ItemNames);
        Assert.IsEmpty(f.Layout.ItemLastMovedUtcTicks);
    }

    [STATestMethod]
    public void RemoveSingle_ChecksOnlyThatFileEvenWithOtherSelectedTasks()
    {
        using var f = new Fixture();
        f.Desktop.Selected.UnionWith(f.Source.ItemNames);
        f.Desktop.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Desktop.Folder);
        var menu = f.OpenIcon();
        var one = Command(menu, "将此项移出分类框");
        Assert.IsTrue(one.IsEnabled);
        Assert.IsFalse(Command(menu, "将所选", "移出分类框").IsEnabled);
        f.Click(one);
        Assert.IsTrue(f.Layout.FreeIcons.ContainsKey("source.txt"));
        Assert.Contains("folder", f.Source.ItemNames);
    }

    [STATestMethod]
    public void Remove_AfterPreviewUnloads_UsesReviewedMembership()
    {
        using var f = new Fixture();
        bool realized = true;
        var menu = f.Desktop.Window.CreateIconContextMenu(f.Desktop.Source, "source.txt", f.Source, () => realized);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var item = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "移出分类框"));
        Close(menu);
        f.Desktop.RunFileCommand(() =>
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            realized = false;
            return f.Desktop.Window.PendingIconAction;
        });
        Assert.IsTrue(f.Layout.FreeIcons.ContainsKey("source.txt"));
    }

    [STATestMethod]
    public void WholeGroup_RejectsChangedRuleOwnership()
    {
        using var f = new Fixture();
        var menu = f.OpenGroup(f.Source);
        f.Source.UserRuleId = "rule";
        f.Click(Command(menu, "选择此分组"));
        Assert.IsEmpty(f.Desktop.Selected);
    }

    [STATestMethod]
    public void GroupMenu_RejectsLaterCommandAfterUnrelatedMenuOpens()
    {
        using var f = new Fixture();
        var menu = f.OpenGroup(f.Source);
        Close(menu);
        var otherMenu = new ContextMenu();
        f.Invoke("TrackGroupContextMenu", otherMenu);
        otherMenu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Close(otherMenu);
        f.Click(Command(menu, "选择此分组"));
        Assert.IsEmpty(f.Desktop.Selected);
    }

    [STATestMethod]
    public void Sort_DoesNotMutateAReplacedGroup()
    {
        using var f = new Fixture();
        var sort = Command(f.OpenGroup(f.Source), "排序");
        var name = sort.Items.OfType<MenuItem>().Single(x => Equals(x.Tag, GroupSortMode.Name));
        f.Layout.Groups[0] = new GroupInfo { Id = f.Source.Id };
        f.Click(name);
        Assert.AreEqual(GroupSortMode.Custom, f.Source.SortMode);
        Assert.AreEqual(GroupSortMode.Custom, f.Layout.Groups[0].SortMode);
    }

    private static MenuItem Command(ContextMenu menu, params string[] parts) =>
        menu.Items.OfType<MenuItem>().Single(item => item.Header is string header && parts.All(header.Contains));
    private static void Close(ContextMenu menu) => menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));

    private sealed class Fixture : IDisposable
    {
        public Desktop Desktop { get; } = new();
        public AppLayoutData Layout => Desktop.Field<AppLayoutData>("_appLayout");
        public GroupInfo Source { get; } = new() { Name = "资料", ItemNames = ["source.txt", "folder"] };
        public GroupInfo Target { get; } = new() { Name = "收藏", X = 390 };

        public Fixture()
        {
            Layout.Groups.AddRange([Source, Target]);
            Layout.SnapToGrid = false;
            Desktop.Items.Add("source.txt", Desktop.Source);
            Desktop.Items.Add("folder", Desktop.Folder);
            foreach (var pair in Desktop.Items)
                Layout.ItemIdentities[pair.Key] = DesktopItemIdentityReader.ReadFile(pair.Value, out _);
            Desktop.Set("_desktopGeometry", new DesktopGeometry([
                new DesktopMonitorRegion { DeviceName = "TEST", IsPrimary = true,
                    Bounds = new Rect(0, 0, 1200, 800), WorkArea = new Rect(0, 0, 1200, 800) }
            ]));
            Desktop.Window.ControlPanel.Visibility = Visibility.Collapsed;
        }

        public object? Invoke(string method, params object?[] args) => typeof(MainWindow)
            .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Desktop.Window, args);
        public ContextMenu OpenGroup(GroupInfo group)
        {
            var container = (Border)Invoke("CreateGroupVisual", group, Desktop.Items)!;
            return Open(((Border)((Grid)container.Child).Children[0]).ContextMenu);
        }
        public ContextMenu OpenIcon() => Open(Desktop.Window.CreateIconContextMenu(Desktop.Source, "source.txt", Source));
        private static ContextMenu Open(ContextMenu menu)
        {
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            return menu;
        }
        public void Click(MenuItem item) => Desktop.RunFileCommand(() =>
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            return Desktop.Window.PendingIconAction;
        });
        public void Dispose() => Desktop.Dispose();
    }
}
