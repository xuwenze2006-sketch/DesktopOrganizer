using System.IO;
using System.Reflection;
using System.Windows;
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
