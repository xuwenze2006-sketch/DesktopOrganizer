using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;
using FakeClipboard = DesktopOrganizer.Tests.DesktopFileClipboardTests.FakeClipboard;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchActionTests
{
    private const string Name = "b.txt";

    [STATestMethod]
    [DataRow("Open", "replace")]
    [DataRow("Reveal", "replace")]
    [DataRow("CopyPath", "replace")]
    [DataRow("Locate", "replace")]
    [DataRow("Open", "missing")]
    [DataRow("Open", "shadow")]
    [DataRow("Open", "identity-gap")]
    [DataRow("Reveal", "root")]
    [DataRow("Open", "edit")]
    [DataRow("Reveal", "folder")]
    [DataRow("CopyPath", "edit")]
    [DataRow("Locate", "edit")]
    public void FileActions_VerifyTheDisplayedTargetBeforeWatcherNotification(string action, string change)
    {
        using var f = new Fixture();
        string path = Seed(f, change);
        var log = new List<string>();
        var search = Search(f, log);
        bool closed = false;
        search.Closed += (_, _) => closed = true;
        switch (change)
        {
            case "missing": File.Move(path, Path.Combine(f.Root, Name)); break;
            case "replace": Replace(f, path); break;
            case "shadow": File.WriteAllText(Path.Combine(f.UserA, Name), "user"); break;
            case "root": f.UserPath = f.UserB; break;
            case "edit": File.AppendAllText(path, "edited"); break;
        }
        using var gap = change == "identity-gap" ? new DesktopIdentityContinuityTests.IdentityReadGap(path) : null;
        Run(() => Click(search, action));
        bool success = change is "edit" or "folder";
        bool located = success && action == "Locate";
        Assert.AreEqual(located, closed);
        Assert.AreEqual(located, f.Field<HashSet<string>>("_selectedItemNames").Contains(Name));
        if (success && !located)
            CollectionAssert.AreEqual(new[] { action == "CopyPath" ? path : $"{action}/{change == "folder"}/{path}" }, log);
        else Assert.IsEmpty(log);
        if (!success) Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
    }

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("query")]
    [DataRow("calculator")]
    [DataRow("close")]
    [DataRow("late-selection")]
    [DataRow("layout")]
    [DataRow("inbox")]
    [DataRow("tags")]
    [DataRow("other-copy")]
    [DataRow("external-copy")]
    [DataRow("busy")]
    [DataRow("repeat")]
    public void Verification_ObservesNewerIntentAndLateStateChanges(string change)
    {
        using var f = new Fixture();
        string path = Seed(f);
        var log = new List<string>();
        var search = Search(f, log);
        var clipboard = f.Field<FakeClipboard>("_desktopFileClipboard");
        // UI 线程放行后才能执行核验回调。
        Run(() =>
        {
            var task = Click(search, change == "late-selection" ? "Open" : "CopyPath");
            Assert.IsFalse(task.IsCompleted);
            Assert.IsFalse(search.ResultActionPanel.IsEnabled);
            switch (change)
            {
                case "late-selection":
                case "selection":
                    search.ResultsList.SelectedIndex = 0;
                    search.ResultsList.SelectedIndex = 1;
                    break;
                case "query": search.QueryBox.Text = "b"; break;
                case "calculator":
                    search.QueryBox.Text = "=2+3";
                    Assert.IsTrue(search.TryExecuteCalculatorShortcut(Key.Enter, ModifierKeys.None, false));
                    break;
                case "close": search.Close(); break;
                case "layout": f.Layout.ActiveWorkspaceId = "other"; break;
                case "inbox": f.Layout.InboxItems[Name] = new(); break;
                case "tags": f.Layout.ItemTags[Name] = ["added"]; break;
                case "other-copy": f.Window.BeginTextCopy(); break;
                case "external-copy": clipboard.Sequence++; break;
                case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(path); break;
                case "repeat": Assert.AreSame(task, Click(search, "CopyPath")); break;
            }
            return task;
        });
        if (change == "calculator") CollectionAssert.AreEqual(new[] { "5" }, log);
        else if (change == "repeat") CollectionAssert.AreEqual(new[] { path }, log);
        else Assert.IsEmpty(log);
        if (change is "selection" or "late-selection" or "query")
        {
            Assert.IsTrue(search.ResultActionPanel.IsEnabled);
            Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
            Assert.AreEqual(Visibility.Collapsed, search.LocateFeedbackCard.Visibility);
        }
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("same")]
    [DataRow("none")]
    [DataRow("query")]
    [DataRow("calculator")]
    [DataRow("scan-failure")]
    [DataRow("during-action")]
    [DataRow("during-scan")]
    public void Refresh_PreservesTheLatestQueryAndOnlyKeepsTheSameTarget(string change)
    {
        using var f = new Fixture();
        string path = Seed(f);
        var log = new List<string>();
        f.Layout.ItemTags[Name] = ["资料"];
        var search = Search(f, log);
        search.QueryBox.Text = change == "none" ? "new" : "txt";
        if (change == "same") search.TagFilterSelector.SelectedValue = "资料";
        if (change == "replace") Replace(f, path);
        if (change == "scan-failure") f.UserPath = Path.Combine(f.Root, "offline");
        Run(() =>
        {
            Task action = change == "during-action" ? Click(search, "Open") : Task.CompletedTask;
            if (change == "during-scan") f.Invoke("RefreshDesktopSnapshotAsync", false, null);
            File.WriteAllText(Path.Combine(f.UserA, "new.txt"), "new");
            Task refresh = search.RefreshFromDesktopAsync();
            Assert.IsFalse(search.RefreshButton.IsEnabled);
            Assert.IsFalse(search.ResultActionPanel.IsEnabled);
            if (change == "query") search.QueryBox.Text = "new";
            if (change == "calculator") search.QueryBox.Text = "=1+1";
            return Task.WhenAll(action, refresh);
        });
        Assert.IsTrue(search.RefreshButton.IsEnabled);
        Assert.IsEmpty(log);
        if (change == "calculator")
        {
            Assert.AreEqual("2", search.CalculatorResultText.Text);
            Assert.AreEqual(Visibility.Collapsed, search.ResultsList.Visibility);
            return;
        }
        Assert.AreEqual(change is "query" or "none" ? "new" : "txt", search.QueryBox.Text);
        Assert.AreEqual(change switch
        {
            "same" or "query" or "none" => 1,
            "scan-failure" => 2,
            _ => 3
        }, search.ResultsList.Items.Count);
        if (change == "same") Assert.AreEqual("资料", search.TagFilterSelector.SelectedValue);
        if (change == "scan-failure")
        {
            Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
            return;
        }
        if (change == "replace")
        {
            Assert.IsNull(search.ResultsList.SelectedItem);
            search.ResultsList.SelectedIndex = 1;
        }
        Run(() => Click(search, "CopyPath"));
        CollectionAssert.AreEqual(new[] { f.Items[change is "none" or "query" ? "new.txt" : Name] }, log);
    }

    [STATestMethod]
    public void NarrowingAStillLargeQuery_DoesNotSelectAnUnrelatedFirstItem()
    {
        using var f = new Fixture();
        for (int i = 0; i < 110; i++) f.Items[$"report{i:D3}"] = Path.Combine(f.UserA, $"report{i:D3}");
        var search = new DesktopSearchWindow(f.Window);
        search.LoadMoreButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        search.ResultsList.SelectedIndex = 79;
        search.QueryBox.Text = "report";
        Assert.AreEqual(50, search.ResultsList.Items.Count);
        Assert.IsNull(search.ResultsList.SelectedItem);
        Assert.IsFalse(search.ResultActionPanel.IsEnabled);
        Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
    }

    [STATestMethod]
    public void DoubleClick_StraddlingReplacementDoesNotLocateTheNewFile()
    {
        using var f = new Fixture();
        string path = Seed(f);
        var search = Search(f, []);
        var root = (Grid)search.Content;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        ListBoxItem Row()
        {
            root.Measure(new Size(760, 520));
            root.Arrange(new Rect(0, 0, 760, 520));
            root.UpdateLayout();
            return (ListBoxItem)search.ResultsList.ItemContainerGenerator.ContainerFromIndex(1);
        }
        Row().RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
            { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Replace(f, path);
        Run(search.RefreshFromDesktopAsync);
        search.ResultsList.SelectedIndex = 1;
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
        {
            RoutedEvent = Control.MouseDoubleClickEvent, Source = Row()
        };
        Run(() =>
        {
            typeof(DesktopSearchWindow).GetMethod("ResultsList_MouseDoubleClick",
                BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(search, [search.ResultsList, e]);
            return search.PendingSearchAction;
        });
        Assert.IsFalse(f.Field<HashSet<string>>("_selectedItemNames").Contains(Name));
        Assert.AreEqual(Visibility.Visible, search.LocateFeedbackCard.Visibility);
    }

    [STATestMethod]
    [DataRow("Open", "same")]
    [DataRow("Open", "replace")]
    [DataRow("Open", "selection")]
    [DataRow("Open", "owner")]
    [DataRow("Reveal", "folder")]
    [DataRow("Reveal", "workspace")]
    [DataRow("Reveal", "new-menu")]
    [DataRow("Reveal", "undo")]
    [DataRow("Double", "same")]
    [DataRow("Double", "replace")]
    [DataRow("Double", "different")]
    [DataRow("Double", "busy")]
    [DataRow("Double", "workspace")]
    [DataRow("Double", "another-press")]
    public void LocatedIcon_UsesTheSameFileForQuickActions(string command, string change)
    {
        using var f = new Fixture();
        string path = Seed(f, change);
        var log = new List<string>();
        Run(() => Click(Search(f, log), "Locate"));
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        Assert.IsTrue(selected.SetEquals([Name]));
        bool owner = true;
        void Record(string actual, bool reveal, bool folder) => log.Add($"{actual}/{reveal}/{folder}");
        var icon = f.CreateIcon(path, Name);
        var other = f.CreateIcon(f.Items["a.txt"], "a.txt");
        var menu = f.Window.CreateIconContextMenu(path, Name, null, () => owner, openTarget: Record);
        if (command == "Double")
            Assert.IsFalse(f.Window.HandleIconOpenGesture(icon, 1, Record));
        else
        {
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        }
        if (change == "replace") Replace(f, path);
        Run(() =>
        {
            if (command == "Double")
                Assert.IsTrue(f.Window.HandleIconOpenGesture(change == "different" ? other : icon, 2, Record));
            else
            {
                string caption = command == "Open" ? "打开" : "在资源管理器中显示";
                menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, caption))
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            switch (change)
            {
                case "owner": owner = false; break;
                case "workspace": f.Layout.ActiveWorkspaceId = "other"; break;
                case "selection": selected.Clear(); break;
                case "busy": f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(path); break;
                case "undo": f.Layout.UndoItemsAwaitingScan.Add(Name); break;
                case "new-menu": menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent)); break;
                case "another-press": f.Window.HandleIconOpenGesture(other, 1, Record); break;
            }
            return f.Window.PendingIconAction;
        });
        if (change is "same" or "folder")
            CollectionAssert.AreEqual(new[] { $"{path}/{command == "Reveal"}/{change == "folder"}" }, log);
        else Assert.IsEmpty(log);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LocateThenBatchTag_UpdatesTheFilterAndRejectsStaleActions(bool remove)
    {
        using var f = new Fixture();
        string path = Seed(f);
        var log = new List<string>();
        if (remove)
            foreach (string name in f.Items.Keys) f.Layout.ItemTags[name] = ["课程"];
        var before = Search(f, log);
        if (remove) before.TagFilterSelector.SelectedValue = "课程";
        Run(() => Click(Search(f, log), "Locate"));
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        Assert.IsTrue(selected.SetEquals([Name]));
        selected.Add("a.txt");
        f.Set("_isAttachedToDesktop", true);
        var menu = f.Window.CreateIconContextMenu(path, Name, null, confirmTags: dialog =>
        {
            f.Set("_isAttachedToDesktop", false);
            dialog.InputBox.Text = "课程";
            Task<bool>? accepted = null;
            Run(() => accepted = dialog.TryAcceptInputAsync());
            return accepted!.GetAwaiter().GetResult();
        });
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var labels = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "本地标签"));
        var command = labels.Items.OfType<MenuItem>().Single(item =>
            item.Header is string s && s.StartsWith(remove ? "从所选" : "为所选", StringComparison.Ordinal));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.AreEqual(remove ? 0 : 2, f.Layout.ItemTags.Count);
        Run(() => Click(before, "CopyPath"));
        Assert.IsEmpty(log);
        Assert.AreEqual(Visibility.Visible, before.LocateFeedbackCard.Visibility);
        Run(before.RefreshFromDesktopAsync);
        if (!remove) before.TagFilterSelector.SelectedValue = "课程";
        Assert.AreEqual("课程", before.TagFilterSelector.SelectedValue);
        Assert.AreEqual(remove ? 0 : 2, before.ResultsList.Items.Count);
        if (remove) Assert.IsFalse(before.ResultActionPanel.IsEnabled);
        else
        {
            Run(() => Click(before, "CopyPath"));
            CollectionAssert.AreEqual(new[] { path }, log);
        }
    }

    private static Task Click(DesktopSearchWindow window, string action)
    {
        typeof(DesktopSearchWindow).GetMethod(action + "_Click", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(window, [window, new RoutedEventArgs()]);
        return window.PendingSearchAction;
    }

    private static string Seed(Fixture f, string? change = null)
    {
        string path = Path.Combine(change == "shadow" ? f.Common : f.UserA, Name);
        if (change == "folder") Directory.CreateDirectory(path);
        else File.WriteAllText(path, "original");
        File.WriteAllText(Path.Combine(f.UserA, "a.txt"), "other");
        f.Refresh();
        return path;
    }

    private static void Replace(Fixture f, string path)
    {
        File.Move(path, Path.Combine(f.Root, "original"));
        File.WriteAllText(path, "replacement");
    }

    private static DesktopSearchWindow Search(Fixture f, List<string> log)
    {
        f.Set("_desktopFileClipboard", new FakeClipboard());
        var search = new DesktopSearchWindow(f.Window, log.Add, runShellAction: (action, result, folder) =>
            log.Add($"{action}/{folder}/{result.Location}"));
        search.ResultsList.SelectedIndex = 1;
        return search;
    }

    private static void Run(Func<Task> command)
    {
        var previous = SynchronizationContext.Current;
        var dispatcher = Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try
        {
            var task = command();
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(10))
            {
                dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(1);
            }
            Assert.IsTrue(task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
