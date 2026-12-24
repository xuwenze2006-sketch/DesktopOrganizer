using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalNavigationTests
{
    [STATestMethod]
    [DataRow("breadcrumb")]
    [DataRow("back")]
    [DataRow("header-up")]
    [DataRow("header-collapse")]
    [DataRow("recreated-row")]
    public void RetiredPortalControls_CannotActOnCurrentCard(string control)
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        var oldRow = (ListBoxItem)fixture.List.SelectedItem;
        var menu = GroupContextMenuTests.MenuForRightClick(((Grid)oldRow.Content).Children[1]);
        var root = (MenuItem)fixture.Button("FolderPortalBreadcrumbButton").ContextMenu.Items[0];
        var back = fixture.Button("FolderPortalBackButton");
        var buttons = Fixture.Descendants(fixture.Visual).OfType<Button>().ToArray();
        var up = buttons.Single(b => Equals(b.Content, "↑"));
        var collapse = buttons.Single(b => Equals(b.Content, "▴"));

        if (control == "recreated-row")
        {
            fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
            fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
            Assert.AreNotSame(oldRow, fixture.List.SelectedItem);
            Assert.AreSame(oldRow.Tag, ((ListBoxItem)fixture.List.SelectedItem).Tag);
        }
        else fixture.Read("B");
        var current = fixture.Visual;
        var before = fixture.Portal.CurrentRelativePath;
        fixture.CompleteRead(() =>
        {
            switch (control)
            {
                case "breadcrumb": root.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); break;
                case "back": back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                case "header-up": up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                case "header-collapse": collapse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); break;
                case "recreated-row": ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); break;
            }
        });
        Assert.AreEqual(before, fixture.Portal.CurrentRelativePath);
        Assert.IsFalse(fixture.Portal.IsCollapsed);
        Assert.AreSame(current, fixture.Visual);
        Assert.IsEmpty(fixture.Copies);
    }

    [STATestMethod]
    public void BreadcrumbCommand_PendingNavigationCannotBeReplacedByAnOpenMenu()
    {
        using var fixture = new Fixture();
        fixture.Read(@"A\Nested");
        var root = (MenuItem)fixture.Button("FolderPortalBreadcrumbButton").ContextMenu.Items[0];

        fixture.Read("B", () =>
        {
            fixture.WaitForReadStarted();
            root.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        });

        Assert.AreEqual("B", fixture.Portal.CurrentRelativePath);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual(@"A\Nested", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    public void EntryCommand_ChangedRootFailsBeforeUsingAnExistingRow()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        string root = fixture.Root;
        string moved = root + "-moved";
        Directory.Move(root, moved);
        try
        {
            Directory.CreateDirectory(root);
            fixture.CompleteRead(() => fixture.ClickSelectedCommand(2));
            Assert.IsEmpty(fixture.Copies);
            StringAssert.Contains(fixture.Window.StatusText.Text, "入口根目录身份已改变");
        }
        finally
        {
            Directory.Delete(root);
            Directory.Move(moved, root);
        }
    }

    [STATestMethod]
    public void EntryCommand_VerifiedFolderOpensInsideTheSamePortal()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\Nested");
        fixture.CompleteRead(() => fixture.ClickSelectedCommand(0));
        Assert.AreEqual(@"A\Nested", fixture.Portal.CurrentRelativePath);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual(fixture.PathOf(@"A\Nested"), fixture.SelectedPath);
    }

    [STATestMethod]
    [DataRow("current")]
    [DataRow("refresh")]
    [DataRow("navigated")]
    [DataRow("collapsed")]
    [DataRow("workspace")]
    [DataRow("newer")]
    [DataRow("clipboard")]
    [DataRow("other-portal")]
    [DataRow("closing")]
    public void EntryCommand_SlowCheckCannotBlockUiOrOutliveItsView(string change)
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        int uiThread = Environment.CurrentManagedThreadId;
        int verificationThread = 0;
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        fixture.Set("_folderPortalService", new FolderPortalService(
            FileOperationIdentityGuard.TryCapture, Directory.Exists, null, File.GetAttributes, File.GetLastWriteTimeUtc,
            (string path, out string identity) =>
            {
                verificationThread = Environment.CurrentManagedThreadId;
                entered.Set();
                if (verificationThread != uiThread && !release.Wait(TimeSpan.FromSeconds(5)))
                    throw new TimeoutException("测试未放行核验。");
                return FileOperationIdentityGuard.TryCapture(path, out identity);
            }));

        var context = new HeldCompletion();
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(context);
            fixture.ClickSelectedCommand(2);
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.AreNotEqual(uiThread, verificationThread, "入口命令仍在界面线程上核验文件身份。");
            Assert.IsEmpty(fixture.Copies);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            release.Set();
        }

        // 旧核验已经完成，故意晚于用户的下一次操作提交。
        Action complete = context.WaitForPost();
        switch (change)
        {
            case "refresh": fixture.Read("A"); break;
            case "navigated": fixture.Read("B"); break;
            case "collapsed": fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal); break;
            case "workspace": fixture.Invoke("CancelAllPortalReads"); break;
            case "closing": fixture.Set("_isClosing", true); break;
            case "clipboard": fixture.Clipboard.Sequence++; break;
            case "other-portal":
                fixture.AddSecondPortal();
                fixture.Read("");
                fixture.Select(@"B\other.txt");
                fixture.CompleteRead(() => fixture.ClickSelectedCommand(2));
                break;
            case "newer":
                fixture.Select(@"A\two.txt");
                fixture.CompleteRead(() => fixture.ClickSelectedCommand(2));
                break;
        }
        fixture.Window.StatusText.Text = "new status";
        complete();
        string[] expected = change switch
        {
            "current" => [fixture.PathOf(@"A\one.txt")],
            "newer" => [fixture.PathOf(@"A\two.txt")],
            "other-portal" => [fixture.PathOf(@"B\other.txt")],
            _ => []
        };
        CollectionAssert.AreEqual(expected, fixture.Copies);
        if (change != "current") Assert.AreEqual("new status", fixture.Window.StatusText.Text);
    }

    [STATestMethod]
    [DataRow("back", true)]
    [DataRow("back", false)]
    [DataRow("collapsed", true)]
    [DataRow("collapsed", false)]
    public void VisitSelection_ChecksOriginalIdentityWhenRestoring(string mode, bool replaced)
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        string path = fixture.SelectedPath!;
        if (mode == "back") fixture.Read("B");
        else fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);

        if (replaced) File.Move(path, fixture.PathOf("original.txt"));
        File.WriteAllText(path, "modified");
        if (mode == "back") fixture.Click("FolderPortalBackButton");
        else
        {
            fixture.Read("A");
            fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        }
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(replaced ? null : path, fixture.SelectedPath);
    }

    [STATestMethod]
    public void CardCommand_ReplacedVisualCannotToggleOrResizeCurrentCard()
    {
        using var fixture = new Fixture();
        fixture.Field<AppLayoutData>("_appLayout").IsEditMode = true;
        fixture.Read("A");
        var old = fixture.Visual.ContextMenu.Items.OfType<MenuItem>().ToArray();
        var compact = (MenuItem)old.Single(item => Equals(item.Header, "入口尺寸")).Items[0];
        var collapse = old.Single(item => Equals(item.Header, "收起入口"));
        fixture.Read("B");
        var current = fixture.Visual;

        compact.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        collapse.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.AreSame(current, fixture.Visual);
        Assert.AreEqual(340, fixture.Portal.Width);
        Assert.IsFalse(fixture.Portal.IsCollapsed);
        Assert.AreEqual("B", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    public void EntryCommand_UnchangedMenuCopiesOnlyWhileCurrentAndVerified()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        var row = (ListBoxItem)fixture.List.SelectedItem;
        var menu = GroupContextMenuTests.MenuForRightClick(((Grid)row.Content).Children[1]);
        void Copy() => ((MenuItem)menu.Items[2]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        fixture.Read("A", () =>
        {
            Copy();
            Assert.IsEmpty(fixture.Copies);
        });
        fixture.CompleteRead(Copy);
        string path = fixture.PathOf(@"A\one.txt");
        CollectionAssert.AreEqual(new[] { path }, fixture.Copies);
        File.AppendAllText(path, "edited");
        fixture.Read("A");
        Assert.AreEqual(path, fixture.SelectedPath, "同一文件被编辑后仍可保持选择。");
        File.Move(path, fixture.PathOf("original.txt"));
        File.WriteAllText(path, "new");
        Copy();
        Assert.HasCount(1, fixture.Copies);
        StringAssert.Contains(fixture.Window.StatusText.Text, "刷新");
    }

    [STATestMethod]
    public void EntryCommand_SameNameAndTimestampReplacementDoesNotInheritSelectionOrRow()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        object row = fixture.List.SelectedItem;
        string path = fixture.SelectedPath!;
        DateTime time = File.GetLastWriteTimeUtc(path);
        File.Move(path, fixture.PathOf("original.txt"));
        File.WriteAllText(path, "new");
        File.SetLastWriteTimeUtc(path, time);
        Assert.AreEqual(time, File.GetLastWriteTimeUtc(path));

        fixture.Read("A");

        Assert.IsNull(fixture.SelectedPath, "同路径的新文件不得继承旧选择。");
        Assert.IsFalse(fixture.List.Items.Contains(row));
        fixture.Select(@"A\one.txt");
        Assert.AreNotSame(row, fixture.List.SelectedItem);
    }

    [STATestMethod]
    [DataRow("replaced")]
    [DataRow("stale")]
    [DataRow("navigated")]
    [DataRow("returned")]
    public void EntryCommand_OldDirectoryMenuCannotNavigateAfterTargetChanged(string change)
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\Nested");
        var row = (ListBoxItem)fixture.List.SelectedItem;
        var menu = GroupContextMenuTests.MenuForRightClick(((Grid)row.Content).Children[1]);
        var open = (MenuItem)menu.Items[0];
        switch (change)
        {
            case "replaced":
                Directory.Move(fixture.PathOf(@"A\Nested"), fixture.PathOf("original"));
                Directory.CreateDirectory(fixture.PathOf(@"A\Nested"));
                break;
            case "stale":
                fixture.FailRead = true;
                fixture.Read("A");
                fixture.FailRead = false;
                break;
            default:
                fixture.Read("B");
                if (change == "returned") fixture.Read("A");
                break;
        }
        string current = fixture.Portal.CurrentRelativePath;
        fixture.Window.StatusText.Text = "";
        fixture.CompleteRead(() => open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        Assert.AreEqual(current, fixture.Portal.CurrentRelativePath);
        StringAssert.Contains(fixture.Window.StatusText.Text, "刷新");
    }

    [STATestMethod]
    public void SameDirectoryRefresh_FiveHundredIdenticalRowsKeepTheirMenusAndSelection()
    {
        using var fixture = new Fixture();
        for (int i = 0; i < 500; i++) File.WriteAllText(fixture.PathOf($@"B\{i:000}.txt"), "");
        fixture.Read("B");
        fixture.Read("B");
        var list = fixture.List;
        list.SelectedIndex = 20;
        object[] rows = list.Items.Cast<object>().ToArray();
        Assert.HasCount(500, rows);
        ContextMenu menu = ((ListBoxItem)rows[20]).ContextMenu;
        long before = GC.GetAllocatedBytesForCurrentThread();
        fixture.Read("B");
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        int retained = rows.Zip(fixture.List.Items.Cast<object>()).Count(p => ReferenceEquals(p.First, p.Second));
        Console.WriteLine($"Portal500: retained={retained}, uiBytes={bytes}");
        Assert.AreEqual(500, retained);
        Assert.AreSame(list, fixture.List);
        Assert.AreSame(rows[20], list.SelectedItem);
        Assert.AreSame(menu, ((ListBoxItem)list.SelectedItem).ContextMenu);
        fixture.Invoke("EnsureFolderPortalVisuals");
        Assert.AreSame(list, fixture.List);
    }

    [STATestMethod]
    public void SameDirectoryRefresh_PreservesTopItemIndependentlyOfOffscreenSelection()
    {
        using var fixture = new Fixture();
        for (int i = 0; i < 60; i++) File.WriteAllText(fixture.PathOf($@"B\item{i:00}.txt"), "");
        fixture.Read("B");
        var list = fixture.List;
        using var source = new FocusCountdownUiTests.OffscreenSource(fixture.Window.IconCanvas);
        void Layout()
        {
            for (int pass = 0; pass < 2; pass++)
            {
                fixture.Visual.Measure(new Size(340, 280));
                fixture.Visual.Arrange(new Rect(0, 0, 340, 280));
                fixture.Visual.UpdateLayout();
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            }
        }
        list.SelectedIndex = 2;
        Layout();
        var scroll = Fixture.Descendants(list).OfType<ScrollViewer>().First();
        scroll.ScrollToVerticalOffset(24);
        Layout();
        Assert.AreEqual(24d, scroll.VerticalOffset, 0.01);
        object anchor = list.Items[24];
        fixture.Read("B");
        Layout();
        Assert.AreEqual(24d, scroll.VerticalOffset, 0.01);
        Assert.AreSame(anchor, list.Items[24]);
        File.WriteAllText(fixture.PathOf(@"B\000.txt"), "");
        fixture.Read("B");
        Layout();
        Assert.AreSame(list, fixture.List);
        Assert.AreSame(anchor, list.Items[(int)scroll.VerticalOffset]);
        Assert.AreEqual(fixture.PathOf(@"B\item02.txt"), fixture.SelectedPath);
        File.Delete(fixture.SelectedPath!);
        fixture.Read("B");
        Layout();
        Assert.IsNull(fixture.SelectedPath);
        Assert.AreSame(anchor, list.Items[(int)scroll.VerticalOffset]);
    }

    [STATestMethod]
    public void SameDirectoryRefresh_ReplacesChangedRowsAndKeepsLatestUserSelection()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        var list = fixture.List;
        var nested = list.Items[0];
        object before = list.Items[1];
        File.SetLastWriteTimeUtc(fixture.PathOf(@"A\one.txt"), DateTime.UtcNow.AddDays(-1));
        fixture.Read("A", () =>
        {
            Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
            fixture.Select(@"A\two.txt");
        });
        Assert.AreSame(list, fixture.List);
        Assert.AreSame(nested, list.Items[0]);
        Assert.AreNotSame(before, list.Items[1]);
        Assert.AreEqual(fixture.PathOf(@"A\two.txt"), fixture.SelectedPath);
        Assert.IsTrue(fixture.Button("FolderPortalBackButton").IsEnabled);
        fixture.FailRead = true;
        fixture.Read("A");
        Assert.AreSame(list, fixture.List);
        Assert.IsTrue(Fixture.Descendants(fixture.Visual).OfType<TextBlock>().Any(t => t.Text.Contains("已过期")));
        fixture.FailRead = false;
        fixture.Read("B");
        Assert.AreNotSame(list, fixture.List);
        Assert.IsNull(fixture.SelectedPath);
    }

    [STATestMethod]
    public void SameDirectoryRefresh_EmptyAndErrorDoNotLeavePlaceholdersInRealRows()
    {
        using var fixture = new Fixture();
        fixture.Read("B");
        var list = fixture.List;
        Assert.HasCount(1, list.Items);
        fixture.FailRead = true;
        fixture.Read("B");
        Assert.AreSame(list, fixture.List);
        Assert.AreEqual(0, list.Items.Count);
        fixture.FailRead = false;
        File.WriteAllText(fixture.PathOf(@"B\first.txt"), "");
        fixture.Read("B");
        Assert.HasCount(1, list.Items);
        fixture.Select(@"B\first.txt");
        File.Delete(fixture.SelectedPath!);
        fixture.Read("B");
        Assert.HasCount(1, list.Items);
        Assert.IsNull(((ListBoxItem)list.Items[0]).Tag);
        Assert.IsNull(list.SelectedItem);
    }

    [STATestMethod]
    public void BackAndForward_RestoreSelectionForEachSuccessfulVisit()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Select("A");
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf("A"), fixture.SelectedPath);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
        fixture.Click("FolderPortalForwardButton");
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf(@"A\one.txt"), fixture.SelectedPath);
    }

    [STATestMethod]
    public void RefreshAndFailedBranch_KeepForwardUntilNewVisitSucceeds()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Click("FolderPortalBackButton");
        fixture.Read("");
        Assert.IsTrue(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.FailRead = true;
        fixture.Read("B");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.IsTrue(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.FailRead = false;
        fixture.Read("B");
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    public void FailedBack_DoesNotMoveHistoryOrReplaceVisibleSelection()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\Nested");
        fixture.Read("");
        fixture.Select("B");
        fixture.FailRead = true;
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf("B"), fixture.SelectedPath);
        Assert.IsTrue(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.FailRead = false;
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual(fixture.PathOf(@"A\Nested"), fixture.SelectedPath);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BackWhileCollapsed_RestoresVisitSelectionAfterExpanding(bool collapseDuringRead)
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\two.txt");
        fixture.Read("");
        fixture.Select("B");
        if (!collapseDuringRead) fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        fixture.Click("FolderPortalBackButton", collapseDuringRead
            ? () => fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal) : null);
        fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        Assert.AreEqual(fixture.PathOf(@"A\two.txt"), fixture.SelectedPath);
        fixture.Select(@"A\one.txt");
        fixture.Read("A");
        Assert.AreEqual(fixture.PathOf(@"A\one.txt"), fixture.SelectedPath);
    }

    [STATestMethod]
    [DataRow("FailedHistory")]
    [DataRow("FailedAncestor")]
    [DataRow("HistoryCanceledByRefresh")]
    public void CollapsedNavigationNotCompleted_PreservesCurrentSelection(string scenario)
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        fixture.FailRead = scenario != "HistoryCanceledByRefresh";
        if (scenario == "FailedAncestor")
            fixture.CompleteRead(() => ((MenuItem)fixture.Button("FolderPortalBreadcrumbButton").ContextMenu.Items[0])
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        else
            fixture.Click("FolderPortalBackButton", scenario == "HistoryCanceledByRefresh" ? () =>
            {
                fixture.WaitForReadStarted();
                fixture.Invoke("QueueFolderPortalRead", fixture.Portal, "A", null);
            } : null);
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.IsTrue(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        Assert.AreEqual(fixture.PathOf(@"A\one.txt"), fixture.SelectedPath);
    }

    [STATestMethod]
    public void DeliberatelyClearedSelection_DoesNotReturnAfterCollapse()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Read("A");
        fixture.List.SelectedItem = null;
        fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        fixture.Invoke("ToggleFolderPortalCollapsed", fixture.Portal);
        Assert.IsNull(fixture.SelectedPath);
    }

    [STATestMethod]
    public void BackToDeletedSelection_DoesNotPickAnotherEntry()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Read("");
        File.Delete(fixture.PathOf(@"A\one.txt"));
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.IsNull(fixture.SelectedPath);
    }

    [STATestMethod]
    public void RefreshCancelsPendingBack_WithoutCommittingHistoryOrTargetSelection()
    {
        using var fixture = new Fixture();
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Read("");
        fixture.Select("B");
        fixture.Click("FolderPortalBackButton", () =>
        {
            fixture.WaitForReadStarted();
            Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
            fixture.Invoke("QueueFolderPortalRead", fixture.Portal, "", null);
        });
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf("B"), fixture.SelectedPath);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LateRead_AfterNewSuccessCannotReplaceListSelectionOrHistory(bool failOld)
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Select("B");
        fixture.FailRead = failOld;
        Action finishA = fixture.HoldCompletion("A");
        fixture.FailRead = false;
        fixture.Read("B");
        ListBox current = fixture.List;

        finishA();

        Assert.AreSame(current, fixture.List);
        Assert.AreEqual("B", fixture.Portal.CurrentRelativePath);
        Assert.IsTrue(fixture.Button("FolderPortalBackButton").IsEnabled);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf("B"), fixture.SelectedPath);
        fixture.Click("FolderPortalForwardButton");
        Assert.AreEqual("B", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    public void OldCompletion_CannotFinishANewerRequestOrChangeItsSelection()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        Action old = fixture.HoldCompletion("");
        Action current = fixture.HoldCompletion("A");
        fixture.Select(@"A\two.txt");

        old();
        Assert.IsTrue(fixture.IsLoading);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        current();

        Assert.IsFalse(fixture.IsLoading);
        Assert.AreEqual(fixture.PathOf(@"A\two.txt"), fixture.SelectedPath);
        Assert.IsTrue(fixture.Button("FolderPortalBackButton").IsEnabled);
    }

    [STATestMethod]
    [DataRow("workspace")]
    [DataRow("lifetime")]
    [DataRow("root")]
    public void CompletedRead_InvalidatedBeforeUiCallbackCannotCommit(string invalidate)
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Select("B");
        Action finish = fixture.HoldCompletion("A");
        if (invalidate == "workspace")
        {
            fixture.Invoke("CancelAllPortalReads");
            fixture.Read("");
        }
        else if (invalidate == "lifetime")
            fixture.Field<CancellationTokenSource>("_lifetimeCts").Cancel();
        else
            fixture.Portal.RootIdentity = "replacement";
        ListBox visible = fixture.List;

        finish();

        Assert.IsFalse(fixture.IsLoading);
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreSame(visible, fixture.List);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
    }

    [STATestMethod]
    public void SelectionChangedDuringBack_IsRememberedForForward()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Select(@"A\one.txt");
        fixture.Click("FolderPortalBackButton", () => fixture.Select(@"A\two.txt"));
        fixture.Click("FolderPortalForwardButton");
        Assert.AreEqual(fixture.PathOf(@"A\two.txt"), fixture.SelectedPath);
    }

    [STATestMethod]
    public void PortalCardAndEntryRows_OpenTheirOwnFluentMenusAndKeepLayoutEditsOnTheCard()
    {
        using var fixture = new Fixture();
        var layout = fixture.Field<AppLayoutData>("_appLayout");
        layout.IsEditMode = false;
        fixture.Portal.Width = 340;
        fixture.Portal.Height = 280;
        fixture.Read("A");

        var reference = fixture.Window.RecycleBinWidget.ContextMenu;
        var cardMenu = fixture.Visual.ContextMenu;
        var card = (Border)fixture.Visual;
        Assert.AreSame(cardMenu, GroupContextMenuTests.MenuForRightClick(((Grid)card.Child).Children[0]));
        Assert.AreSame(reference.Style, cardMenu.Style);
        Assert.IsNotNull(cardMenu.Style);
        var theme = reference.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);
        Assert.IsTrue(cardMenu.Resources.MergedDictionaries.Contains(theme));
        var commands = cardMenu.Items.OfType<MenuItem>().ToArray();
        foreach (var item in commands) Assert.IsInstanceOfType<TextBlock>(item.Icon);
        CollectionAssert.AreEquivalent(new[] { "重命名入口标题…", "入口尺寸", "移除入口…" },
            commands.Where(item => !item.IsEnabled).Select(item => (string)item.Header).ToArray());
        Assert.IsTrue(commands.Any(item => Equals(item.Header, "收起入口")));
        Assert.AreEqual("标准 340 × 280", CheckedSize(cardMenu));

        foreach (var row in fixture.List.Items.Cast<ListBoxItem>())
        {
            var rowMenu = GroupContextMenuTests.MenuForRightClick(((Grid)row.Content).Children[1]);
            Assert.AreSame(row.ContextMenu, rowMenu);
            Assert.AreNotSame(cardMenu, rowMenu);
            Assert.AreSame(reference.Style, rowMenu.Style);
            CollectionAssert.AreEqual(new[] { "打开", "在资源管理器中显示", "复制路径" },
                rowMenu.Items.Cast<MenuItem>().Select(item => (string)item.Header).ToArray());
        }

        layout.IsEditMode = true;
        fixture.Portal.IsCollapsed = true;
        fixture.Portal.Width = 480;
        fixture.Portal.Height = 400;
        fixture.Invoke("EnsureFolderPortalVisuals");
        var rebuilt = fixture.Visual.ContextMenu;
        Assert.AreNotSame(cardMenu, rebuilt);
        Assert.IsTrue(rebuilt.Items.OfType<MenuItem>().All(item => item.IsEnabled));
        Assert.IsTrue(rebuilt.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "展开入口")));
        Assert.AreEqual("宽大 480 × 400", CheckedSize(rebuilt));

        static string CheckedSize(ContextMenu cardMenu)
        {
            var sizes = cardMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "入口尺寸"));
            var choices = sizes.Items.Cast<MenuItem>().ToArray();
            Assert.HasCount(3, choices);
            Assert.IsTrue(choices.All(choice => choice.IsCheckable && choice.Icon is null));
            return (string)choices.Single(choice => choice.IsChecked).Header;
        }
    }

    [STATestMethod]
    public void AncestorMenu_JumpsDirectlyAndSelectsBranchBeingLeft()
    {
        using var fixture = new Fixture();
        fixture.Read(@"A\Nested");
        ContextMenu breadcrumb = fixture.Button("FolderPortalBreadcrumbButton").ContextMenu;
        Assert.AreSame(fixture.Visual.ContextMenu.Style, breadcrumb.Style);
        MenuItem[] menu = breadcrumb.Items.Cast<MenuItem>().ToArray();
        Assert.IsTrue(menu.All(item => item.Icon is TextBlock));
        CollectionAssert.AreEqual(new[] { "", "A", @"A\Nested" }, menu.Select(item => (string)item.Tag).ToArray());
        Assert.IsFalse(menu[^1].IsEnabled);
        fixture.CompleteRead(() => menu[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf(@"A\Nested"), fixture.SelectedPath);
        fixture.CompleteRead(() => ((MenuItem)fixture.Button("FolderPortalBreadcrumbButton").ContextMenu.Items[0])
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)));
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(fixture.PathOf("A"), fixture.SelectedPath);
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
    }

    [STATestMethod]
    [DataRow("root")]
    [DataRow("instance")]
    public void ReadingReplacementBeforeVisualRebuild_StartsWithoutOldCacheOrHistory(string replacement)
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Select(@"A\two.txt");
        FolderPortalInfo portal = fixture.Portal;
        if (replacement == "root")
        {
            portal.RootPath = fixture.PathOf("B");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(portal.RootPath, out string id));
            portal.RootIdentity = id;
        }
        else
        {
            portal = FolderPortalLayoutPolicy.Clone(portal);
            fixture.Field<AppLayoutData>("_appLayout").FolderPortals = [portal];
        }
        portal.CurrentRelativePath = "";

        fixture.CompleteRead(() => fixture.Invoke("QueueFolderPortalRead", portal, "", null), () =>
        {
            Assert.IsTrue(fixture.IsLoading);
            Assert.IsEmpty(fixture.List.Items.Cast<object>(), "新入口正在读取时不能显示旧入口的内容。");
            Assert.IsNull(fixture.SelectedPath);
        });

        Assert.AreSame(portal, fixture.Visual.Tag);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
    }

    [STATestMethod]
    public void RootConfigurationReplacement_ClearsOldNavigationHistory()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Portal.RootPath = fixture.PathOf("B");
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(fixture.Portal.RootPath, out string identity));
        fixture.Portal.RootIdentity = identity;
        fixture.Portal.CurrentRelativePath = "";
        fixture.CompleteRead(() => fixture.Invoke("EnsureFolderPortalVisuals"));
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
    }

    [STATestMethod]
    [DataRow("刷新入口")]
    [DataRow("收起入口")]
    [DataRow("入口尺寸")]
    public void OldMenu_AfterWorkspaceSwitchDoesNotDisturbReplacementWithSameId(string command)
    {
        using var fixture = new Fixture();
        fixture.Set("_isSafeModeActive", false);
        fixture.Field<AppLayoutData>("_appLayout").IsEditMode = true;
        fixture.Read("");
        MenuItem oldItem = fixture.Visual.ContextMenu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, command));
        if (command == "入口尺寸") oldItem = oldItem.Items.Cast<MenuItem>().First();

        fixture.Invoke("CancelAllPortalReads");
        FolderPortalInfo replacement = FolderPortalLayoutPolicy.Clone(fixture.Portal);
        replacement.CurrentRelativePath = "A";
        fixture.Field<AppLayoutData>("_appLayout").FolderPortals = [replacement];
        fixture.CompleteRead(() => fixture.Invoke("EnsureFolderPortalVisuals"));
        var watcher = fixture.Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator");
        Assert.AreEqual(fixture.PathOf("A"), watcher.GetBoundPath(replacement.Id));
        ListBox currentList = fixture.List;
        fixture.Select(@"A\two.txt");

        oldItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

        Assert.AreEqual(fixture.PathOf("A"), watcher.GetBoundPath(replacement.Id));
        Assert.IsFalse(fixture.Portal.IsCollapsed);
        Assert.AreEqual(replacement.Width, fixture.Portal.Width);
        Assert.AreSame(currentList, fixture.List);
        Assert.AreEqual(fixture.PathOf(@"A\two.txt"), fixture.SelectedPath);
    }

    [STATestMethod]
    public void WorkspaceRuntimeReset_DropsHistoryEvenWhenPortalConfigurationIsReused()
    {
        using var fixture = new Fixture();
        fixture.Read("");
        fixture.Read("A");
        fixture.Invoke("CancelAllPortalReads");
        fixture.CompleteRead(() => fixture.Invoke("EnsureFolderPortalVisuals"));
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
    }

    [STATestMethod]
    public void WatcherBindingFollowupAndRefresh_DoNotDuplicateVisitsOrClearForward()
    {
        using var fixture = new Fixture();
        fixture.Set("_isSafeModeActive", false);
        fixture.Read("");
        fixture.Read("A");
        fixture.Click("FolderPortalBackButton");
        Assert.AreEqual("", fixture.Portal.CurrentRelativePath);
        Assert.IsFalse(fixture.Button("FolderPortalBackButton").IsEnabled);
        Assert.IsTrue(fixture.Button("FolderPortalForwardButton").IsEnabled);
        fixture.Read("");
        fixture.Click("FolderPortalForwardButton");
        Assert.AreEqual("A", fixture.Portal.CurrentRelativePath);
        Assert.IsFalse(fixture.Button("FolderPortalForwardButton").IsEnabled);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void MinimumWidth_LongPathKeepsNavigationWithinCard(bool collapsed)
    {
        using var fixture = new Fixture();
        string relative = @"  long_parent_folder_with_underscores\long_child_folder_name";
        Directory.CreateDirectory(fixture.PathOf(relative));
        fixture.Portal.Width = 300;
        fixture.Portal.Height = 220;
        fixture.Portal.IsCollapsed = collapsed;
        fixture.Read(relative);
        fixture.Visual.Measure(new Size(300, 220));
        fixture.Visual.Arrange(new Rect(0, 0, 300, collapsed ? 112 : 220));
        fixture.Visual.UpdateLayout();
        foreach (string name in new[] { "FolderPortalBackButton", "FolderPortalForwardButton", "FolderPortalBreadcrumbButton" })
        {
            Button button = fixture.Button(name);
            Rect bounds = button.TransformToAncestor(fixture.Visual).TransformBounds(new Rect(button.RenderSize));
            Assert.IsTrue(bounds.Width >= 25 && bounds.Height >= 25);
            Assert.IsTrue(new Rect(fixture.Visual.RenderSize).Contains(bounds), $"{name}: {bounds}");
        }
    }

    [TestMethod]
    public void History_IsBoundedAndRevisitsUseVisitIdentity()
    {
        var history = new FolderPortalNavigationHistory();
        history.RecordSuccess("A");
        var selected = new PortalDirectoryEntry("one.txt", @"C:\Root\A\one.txt", false, false, DateTime.UnixEpoch, "one");
        history.RememberSelection("A", selected);
        history.RecordSuccess("B");
        history.RecordSuccess("A");
        var b = history.GetTarget(-1)!;
        history.RecordSuccess("B", b);
        var firstA = history.GetTarget(-1)!;
        Assert.AreSame(selected, firstA.SelectedEntry);
        history.RecordSuccess("A", firstA);
        Assert.IsNull(history.GetTarget(-1));
        Assert.AreSame(b, history.GetTarget(1));

        for (int i = 0; i < 60; i++) history.RecordSuccess($"Directory{i}");
        int backCount = 0;
        string? oldest = null;
        while (history.GetTarget(-1) is { } target)
        {
            oldest = target.RelativePath;
            history.RecordSuccess(target.RelativePath, target);
            backCount++;
        }
        Assert.AreEqual(FolderPortalNavigationHistory.MaximumVisits - 1, backCount);
        Assert.AreEqual("Directory10", oldest);
    }

    [TestMethod]
    public void Ancestors_PreserveDirectoryWhitespaceAndNormalizeSeparators()
    {
        CollectionAssert.AreEqual(new[] { "", "  A", @"  A\B_C" },
            MainWindow.GetFolderPortalAncestorPaths("  A/B_C").ToArray());
    }

    [TestMethod]
    [DataRow(Key.Left, ModifierKeys.Alt, false, -1)]
    [DataRow(Key.Right, ModifierKeys.Alt, false, 1)]
    [DataRow(Key.Left, ModifierKeys.Alt, true, 0)]
    [DataRow(Key.Left, ModifierKeys.None, false, 0)]
    [DataRow(Key.Right, ModifierKeys.Alt | ModifierKeys.Control, false, 0)]
    [DataRow(Key.Up, ModifierKeys.Alt, false, 0)]
    public void HistoryKeyboard_UsesExactShortcutAndIgnoresRepeat(Key key, ModifierKeys modifiers, bool repeat, int expected)
    {
        Assert.AreEqual(expected, MainWindow.GetFolderPortalHistoryDirectionFromKeyboard(
            MainWindow.ResolveFolderPortalKeyboardKey(Key.System, key), modifiers, repeat));
    }

    // 只截留一次已完成的后台读取。测试在原 STA 线程上决定何时执行 UI 回调。
    private sealed class HeldCompletion : SynchronizationContext
    {
        private readonly TaskCompletionSource<Action> _posted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object? state) =>
            _posted.SetResult(() => callback(state));

        public Action WaitForPost() => _posted.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private ManualResetEventSlim? _readGate;
        private readonly ManualResetEventSlim _readEntered = new(false);
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        public List<string> Copies { get; } = [];
        public DesktopFileClipboardTests.FakeClipboard Clipboard { get; } = new();
        public FolderPortalInfo Portal { get; private set; }
        public bool FailRead { get; set; }
        private FolderPortalRuntimeState? State =>
            Field<Dictionary<string, FolderPortalRuntimeState>>("_folderPortalRuntimeStates").GetValueOrDefault(Portal.Id);
        public bool IsLoading => State?.IsLoading == true;
        private bool IsChecking => State?.PendingCommand != null;
        public ListBox List => State!.CurrentList!;
        public string? SelectedPath => ((List.SelectedItem as FrameworkElement)?.Tag as PortalDirectoryEntry)?.FullPath;
        public FrameworkElement Visual => (FrameworkElement)Field<IDictionary>("_folderPortalVisuals")[Portal.Id]!;

        public Fixture()
        {
            Directory.CreateDirectory(PathOf(@"A\Nested"));
            Directory.CreateDirectory(PathOf("B"));
            File.WriteAllText(PathOf(@"A\one.txt"), "one");
            File.WriteAllText(PathOf(@"A\two.txt"), "two");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(Root, out string identity));
            Window = new MainWindow(false, backgroundLayoutWriter: _ => { },
                desktopFileClipboard: Clipboard, writeClipboardText: Copies.Add);
            Set("_layoutWriteProtected", true);
            Set("_isSafeModeActive", true);
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Portal = new FolderPortalInfo { Id = "navigation-test", RootPath = Root, RootIdentity = identity };
            Field<AppLayoutData>("_appLayout").FolderPortals.Add(Portal);
            Set("_folderPortalService", new FolderPortalService(
                FileOperationIdentityGuard.TryCapture, Directory.Exists, Enumerate, File.GetAttributes, File.GetLastWriteTimeUtc));
        }

        private IEnumerable<string> Enumerate(string directory)
        {
            if (_readGate is { } gate)
            {
                _readEntered.Set();
                if (!gate.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException("读取门未释放。");
            }
            if (FailRead) throw new IOException("isolated failure");
            return Directory.GetFileSystemEntries(directory);
        }

        public string PathOf(string relative) => Path.Combine(Root, relative);
        public void AddSecondPortal()
        {
            File.WriteAllText(PathOf(@"B\other.txt"), "");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(PathOf("B"), out string id));
            Portal = new FolderPortalInfo { RootPath = PathOf("B"), RootIdentity = id };
            Field<AppLayoutData>("_appLayout").FolderPortals.Add(Portal);
        }

        public void ClickSelectedCommand(int index)
        {
            var row = (ListBoxItem)List.SelectedItem;
            var menu = GroupContextMenuTests.MenuForRightClick(((Grid)row.Content).Children[1]);
            ((MenuItem)menu.Items[index]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        public void WaitForReadStarted() => Assert.IsTrue(_readEntered.Wait(TimeSpan.FromSeconds(5)));
        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        public void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public void Invoke(string name, params object?[] args) => typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);
        public void Read(string relative, Action? afterQueued = null) => CompleteRead(() => Invoke("QueueFolderPortalRead", Portal, relative, null), afterQueued);
        public void Click(string name, Action? afterQueued = null) => CompleteRead(() => Button(name).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)), afterQueued);
        public Button Button(string name)
        {
            Button? button = Descendants(Visual).OfType<Button>().FirstOrDefault(candidate => candidate.Name == name);
            Assert.IsNotNull(button, $"缺少可用的目录回访入口：{name}");
            return button;
        }

        public void Select(string relative) => List.SelectedItem = List.Items.Cast<FrameworkElement>()
            .First(item => (item.Tag as PortalDirectoryEntry)?.FullPath == PathOf(relative));

        public Action HoldCompletion(string relative)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            var context = new HeldCompletion();
            using var gate = new ManualResetEventSlim(false);
            _readGate = gate;
            _readEntered.Reset();
            try
            {
                SynchronizationContext.SetSynchronizationContext(context);
                Invoke("QueueFolderPortalRead", Portal, relative, null);
                WaitForReadStarted();
                gate.Set();
                return context.WaitForPost();
            }
            finally
            {
                gate.Set();
                _readGate = null;
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        public void CompleteRead(Action startRead, Action? afterQueued = null)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            _readGate = afterQueued == null ? null : new ManualResetEventSlim(false);
            _readEntered.Reset();
            try
            {
                startRead();
                try { afterQueued?.Invoke(); }
                finally
                {
                    _readGate?.Set();
                    PumpUntil(() => !IsChecking && !IsLoading);
                }
            }
            finally
            {
                _readGate?.Dispose();
                _readGate = null;
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        public static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            yield return root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (DependencyObject child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
        }

        private static void PumpUntil(Func<bool> completed)
        {
            if (completed()) return;
            var frame = new DispatcherFrame();
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (completed() || DateTime.UtcNow > deadline) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.IsTrue(completed(), "入口读取未结束。");
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            PumpUntil(() => !IsLoading);
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            _readEntered.Dispose();
            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            Assert.IsTrue(Path.GetFullPath(Root).StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(Root, recursive: true);
        }
    }
}
