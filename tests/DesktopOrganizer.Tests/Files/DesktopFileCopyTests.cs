using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopFileCopyTests
{
    private const string Source = "source.txt";
    private const string Folder = "folder";

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("replacement")]
    [DataRow("new-scan")]
    [DataRow("desktop")]
    [DataRow("clipboard")]
    [DataRow("unchanged")]
    public void CopyShortcut_BindsToTheSelectionAtKeyPress(string change)
    {
        using var f = Prepare();
        f.RunFileCommand(async () =>
        {
            Assert.IsTrue(Press(f, NativeMethods.DesktopKeyboardCommand.CopyFiles));
            Change(f, change);
            await DrainInput(f);
        });
        AssertCopy(f, change == "unchanged");
    }

    [STATestMethod]
    [DataRow("selection", false)]
    [DataRow("replacement", true)]
    [DataRow("new-scan", false)]
    [DataRow("desktop", true)]
    [DataRow("missing-id", false)]
    [DataRow("scanned-path", true)]
    [DataRow("busy", false)]
    [DataRow("reopen", true)]
    [DataRow("reorder", false)]
    public void CopyMenu_OpenSelectionIncludesEveryItemAndRefreshesOnReopen(string change, bool grouped)
    {
        using var f = Prepare();
        f.Selected.Add(Folder);
        var menu = f.Window.CreateIconContextMenu(f.Folder, Folder, grouped ? new GroupInfo { Name = "组" } : null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var copy = menu.Items.OfType<MenuItem>().Single(x => Equals(x.Tag, "copy-files"));
        Assert.IsTrue(copy.IsEnabled);
        Change(f, change);
        if (change == "reopen") menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        AssertCopy(f, change is "reopen" or "reorder", multi: true);
    }

    [STATestMethod]
    public void CopyDirect_RejectsSameNameReplacementBeforeScan()
    {
        using var f = Prepare();
        Change(f, "replacement");
        f.Window.CopySelectedDesktopFiles();
        AssertCopy(f, false);
    }

    [STATestMethod]
    [DataRow("success")]
    [DataRow("failed")]
    [DataRow("new-copy")]
    [DataRow("empty")]
    [DataRow("external")]
    public void CopyChain_ImmediatePasteOnlyUsesTheMatchingSuccessfulCopy(string change)
    {
        using var f = Prepare();
        f.Clipboard.Sources = [f.Folder];
        f.Clipboard.HasFiles = change != "empty";
        f.RunFileCommand(async () =>
        {
            Assert.IsTrue(Press(f, NativeMethods.DesktopKeyboardCommand.CopyFiles));
            Assert.IsTrue(Press(f, NativeMethods.DesktopKeyboardCommand.PasteFiles));
            if (change == "failed") Change(f, "replacement");
            if (change == "external") f.Clipboard.Sequence++;
            if (change == "new-copy")
            {
                Change(f, "selection");
                Assert.IsTrue(Press(f, NativeMethods.DesktopKeyboardCommand.CopyFiles));
            }
            await DrainInput(f);
            while (f.Field<int>("_fileOperationCount") > 0) await Task.Delay(10);
        });
        bool pasted = change is "success" or "empty";
        Assert.AreEqual(pasted ? f.Target : null, f.Clipboard.PastedTo);
        if (pasted)
        {
            CollectionAssert.AreEqual(new[] { f.Source }, f.Clipboard.Sources);
            Assert.AreEqual(78u, f.Clipboard.ExpectedSequence);
        }
        if (change == "new-copy") CollectionAssert.AreEqual(new[] { f.Folder }, f.Clipboard.Copied!);
        if (change == "failed") StringAssert.Contains(f.Window.StatusText.Text, "复制失败");
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("outside")]
    [DataRow("edited")]
    [DataRow("different-list")]
    [DataRow("failed-copy")]
    public void CopyChain_SameClipboardChecksOriginalIdentityUntilNewClipboard(string change)
    {
        using var f = Prepare();
        f.Selected.Add(Folder);
        Assert.IsTrue(f.Window.CopySelectedDesktopFiles());
        AssertCopy(f, true, multi: true);
        if (change == "edited") File.WriteAllText(f.Source, "same file");
        else Change(f, "replacement");
        if (change == "outside") f.Clipboard.Sequence++;
        if (change == "different-list") f.Clipboard.Sources = [f.Folder];
        if (change == "failed-copy") f.Window.CopySelectedDesktopFiles();
        f.Paste();
        bool expected = change is "outside" or "edited";
        Assert.AreEqual(expected ? f.Target : null, f.Clipboard.PastedTo);
        if (!expected) StringAssert.Contains(f.Window.StatusText.Text, "重新复制");
        Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
    }

    [STATestMethod]
    [DataRow("shortcut")]
    [DataRow("menu")]
    [DataRow("external")]
    [DataRow("recopy")]
    public void CopyFailure_StaleClipboardNeedsOneExplicitRetryUnlessReplaced(string action)
    {
        using var f = Prepare();
        f.Clipboard.Sources = [f.Folder];
        var menu = f.Window.CreateIconContextMenu(f.Source, Source, null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var copy = menu.Items.OfType<MenuItem>().Single(x => Equals(x.Tag, "copy-files"));
        Change(f, "replacement");
        if (action == "menu") copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        else f.RunFileCommand(async () =>
        {
            Assert.IsTrue(Press(f, NativeMethods.DesktopKeyboardCommand.CopyFiles));
            await DrainInput(f);
        });
        AssertCopy(f, false);
        if (action == "external") f.Clipboard.Sequence++;
        if (action == "recopy")
        {
            Change(f, "selection");
            f.Window.CopySelectedDesktopFiles();
        }
        int calls = 0;
        f.Clipboard.DuringPaste = () => calls++;
        f.Paste();
        if (action is "shortcut" or "menu")
        {
            Assert.AreEqual(0, calls);
            Assert.IsNull(f.Clipboard.PastedTo);
            StringAssert.Contains(f.Window.StatusText.Text, "旧内容");
            Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
            f.Paste();
        }
        Assert.AreEqual(1, calls);
        Assert.AreEqual(f.Target, f.Clipboard.PastedTo);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void CopyMenu_DelayedClickBelongsOnlyToTheLatestMenu(bool openAnother)
    {
        using var f = Prepare();
        f.Selected.Add(Folder);
        var menu = f.Window.CreateIconContextMenu(f.Source, Source, null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var copy = menu.Items.OfType<MenuItem>().Single(x => Equals(x.Tag, "copy-files"));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        if (openAnother)
        {
            var newer = f.Window.CreateIconContextMenu(f.Folder, Folder, null);
            newer.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        }
        copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        if (openAnother) CollectionAssert.AreEqual(new[] { "previous" }, f.Clipboard.Copied!);
        else AssertCopy(f, true, multi: true);
    }

    private static Fixture Prepare()
    {
        var f = new Fixture();
        f.Synchronize();
        f.Set("_isSafeModeActive", false);
        f.Selected.Add(Source);
        f.Clipboard.Copied = ["previous"];
        return f;
    }

    private static void Change(Fixture f, string change)
    {
        var identity = f.Field<AppLayoutData>("_appLayout").ItemIdentities[Source];
        switch (change)
        {
            case "selection":
                f.Selected.Clear();
                f.Selected.Add(Folder);
                break;
            case "replacement":
            case "new-scan":
            case "reopen":
                File.Move(f.Source, f.Source + ".original");
                File.WriteAllText(f.Source, "new");
                if (change != "replacement")
                {
                    Assert.IsTrue(NativeMethods.TryGetFileIdentity(f.Source, out var fileId));
                    identity.FileId = fileId;
                }
                break;
            case "busy":
                f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Source);
                break;
            case "desktop":
                var resolver = f.Field<DesktopPathResolver>("_desktopPathResolver");
                string common = resolver.Current.CommonDesktop.Path!;
                Directory.Move(common, common + ".old");
                try { resolver.Refresh(); }
                finally { Directory.Move(common + ".old", common); }
                f.Set("_desktopPaths", resolver.Refresh());
                break;
            case "clipboard":
                f.Clipboard.Sequence++;
                break;
            case "missing-id":
                identity.FileId = null;
                break;
            case "scanned-path":
                identity.LastKnownPath = f.Folder;
                break;
            case "reorder":
                f.Selected.Clear();
                f.Selected.UnionWith([Folder, Source]);
                break;
        }
    }

    private static bool Press(Fixture f, NativeMethods.DesktopKeyboardCommand command) =>
        (bool)typeof(MainWindow).GetMethod("DesktopKeyboardCommandReceived",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [command])!;

    private static Task DrainInput(Fixture f) =>
        f.Window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background).Task;

    private static void AssertCopy(Fixture f, bool success, bool multi = false)
    {
        string[] expected = !success ? ["previous"] : multi ? [f.Source, f.Folder] : [f.Source];
        CollectionAssert.AreEquivalent(expected, f.Clipboard.Copied!);
        StringAssert.Contains(f.Window.StatusText.Text, success ? "已复制" : "复制");
        Assert.AreEqual(0, f.Field<int>("_fileOperationCount"));
    }
}
