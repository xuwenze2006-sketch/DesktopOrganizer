using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchContinuityTests
{
    private const string First = "a.txt";
    private const string Target = "b.txt";

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("created")]
    [DataRow("lost")]
    [DataRow("path")]
    [DataRow("missing")]
    [DataRow("workspace")]
    [DataRow("busy")]
    [DataRow("closing")]
    [DataRow("unavailable")]
    [DataRow("undo")]
    [DataRow("filter")]
    [DataRow("keyword")]
    [DataRow("group")]
    [DataRow("pending")]
    [DataRow("type")]
    public void Copy_RequiresTheDisplayedItemAndMatchingContext(string change)
    {
        using var f = new Fixture();
        var copied = new List<string>();
        var search = Create(f, copied);
        if (change == "filter") search.TagFilterSelector.SelectedValue = "课程";
        if (change == "keyword") search.QueryBox.Text = "课程";
        Assert.AreEqual(Target, SelectedName(search));
        object selected = search.ResultsList.SelectedItem;
        Change(f, change);
        Copy(search);
        Assert.IsEmpty(copied);
        Assert.AreSame(selected, search.ResultsList.SelectedItem);
        Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
        Assert.IsFalse(string.IsNullOrWhiteSpace(search.LocateFeedbackText.Text));
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("created")]
    [DataRow("lost")]
    [DataRow("path")]
    [DataRow("workspace")]
    [DataRow("undo")]
    [DataRow("busy")]
    public void Locate_DoesNotReplaceDesktopSelectionFromAnObsoleteRow(string change)
    {
        using var f = new Fixture();
        var search = Create(f, []);
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.Add(First);
        Change(f, change);
        search.LocateButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.IsTrue(selected.SetEquals([First]));
        Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
        Assert.AreEqual(Target, SelectedName(search));
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("created")]
    [DataRow("lost")]
    [DataRow("path")]
    [DataRow("workspace")]
    [DataRow("missing")]
    [DataRow("undo")]
    [DataRow("unselected")]
    public void MoreResults_NeverMovesTheSelectionToADifferentItem(string change)
    {
        using var f = new Fixture();
        var copied = new List<string>();
        var search = Create(f, copied, paged: true);
        if (change == "unselected") search.ResultsList.SelectedIndex = -1;
        else Change(f, change);
        More(search);
        Assert.IsNull(search.ResultsList.SelectedItem);
        Assert.IsFalse(search.ResultActionPanel.IsEnabled);
        Copy(search);
        Assert.IsEmpty(copied);
        More(search);
        Assert.IsNull(search.ResultsList.SelectedItem);
        search.ResultsList.SelectedIndex = 0;
        Copy(search);
        CollectionAssert.AreEqual(new[] { f.Items[First] }, copied);
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("workspace")]
    [DataRow("path")]
    public void QueryChange_DoesNotPinADifferentItemWithTheSameName(string change)
    {
        using var f = new Fixture();
        var search = Create(f, []);
        Change(f, change);
        search.QueryBox.Text = "b.txt";
        Assert.AreEqual(1, search.ResultsList.Items.Count);
        Assert.IsNull(search.ResultsList.SelectedItem);
        Assert.IsFalse(search.ResultActionPanel.IsEnabled);
    }

    [STATestMethod]
    public void Paging_UsesTheNewIdentityEvenWhenSearchMetadataIsUnchanged()
    {
        using var f = new Fixture();
        var copied = new List<string>();
        var search = Create(f, copied, paged: true);
        Change(f, "replace");
        More(search);
        search.ResultsList.SelectedIndex = 1;
        Copy(search);
        Assert.HasCount(1, copied);
        f.Layout.ItemIdentities[Target].FileId = Target;
        Copy(search);
        Assert.HasCount(1, copied);
    }

    [STATestMethod]
    public void UndoPlaceholder_DisappearsFromResultsAndFacetsUntilTheScanAcceptsIt()
    {
        using var f = new Fixture();
        var search = Create(f, []);
        search.TagFilterSelector.SelectedValue = "课程";
        Assert.AreEqual(1, search.ResultsList.Items.Count);
        Change(f, "undo");
        search.QueryBox.Text = "txt";
        Assert.AreEqual(0, search.ResultsList.Items.Count);
        Assert.IsEmpty(f.Window.GetLoadedDesktopSearchIndex().GetFilterOptions().Tags);
        Assert.AreEqual("课程", search.TagFilterSelector.SelectedValue);
        f.Layout.UndoItemsAwaitingScan.Clear();
        search.QueryBox.Text = "";
        Assert.AreEqual(Target, SelectedName(search));
    }

    [STATestMethod]
    public void DoubleClick_DoesNotLocateAPreviouslySelectedDifferentRow()
    {
        using var f = new Fixture();
        var search = Create(f, []);
        var root = (Grid)search.Content;
        root.Measure(new Size(760, 520));
        root.Arrange(new Rect(0, 0, 760, 520));
        root.UpdateLayout();
        var first = search.ResultsList.ItemContainerGenerator.ContainerFromIndex(0);
        Assert.IsNotNull(first);
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = Control.MouseDoubleClickEvent, Source = first
        };
        typeof(DesktopSearchWindow).GetMethod("ResultsList_MouseDoubleClick",
            BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(search, [search.ResultsList, e]);
        Assert.IsEmpty(f.Field<HashSet<string>>("_selectedItemNames"));
    }

    [STATestMethod]
    [DataRow("labels")]
    [DataRow("busy")]
    [DataRow("content")]
    [DataRow("reorder")]
    public void UpdatesOutsideTheTargetOrOrdinaryEdits_DoNotBreakTheAction(string change)
    {
        using var f = new Fixture();
        var copied = new List<string>();
        var search = Create(f, copied);
        switch (change)
        {
            case "labels": f.Layout.ItemTags[First] = ["新标签"]; break;
            case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[First]); break;
            case "content": f.Layout.ItemIdentities[Target].LastWriteTimeUtcTicks = 42; break;
            case "reorder": f.Items.Add("0.txt", Path.Combine(f.UserA, "0.txt")); break;
        }
        Copy(search);
        CollectionAssert.AreEqual(new[] { f.Items[Target] }, copied);
        Assert.AreEqual(Target, SelectedName(search));
    }

    private static void More(DesktopSearchWindow search) =>
        search.LoadMoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Copy(DesktopSearchWindow search) =>
        search.CopyPathButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static string SelectedName(DesktopSearchWindow search) =>
        (string)search.ResultsList.SelectedItem.GetType().GetProperty("DisplayName")!.GetValue(search.ResultsList.SelectedItem)!;

    private static DesktopSearchWindow Create(Fixture f, List<string> copied, bool paged = false)
    {
        foreach (string name in new[] { First, Target })
        {
            f.Items[name] = Path.Combine(f.UserA, name);
            f.Layout.ItemIdentities[name] = new()
            {
                FileId = name, LastKnownPath = f.Items[name], CreationTimeUtcTicks = 123
            };
        }
        if (paged)
            for (int i = 0; i < 110; i++)
                f.Items[$"c{i}.txt"] = Path.Combine(f.UserA, $"c{i}.txt");
        f.Layout.ItemTags[Target] = ["课程"];
        var search = new DesktopSearchWindow(f.Window, copied.Add);
        search.ResultsList.SelectedIndex = 1;
        return search;
    }

    private static void Change(Fixture f, string change)
    {
        switch (change)
        {
            case "replace": f.Layout.ItemIdentities[Target].FileId = "different"; break;
            case "created": f.Layout.ItemIdentities[Target].CreationTimeUtcTicks++; break;
            case "lost": f.Layout.ItemIdentities[Target].FileId = null; break;
            case "path": f.Items[Target] = Path.Combine(f.Common, Target); break;
            case "missing": f.Items.Remove(Target); break;
            case "workspace": f.Layout.ActiveWorkspaceId = "another"; break;
            case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[Target]); break;
            case "closing": f.Set("_isClosing", true); break;
            case "unavailable": f.Set("_desktopScanUnavailable", true); break;
            case "undo": f.Layout.UndoItemsAwaitingScan.Add(Target); break;
            case "keyword":
            case "filter": f.Layout.ItemTags[Target].Clear(); break;
            case "group": f.Layout.Groups.Add(new GroupInfo { Name = "资料", ItemNames = [Target] }); break;
            case "pending": f.Layout.InboxItems[Target] = new(); break;
            case "type": f.Layout.ItemIdentities[Target].IsDirectory = true; break;
            default: Assert.Fail(change); break;
        }
    }
}
