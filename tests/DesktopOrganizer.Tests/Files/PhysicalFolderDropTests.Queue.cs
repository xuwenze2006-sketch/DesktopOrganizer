using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Queue_RejectsReplacementBeforeMoveConfirmation(bool replaceSource)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        fixture.DetachGroupedSource();
        string path = replaceSource ? fixture.SourcePath : fixture.TargetPath;
        if (replaceSource)
        {
            File.Move(path, path + ".original");
            File.WriteAllText(path, "replacement");
        }
        else
        {
            Directory.Move(path, path + ".original");
            Directory.CreateDirectory(path);
        }
        int prompts = 0;
        fixture.Complete((_, _, _, _, _) =>
        {
            prompts++;
            return MessageBoxResult.Cancel;
        });

        Assert.AreEqual(0, prompts);
        StringAssert.Contains(fixture.Window.StatusText.Text, "刷新");
        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
        Assert.IsFalse(File.Exists(fixture.JournalPath));
        Assert.AreEqual(replaceSource ? "replacement" : "source content", File.ReadAllText(fixture.SourcePath));
    }

    [STATestMethod]
    public void Queue_CanceledWorkerEndsPersistedMoveWithoutTouchingFiles()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Field<FileOperationService>("_fileOperationService").Dispose();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();

        var entry = new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries.Single();
        Assert.AreEqual(FileOperationJournalState.Canceled, entry.State);
        StringAssert.Contains(fixture.Window.StatusText.Text, "已取消");
        Assert.IsNull(entry.StartedUtc);
        Assert.IsNotNull(entry.CompletedUtc);
        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        fixture.AssertSourceAndCollisionUnchanged(false);
    }

    [STATestMethod]
    public void Queue_MovingItemReservesFinalNameUntilCompletion()
    {
        using var fixture = new CompletionFixture();
        fixture.SeedCollision(true);
        fixture.PrepareFreeDragWithNeighborPreview();
        using var release = new ManualResetEventSlim();
        var barrier = fixture.Field<FileOperationService>("_fileOperationService")
            .Enqueue<int>(token => { release.Wait(token); return 0; });
        string destination = Path.Combine(fixture.TargetPath, "source (2).txt");
        try
        {
            fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
            Assert.IsTrue((bool)fixture.Invoke("IsFileOperationPending", destination)!);
            Assert.AreEqual(1, fixture.Field<int>("_fileOperationCount"));
            var entry = new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries.Single();
            Assert.AreEqual(FileOperationJournalState.Queued, entry.State);
            Assert.AreEqual(destination, entry.DestinationPath);
            bool rebuilt = false;
            fixture.Window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
                (Action)(() => rebuilt = true));
            fixture.PumpUntil(() => rebuilt);
            StringAssert.Contains(fixture.Window.StatusText.Text, "已排队");
            StringAssert.Contains(fixture.Window.StatusText.Text, "target");
        }
        finally
        {
            release.Set();
            fixture.PumpUntil(() => barrier.IsCompleted);
            fixture.WaitForOperationsAndRefresh();
        }
        Assert.AreEqual("source content", File.ReadAllText(destination));
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Queue_RejectsStaleSelectionForSingleAndBatchRecycle(bool sameNameReplacement)
    {
        using var fixture = new CompletionFixture();
        fixture.Synchronize();
        string original = fixture.SourcePath + ".original";
        File.Move(fixture.SourcePath, original);
        File.WriteAllText(fixture.SourcePath, "new contents");
        string requestPath = sameNameReplacement ? fixture.SourcePath : original;
        Assert.IsFalse((bool)fixture.Invoke("TryCaptureDisplayedItem", CompletionFixture.SourceName,
            requestPath, string.Empty)!);
        Assert.AreEqual("source content", File.ReadAllText(original));
        Assert.AreEqual("new contents", File.ReadAllText(fixture.SourcePath));
        Assert.IsFalse(File.Exists(fixture.JournalPath));
    }

    [STATestMethod]
    public void Queue_MissingScannedIdentityDoesNotAuthorizeTheFileNowAtThatPath()
    {
        using var fixture = new CompletionFixture();
        fixture.Synchronize();
        Assert.IsTrue(fixture.Layout.ItemIdentities.Remove(CompletionFixture.SourceName));
        Assert.IsFalse((bool)fixture.Invoke("TryCaptureDisplayedItem", CompletionFixture.SourceName,
            fixture.SourcePath, string.Empty)!);
        Assert.IsFalse(File.Exists(fixture.JournalPath));
    }

    [STATestMethod]
    public void Queue_ExhaustedJournalGenerationReleasesPathsAndPreservesFiles()
    {
        using var fixture = new CompletionFixture();
        const string original = """{"Version":1,"SaveGeneration":9223372036854775807,"Entries":[]}""";
        File.WriteAllText(fixture.JournalPath, original);
        fixture.Invoke("InitializeFileOperationJournal");
        fixture.PrepareFreeDragWithNeighborPreview();

        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);

        Assert.AreEqual(0, fixture.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.IsEmpty(fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries);
        Assert.IsTrue(fixture.Field<bool>("_fileOperationJournalProtected"));
        Assert.AreEqual(original, File.ReadAllText(fixture.JournalPath));
        fixture.AssertSourceAndCollisionUnchanged(false);
    }
}
