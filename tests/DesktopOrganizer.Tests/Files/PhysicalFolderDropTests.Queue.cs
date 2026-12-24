using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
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
