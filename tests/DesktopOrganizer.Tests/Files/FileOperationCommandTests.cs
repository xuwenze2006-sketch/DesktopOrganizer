using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FileOperationCommandTests
{
    private const string SourceName = "source.txt";
    private const string Renamed = "renamed.txt";

    [STATestMethod]
    public void RenameQueue_StoppedWorkerCancelsOnlyThePendingRename()
    {
        using var fixture = Prepare();
        fixture.Field<FileOperationService>("_fileOperationService").Dispose();
        fixture.RunFileCommand(() => Rename(fixture));

        AssertReleased(fixture);
        Assert.IsTrue(File.Exists(fixture.Source));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.Target, Renamed)));
        var entry = Journal(fixture).Entries.Single();
        Assert.AreEqual(FileOperationJournalState.Canceled, entry.State);
        Assert.IsNull(entry.StartedUtc);
        Assert.IsNotNull(entry.CompletedUtc);
        StringAssert.Contains(fixture.Window.StatusText.Text, "已取消重命名");
    }

    [STATestMethod]
    [DataRow(0)]
    [DataRow(1)]
    [DataRow(2)]
    public void RenameQueue_JournalFailureReportsWhetherTheNameActuallyChanged(int availableWrites)
    {
        using var fixture = Prepare();
        string journal = fixture.Field<string>("_fileOperationJournalPath");
        File.WriteAllText(journal, System.Text.Json.JsonSerializer.Serialize(new FileOperationJournalData
        {
            SaveGeneration = long.MaxValue - availableWrites
        }));
        Invoke(fixture, "InitializeFileOperationJournal");
        var layout = fixture.Field<AppLayoutData>("_appLayout");
        layout.ItemTags[SourceName] = ["重要"];
        fixture.RunFileCommand(() => Rename(fixture));

        AssertReleased(fixture);
        Assert.IsTrue(fixture.Field<bool>("_fileOperationJournalProtected"));
        bool renamed = availableWrites == 2;
        Assert.AreEqual(renamed, File.Exists(Path.Combine(fixture.Target, Renamed)));
        Assert.AreEqual(!renamed, File.Exists(fixture.Source));
        var entries = Journal(fixture).Entries;
        Assert.AreEqual(availableWrites == 0 ? 0 : 1, entries.Count);
        if (availableWrites != 0)
            Assert.AreEqual(renamed ? FileOperationJournalState.Running : FileOperationJournalState.Queued, entries.Single().State);
        Assert.Contains("重要", layout.ItemTags[renamed ? Renamed : SourceName]);
        StringAssert.Contains(fixture.Window.StatusText.Text, renamed ? "已重命名" : "未执行重命名");
        StringAssert.Contains(fixture.Window.StatusText.Text, "账本");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RenameQueue_WaitsForTheWorkerAndReleasesAllPathsAfterConflict(bool replaceSource)
    {
        using var fixture = Prepare();
        string destination = Path.Combine(fixture.Target, Renamed);
        using var hold = new ManualResetEventSlim();
        var barrier = BlockWorker(fixture, hold);
        bool waited = false, reserved = false, disabled = false;
        fixture.RunFileCommand(() =>
        {
            try
            {
                var work = Rename(fixture);
                waited = !work.IsCompleted;
                reserved = fixture.Field<HashSet<string>>("_pendingFileOperationPaths")
                    .SetEquals([fixture.Target, fixture.Source, destination]);
                disabled = !Icon(fixture, SourceName).IsHitTestVisible;
                if (replaceSource) File.Move(fixture.Source, fixture.Source + ".original");
                File.WriteAllText(replaceSource ? fixture.Source : destination, "新文件");
                return work;
            }
            finally { hold.Set(); }
        });

        Assert.IsTrue(barrier.IsCompletedSuccessfully);
        Assert.IsTrue(waited && reserved);
        Assert.IsTrue(disabled, "无需其他刷新，排队期间图标应立即停止响应。");
        AssertReleased(fixture);
        Assert.AreEqual("新文件", File.ReadAllText(replaceSource ? fixture.Source : destination));
        Assert.AreEqual("clipboard test", File.ReadAllText(replaceSource ? fixture.Source + ".original" : fixture.Source));
        Assert.AreEqual(FileOperationJournalState.Failed, Journal(fixture).Entries.Single().State);
        StringAssert.Contains(fixture.Window.StatusText.Text, "重命名未完成");
    }

    [STATestMethod]
    [DataRow("error")]
    [DataRow("cancel")]
    [DataRow("shell-cancel")]
    [DataRow("success")]
    public void PasteQueue_RefreshesPartialResultsAndRetainsFeedbackWithoutJournal(string outcome)
    {
        using var fixture = Prepare();
        fixture.Set("_fileOperationJournalProtected", true);
        fixture.Clipboard.Sources = [fixture.Source];
        int calls = 0;
        fixture.Clipboard.DuringPaste = () =>
        {
            calls++;
            File.WriteAllText(Path.Combine(fixture.Target, "partial.txt"), "partial result");
            if (outcome == "cancel") throw new OperationCanceledException();
            if (outcome == "shell-cancel") throw new System.Runtime.InteropServices.COMException(
                "用户取消", unchecked((int)0x800704C7));
            if (outcome == "error") throw new IOException("模拟中断");
        };
        fixture.Paste();

        Assert.AreEqual(1, calls);
        AssertReleased(fixture);
        Assert.IsTrue(fixture.Items.ContainsKey("partial.txt"), "Shell 返回后必须核对已发生的变化。");
        string message = fixture.Window.StatusText.Text;
        StringAssert.Contains(message, outcome switch
        {
            "error" => "粘贴未完成：模拟中断",
            "success" => "已交由 Windows 处理粘贴",
            _ => "已取消粘贴"
        });
        if (outcome != "success") StringAssert.Contains(message, "核对");
        AssertPasteHasNoJournal(fixture);
    }

    [STATestMethod]
    public void PasteQueue_StoppedWorkerReleasesBeforeReportingCancellation()
    {
        using var fixture = Prepare();
        fixture.Field<FileOperationService>("_fileOperationService").Dispose();
        fixture.Paste();
        Assert.IsNull(fixture.Clipboard.PastedTo);
        AssertReleased(fixture);
        StringAssert.Contains(fixture.Window.StatusText.Text, "已取消粘贴");
        AssertPasteHasNoJournal(fixture);
    }

    [STATestMethod]
    public void PasteQueue_ReservesDistinctPathsUntilCompletionAndBlocksReentry()
    {
        using var fixture = Prepare();
        fixture.Clipboard.Sources = [fixture.Source, fixture.Source];
        int calls = 0;
        bool busy = false, reserved = false;
        fixture.Clipboard.DuringPaste = () =>
        {
            if (++calls != 1) return;
            fixture.Window.Dispatcher.Invoke(() =>
            {
                busy = !Icon(fixture, SourceName).IsHitTestVisible && !Icon(fixture, "folder").IsHitTestVisible;
                fixture.Paste();
                reserved = fixture.Field<int>("_fileOperationCount") == 1 &&
                    fixture.Field<HashSet<string>>("_pendingFileOperationPaths").SetEquals([fixture.Source, fixture.Folder]);
            });
        };
        fixture.Paste(fixture.Folder);
        Assert.AreEqual(1, calls);
        Assert.IsTrue(reserved);
        Assert.IsTrue(busy, "源和目标都应在进入 Shell 之前停止响应。");
        AssertReleased(fixture);
        AssertPasteHasNoJournal(fixture);
    }

    [STATestMethod]
    public void PasteQueue_ExistingReservationStaysOwnedByOriginalTask()
    {
        using var fixture = Prepare();
        var paths = fixture.Field<HashSet<string>>("_pendingFileOperationPaths");
        paths.Add(fixture.Source);
        fixture.Paste();
        Assert.IsNull(fixture.Clipboard.PastedTo);
        Assert.IsTrue(paths.SetEquals([fixture.Source]));
        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
        StringAssert.Contains(fixture.Window.StatusText.Text, "操作中");
        AssertPasteHasNoJournal(fixture);
    }

    private static void AssertPasteHasNoJournal(Fixture fixture)
    {
        Assert.IsFalse(File.Exists(fixture.Field<string>("_fileOperationJournalPath")));
        Assert.IsEmpty(fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries);
        Assert.IsFalse(fixture.Window.StatusText.Text.Contains("操作中心", StringComparison.Ordinal));
    }

    [STATestMethod]
    [DataRow("scanned-path")]
    [DataRow("outside-desktop")]
    [DataRow("during-dialog")]
    public void RenameTarget_RejectsStaleScanOrDesktopBeforeQueuing(string change)
    {
        using var fixture = Prepare();
        if (change == "scanned-path")
            fixture.Field<AppLayoutData>("_appLayout").ItemIdentities[SourceName].LastKnownPath =
                Path.Combine(fixture.Folder, SourceName);
        if (change == "outside-desktop")
        {
            var paths = fixture.Field<DesktopPathSnapshot>("_desktopPaths");
            fixture.Set("_desktopPaths", paths with { UserDesktop = paths.UserDesktop with { Path = fixture.Folder } });
        }
        int prompts = 0;
        fixture.RunFileCommand(() => fixture.Window.RenameDesktopItemAsync(SourceName, fixture.Source, dialog =>
        {
            prompts++;
            if (change == "during-dialog") ChangeDesktopRevision(fixture);
            dialog.InputBox.Text = Renamed;
            return dialog.TryAcceptInput();
        }));
        Assert.AreEqual(change == "during-dialog" ? 1 : 0, prompts);
        Assert.IsTrue(File.Exists(fixture.Source));
        Assert.IsFalse(File.Exists(fixture.Field<string>("_fileOperationJournalPath")));
        StringAssert.Contains(fixture.Window.StatusText.Text, "刷新");
        AssertReleased(fixture);
    }

    [STATestMethod]
    [DataRow("rename")]
    [DataRow("desktop")]
    [DataRow("folder")]
    public void FileTarget_DesktopChangedAndReturnedDuringQueueDoesNotRun(string action)
    {
        using var fixture = Prepare();
        fixture.Clipboard.Sources = [fixture.Source];
        using var hold = new ManualResetEventSlim();
        var barrier = BlockWorker(fixture, hold);
        fixture.RunFileCommand(() =>
        {
            try
            {
                Task task = action == "rename" ? Rename(fixture) :
                    fixture.Window.PasteDesktopFilesAsync(action == "folder" ? fixture.Folder : null);
                ChangeDesktopRevision(fixture);
                return task;
            }
            finally { hold.Set(); }
        });
        Assert.IsTrue(barrier.IsCompletedSuccessfully);
        Assert.IsTrue(File.Exists(fixture.Source));
        Assert.IsNull(fixture.Clipboard.PastedTo);
        AssertReleased(fixture);
        if (action == "rename")
        {
            var entry = Journal(fixture).Entries.Single();
            Assert.AreEqual(FileOperationJournalState.Canceled, entry.State);
            Assert.AreEqual("desktop_changed", entry.ErrorCode);
        }
        else AssertPasteHasNoJournal(fixture);
        StringAssert.Contains(fixture.Window.StatusText.Text, "刷新");
    }

    [STATestMethod]
    [DataRow("sequence")]
    [DataRow("location")]
    [DataRow("unchanged")]
    public void PasteShortcut_UsesTheClipboardAndDesktopFromTheKeyPress(string change)
    {
        using var fixture = Prepare();
        fixture.Set("_isSafeModeActive", false);
        fixture.RunFileCommand(async () =>
        {
            Assert.IsTrue((bool)Invoke(fixture, "DesktopKeyboardCommandReceived",
                NativeMethods.DesktopKeyboardCommand.PasteFiles)!);
            if (change == "sequence") fixture.Clipboard.Sequence++;
            if (change == "location") ChangeDesktopRevision(fixture);
            await fixture.Window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Background);
            while (fixture.Field<int>("_fileOperationCount") != 0) await Task.Delay(10);
        });
        Assert.AreEqual(change == "unchanged" ? fixture.Target : null, fixture.Clipboard.PastedTo);
        if (change != "unchanged") StringAssert.Contains(fixture.Window.StatusText.Text, "变化");
        AssertReleased(fixture);
        AssertPasteHasNoJournal(fixture);
    }

    private static void ChangeDesktopRevision(Fixture fixture)
    {
        var resolver = fixture.Field<DesktopPathResolver>("_desktopPathResolver");
        string common = resolver.Current.CommonDesktop.Path!;
        Directory.Move(common, common + ".old");
        try { resolver.Refresh(); }
        finally { Directory.Move(common + ".old", common); }
        resolver.Refresh();
    }

    [STATestMethod]
    [DataRow("source")]
    [DataRow("target")]
    [DataRow("clipboard")]
    [DataRow("unrelated")]
    public void PasteTarget_RechecksSourceFolderAndClipboardBeforeCallingShell(string change)
    {
        using var fixture = Prepare();
        string other = Path.Combine(Path.GetDirectoryName(fixture.Target)!, "external.txt");
        File.WriteAllText(other, "original");
        fixture.Clipboard.Sources = [fixture.Source, other, fixture.Source];
        using var hold = new ManualResetEventSlim();
        var barrier = BlockWorker(fixture, hold);
        fixture.RunFileCommand(() =>
        {
            try
            {
                Task task = fixture.Window.PasteDesktopFilesAsync(fixture.Folder);
                if (change == "source")
                {
                    File.Move(other, other + ".old");
                    File.WriteAllText(other, "replaced");
                }
                if (change == "target") ReplaceFolder(fixture);
                if (change == "clipboard") fixture.Clipboard.Sequence++;
                if (change == "unrelated") File.WriteAllText(other + ".other", "unrelated");
                return task;
            }
            finally { hold.Set(); }
        });

        Assert.IsTrue(barrier.IsCompletedSuccessfully);
        Assert.AreEqual(change == "unrelated" ? fixture.Folder : null, fixture.Clipboard.PastedTo);
        if (change != "unrelated")
        {
            string reason = change switch { "source" => "源项目", "target" => "目标文件夹", _ => "剪贴板" };
            StringAssert.Contains(fixture.Window.StatusText.Text, reason + "已变化");
        }
        AssertReleased(fixture);
        AssertPasteHasNoJournal(fixture);
    }

    [STATestMethod]
    public void PasteTarget_ClipboardChangedDuringReadDoesNotReservePaths()
    {
        using var fixture = Prepare();
        fixture.Clipboard.DuringRead = () => fixture.Clipboard.Sequence++;
        fixture.RunFileCommand(() =>
        {
            Task task = fixture.Window.PasteDesktopFilesAsync();
            Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
            return task;
        });
        Assert.IsNull(fixture.Clipboard.PastedTo);
        StringAssert.Contains(fixture.Window.StatusText.Text, "剪贴板已变化");
        AssertReleased(fixture);
        AssertPasteHasNoJournal(fixture);
    }

    [STATestMethod]
    [DataRow("before-open")]
    [DataRow("after-open")]
    [DataRow("reopen")]
    public void PasteTarget_MenuStaysBoundToTheDisplayedFolder(string change)
    {
        using var fixture = Prepare();
        fixture.Clipboard.Sources = [fixture.Source];
        if (change == "before-open") Directory.Move(fixture.Folder, fixture.Folder + ".old");
        var menu = fixture.Window.CreateIconContextMenu(fixture.Folder, "folder", null);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        var paste = menu.Items.OfType<MenuItem>().Single(x => Equals(x.Tag, "paste-files"));
        Assert.AreEqual("粘贴到此文件夹", paste.Header);
        if (change == "before-open") Directory.CreateDirectory(fixture.Folder);
        else ReplaceFolder(fixture);
        fixture.Synchronize();
        if (change == "reopen") menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        fixture.RunFileCommand(async () =>
        {
            paste.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            while (fixture.Field<int>("_fileOperationCount") != 0) await Task.Delay(10);
        });
        Assert.AreEqual(change == "reopen" ? fixture.Folder : null, fixture.Clipboard.PastedTo);
        if (change != "reopen") StringAssert.Contains(fixture.Window.StatusText.Text, "目标文件夹已变化");
        AssertReleased(fixture);
        AssertPasteHasNoJournal(fixture);
    }

    private static void ReplaceFolder(Fixture fixture)
    {
        Directory.Move(fixture.Folder, fixture.Folder + ".old");
        Directory.CreateDirectory(fixture.Folder);
    }

    [STATestMethod]
    [DataRow("paste")]
    [DataRow("partial")]
    [DataRow("rename")]
    [DataRow("manual")]
    public void CommandFeedback_RefreshDoesNotOverwriteNextPasteFailure(string first)
    {
        using var fixture = Prepare();
        if (first == "partial")
            fixture.Clipboard.DuringPaste = () =>
            {
                File.WriteAllText(Path.Combine(fixture.Target, "partial.txt"), "partial");
                throw new OperationCanceledException();
            };

        fixture.RunFileCommand(async () =>
        {
            if (first == "manual") Invoke(fixture, "RefreshDesktop");
            else if (first == "rename") await Rename(fixture);
            else await fixture.Window.PasteDesktopFilesAsync();

            fixture.Clipboard.HasFiles = false;
            await fixture.Window.PasteDesktopFilesAsync();
            StringAssert.Contains(fixture.Window.StatusText.Text, "没有可粘贴的文件");
        });

        if (first == "partial") Assert.IsTrue(fixture.Items.ContainsKey("partial.txt"));
        if (first == "rename") Assert.IsTrue(fixture.Items.ContainsKey(Renamed));
        AssertReleased(fixture);
        StringAssert.Contains(fixture.Window.StatusText.Text, "没有可粘贴的文件");
    }

    [STATestMethod]
    public void CommandFeedback_ManualRefreshStillReportsSuccessWhenNoNewMessage()
    {
        using var fixture = Prepare();
        fixture.RunFileCommand(() =>
        {
            Invoke(fixture, "RefreshDesktop");
            return Task.CompletedTask;
        });
        AssertReleased(fixture);
        Assert.AreEqual("桌面项目已刷新", fixture.Window.StatusText.Text);
    }

    private static Fixture Prepare()
    {
        var fixture = new Fixture();
        fixture.Set("_isAttachedToDesktop", true);
        fixture.Synchronize();
        fixture.Selected.Add(SourceName);
        fixture.Rebuild();
        return fixture;
    }

    private static Task Rename(Fixture fixture) =>
        fixture.Window.RenameDesktopItemAsync(SourceName, fixture.Source, dialog =>
        {
            dialog.InputBox.Text = Renamed;
            return dialog.TryAcceptInput();
        });

    private static Task BlockWorker(Fixture fixture, ManualResetEventSlim hold) =>
        fixture.Field<FileOperationService>("_fileOperationService").Enqueue(token =>
            hold.Wait(TimeSpan.FromSeconds(5), token) ? 0 : throw new TimeoutException());

    private static object? Invoke(Fixture fixture, string method, params object?[] args) =>
        typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(fixture.Window, args);

    private static FileOperationJournalData Journal(Fixture fixture) =>
        new FileOperationJournalStore(fixture.Field<string>("_fileOperationJournalPath")).Load().Journal!;

    private static FrameworkElement Icon(Fixture fixture, string name) =>
        fixture.Field<Dictionary<string, FrameworkElement>>("_allIconVisuals")[name];

    private static void AssertReleased(Fixture fixture)
    {
        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        foreach (string name in fixture.Items.Keys)
            Assert.IsTrue(Icon(fixture, name).IsHitTestVisible, name);
    }
}
