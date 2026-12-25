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
