using System.IO;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopTagMenuContinuityTests
{
    private const string First = "one.txt", Second = "two.txt", Third = "three.txt";

    [STATestMethod]
    [DataRow("replace", "id")]
    [DataRow("replace", "owner")]
    [DataRow("replace", "path")]
    [DataRow("one", "id")]
    [DataRow("one", "selection")]
    [DataRow("add", "selection")]
    [DataRow("add", "created")]
    [DataRow("add", "busy")]
    [DataRow("remove", "undo")]
    [DataRow("remove", "workspace")]
    [DataRow("remove", "owner")]
    public void StaleMenu_DoesNotPassNewTargetsToDialog(string command, string change)
    {
        using var f = new Fixture();
        var selected = Seed(f);
        bool opened = false;
        if (command == "replace") selected.Remove(Second);
        var menu = Open(f, _ => { opened = true; return false; });
        var item = Command(menu, command);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        switch (change)
        {
            case "id": f.Layout.ItemIdentities[First].FileId = "replacement"; break;
            case "owner": Open(f, _ => false); break;
            case "path": f.Items[First] = Path.Combine(f.Common, First); break;
            case "selection": selected.Remove(command == "one" ? First : Second); selected.Add(Third); break;
            case "created": f.Layout.ItemIdentities[Second].CreationTimeUtcTicks = 10; break;
            case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[Second]); break;
            case "undo": f.Layout.UndoItemsAwaitingScan.Add(Second); break;
            case "workspace": f.Layout.ActiveWorkspaceId = "other"; break;
        }
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.IsFalse(opened);
        Assert.IsFalse(string.IsNullOrEmpty(f.Window.StatusText.Text));
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("one")]
    [DataRow("add")]
    [DataRow("remove")]
    public void ReopenedMenu_UsesCurrentSelectionOnceEvenAfterClosed(string command)
    {
        using var f = new Fixture();
        var selected = Seed(f);
        if (command == "replace") selected.Remove(Second);
        int openings = 0;
        var menu = Open(f, dialog =>
        {
            openings++;
            dialog.InputBox.Text = command == "remove" ? "已有" : "新增";
            return dialog.TryAcceptInput();
        });
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        f.Layout.ItemIdentities[First].FileId = "replacement";
        if (selected.Remove(Second)) selected.Add(Third);
        if (command == "one") f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[Third]);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var item = Command(menu, command);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.AreEqual(1, openings);
        CollectionAssert.AreEqual(new[] { "已有" }, f.Layout.ItemTags[Second]);
        if (command == "remove")
        {
            Assert.IsFalse(f.Layout.ItemTags.ContainsKey(First));
            Assert.IsFalse(f.Layout.ItemTags.ContainsKey(Third));
        }
        else
        {
            Assert.Contains("新增", f.Layout.ItemTags[First]);
            Assert.AreEqual(command == "add", f.Layout.ItemTags[Third].Contains("新增"));
        }
    }

    private static ContextMenu Open(Fixture f, Func<SimpleInputDialog, bool?> confirm)
    {
        var menu = f.Window.CreateIconContextMenu(f.Items[First], First, null, confirmTags: confirm);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        return menu;
    }

    private static MenuItem Command(ContextMenu menu, string command)
    {
        var visible = menu.Items.OfType<MenuItem>().Single(item => item.Visibility == Visibility.Visible &&
            item.Header is string header && header.StartsWith("本地标签", StringComparison.Ordinal));
        if (command == "replace") return visible;
        string prefix = command switch { "one" => "编辑此项", "add" => "为所选", _ => "从所选" };
        return visible.Items.OfType<MenuItem>().Single(item =>
            item.Header is string header && header.StartsWith(prefix, StringComparison.Ordinal));
    }

    private static HashSet<string> Seed(Fixture f)
    {
        f.Set("_isAttachedToDesktop", true);
        foreach (string name in new[] { First, Second, Third })
        {
            f.Items[name] = Path.Combine(f.UserA, name);
            f.Layout.ItemIdentities[name] = new() { LastKnownPath = f.Items[name], FileId = name };
            f.Layout.ItemTags[name] = ["已有"];
        }
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.UnionWith([First, Second]);
        return selected;
    }
}
