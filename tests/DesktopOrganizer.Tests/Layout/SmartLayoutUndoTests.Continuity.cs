using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class SmartLayoutContinuityTests
{
    private const string Arrange = "SmartArrangeGroupsButton_Click";
    private const string Fit = "AutoFitAllGroupsButton_Click";
    private const string Undo = "UndoSmartLayoutButton_Click";
    private static readonly Point Original = new(650, 300);

    [STATestMethod]
    [DataRow(Arrange)]
    [DataRow(Fit)]
    public void Repeat_LeavesTheActualUndoAndDoesNotScheduleAnotherSave(string command)
    {
        using var f = new Fixture();
        GroupInfo group = Prepare(f);
        Run(f, command);
        var snapshot = f.Field<object>("_lastSmartLayoutSnapshot");
        Assert.IsNotNull(snapshot);
        Assert.AreNotEqual(Original, Position(group));
        ResetSave(f);

        Run(f, command);
        Assert.AreSame(snapshot, f.Field<object>("_lastSmartLayoutSnapshot"));
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
        AssertNoSave(f);
        Run(f, Undo);
        Assert.AreEqual(Original, Position(group));
        Assert.IsTrue(group.IsSizeLocked);
        Assert.IsFalse(f.Window.UndoSmartLayoutButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow(Arrange)]
    [DataRow(Fit)]
    [DataRow(Undo)]
    public void ReservedFile_RejectsLateLayoutCommandsAndKeepsPriorUndo(string command)
    {
        using var f = new Fixture();
        GroupInfo group = Prepare(f);
        Run(f, Arrange);
        Point arranged = Position(group);
        var before = f.Field<object>("_lastSmartLayoutSnapshot");
        ResetSave(f);
        var keys = Reserve(f, "pending.txt");

        Run(f, command);
        Assert.AreSame(before, f.Field<object>("_lastSmartLayoutSnapshot"));
        Assert.AreEqual(arranged, Position(group));
        Assert.IsTrue(group.IsSizeLocked);
        AssertNoSave(f);
        StringAssert.Contains(f.Window.StatusText.Text, "文件");
        f.Invoke("ReleaseFileOperation", keys);
        Run(f, Undo);
        Assert.AreEqual(Original, Position(group));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MultipleReservations_OnlyLastReleaseReenablesAvailableCommands(bool invalidated)
    {
        using var f = new Fixture();
        Prepare(f);
        Run(f, Arrange);
        var first = Reserve(f, "first.txt");
        var second = Reserve(f, "second.txt");
        Assert.IsFalse(f.Window.UndoSmartLayoutButton.IsEnabled);
        if (invalidated) f.Invoke("SetSmartLayoutUndoSnapshot", (object?)null);
        f.Invoke("ReleaseFileOperation", first);
        AssertCommands(false, false);
        f.Invoke("ReleaseFileOperation", second);
        AssertCommands(true, !invalidated);

        void AssertCommands(bool layoutEnabled, bool undoEnabled)
        {
            Assert.AreEqual(undoEnabled, f.Window.UndoSmartLayoutButton.IsEnabled);
            foreach (string id in new[] { "smart-layout", "fit-all" })
            {
                var button = Descendants(f.Window).OfType<Button>().Single(b => AutomationProperties.GetAutomationId(b) == id);
                Assert.AreEqual(layoutEnabled, button.IsEnabled);
            }
        }
    }

    [STATestMethod]
    [DataRow("workspace")]
    [DataRow("moved")]
    [DataRow("resized")]
    [DataRow("new-group")]
    [DataRow("removed-group")]
    [DataRow("portal")]
    [DataRow("new-icon")]
    public void Undo_RefusesStaleOrBlockedRestoreBeforeChangingAnyGroup(string change)
    {
        using var f = new Fixture();
        GroupInfo group = Prepare(f);
        f.Layout.Groups.Add(new GroupInfo { Id = "second", X = 650, Y = 90, Width = 200, Height = 150, IsSizeLocked = true });
        Run(f, Arrange);
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
        switch (change)
        {
            case "workspace": WorkspaceLayoutManager.CreateAndActivate(f.Layout, "另一个工作区", DateTime.UnixEpoch); break;
            case "moved": group.X += 35; break;
            case "resized": group.Width += 0.25; break;
            case "new-group": f.Layout.Groups.Add(new GroupInfo { X = Original.X, Y = Original.Y }); break;
            case "removed-group": f.Layout.Groups.Remove(group); break;
            case "portal": f.Layout.FolderPortals.Add(new FolderPortalInfo { X = Original.X, Y = Original.Y }); break;
            case "new-icon": f.Layout.FreeIcons["new.txt"] = new IconPosition { X = Original.X, Y = Original.Y }; break;
        }
        string current = f.LayoutPositionsAndGroups();
        ResetSave(f);
        Run(f, Undo);
        Assert.AreEqual(current, f.LayoutPositionsAndGroups());
        Assert.IsNull(f.Field<object?>("_lastSmartLayoutSnapshot"));
        Assert.IsFalse(f.Window.UndoSmartLayoutButton.IsEnabled);
        AssertNoSave(f);
    }

    [STATestMethod]
    public void Undo_KeepsRenameSelectionAndManualMembershipWhenLayoutStillMatches()
    {
        using var f = new Fixture();
        GroupInfo group = Prepare(f);
        Run(f, Arrange);
        group.Name = "新名称";
        group.ItemNames.Add("new.txt");
        group.ManuallyAssignedItemNames.Add("new.txt");
        f.Items["new.txt"] = Path.Combine(f.UserA, "new.txt");
        f.Field<HashSet<string>>("_selectedItemNames").Add("new.txt");
        f.Layout.FreeIcons["unrelated.txt"] = new IconPosition { X = 1100, Y = 650 };
        Run(f, Undo);
        Assert.AreEqual(Original, Position(group));
        Assert.AreEqual("新名称", group.Name);
        Assert.IsTrue(group.ManuallyAssignedItemNames.Contains("new.txt"));
        Assert.IsTrue(f.Field<HashSet<string>>("_selectedItemNames").Contains("new.txt"));
        Assert.IsTrue(f.Layout.FreeIcons.ContainsKey("unrelated.txt"));
    }

    private static GroupInfo Prepare(Fixture f)
    {
        f.Set("_desktopGeometry", new DesktopGeometry([
            new DesktopMonitorRegion { DeviceName = "test", IsPrimary = true,
                Bounds = new Rect(0, 0, 1200, 800), WorkArea = new Rect(0, 0, 1200, 800) }
        ]));
        f.Layout.Groups.Clear();
        f.Layout.FolderPortals.Clear();
        f.Layout.FreeIcons.Clear();
        var group = new GroupInfo { Id = "source", Name = "手工分类", X = Original.X, Y = Original.Y,
            Width = 220, Height = 150, IsSizeLocked = true };
        f.Layout.Groups.Add(group);
        return group;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private static HashSet<string> Reserve(Fixture f, string name)
    {
        object?[] args = [new[] { Path.Combine(f.UserA, name) }, "busy", null];
        Assert.IsTrue((bool)f.Invoke("TryReserveFileOperation", args)!);
        return (HashSet<string>)args[2]!;
    }

    private static void ResetSave(Fixture f)
    {
        f.Field<DispatcherTimer>("_layoutSaveTimer").Stop();
        f.Set("_layoutDirty", false);
    }

    private static void AssertNoSave(Fixture f)
    {
        Assert.IsFalse(f.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    private static void Run(Fixture f, string command) => f.Invoke(command, f.Window, new RoutedEventArgs());
    private static Point Position(GroupInfo group) => new(group.X, group.Y);
}
