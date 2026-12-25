using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    [TestMethod]
    [DataRow(@"C:\书目\", @"c:\书目\分类\..", nameof(PhysicalFolderTarget.Self))]
    [DataRow(@"C:\书目", @"c:\书目\分类", nameof(PhysicalFolderTarget.Descendant))]
    [DataRow(@"C:\书目", @"C:\书目备份\分类", nameof(PhysicalFolderTarget.Allowed))]
    [DataRow(@"C:\书目", @"D:\资料", nameof(PhysicalFolderTarget.OtherRoot))]
    [DataRow(@"\\server\share\书目", @"\\server\share\资料", nameof(PhysicalFolderTarget.Allowed))]
    [DataRow(@"\\server\one\书目", @"\\server\two\资料", nameof(PhysicalFolderTarget.OtherRoot))]
    public void Planning_PathComparisonRespectsBoundariesWithoutDiskAccess(
        string source, string folder, string expected)
    {
        Assert.AreEqual(expected, PhysicalFolderMoveRequest.ClassifyTarget(source, folder, out _).ToString());
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Planning_LateConflictCannotGrantRenamePermission(bool directory)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        string path = Path.Combine(fixture.TargetPath, CompletionFixture.SourceName);
        fixture.Complete((message, _, _, _, _) =>
        {
            Assert.IsFalse(message.Contains("自动生成", StringComparison.Ordinal));
            if (directory) Directory.CreateDirectory(path);
            else File.WriteAllText(path, "new");
            return MessageBoxResult.OK;
        });

        fixture.AssertNoOperationOrSave();
        StringAssert.Contains(fixture.Window.StatusText.Text, "同名项目");
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.HasCount(1, Directory.GetFileSystemEntries(fixture.TargetPath));
        if (directory) Assert.IsTrue(Directory.Exists(path));
        else Assert.AreEqual("new", File.ReadAllText(path));
    }

    [STATestMethod]
    public void Planning_ReusesOriginalNameWhenConflictDisappearsBeforeQueue()
    {
        using var fixture = new CompletionFixture();
        fixture.SeedCollision(true);
        var move = CaptureMove(fixture.SourcePath, fixture.TargetPath);
        string path = Path.Combine(fixture.TargetPath, CompletionFixture.SourceName);
        File.Move(path, path + ".old");
        Assert.IsTrue(move.AllowAutoRename);
        Assert.IsTrue(move.TryPlan(out string destination, out string error), error);
        Assert.AreEqual(path, destination);
        Assert.IsFalse(Path.Exists(path));
    }

    [STATestMethod]
    [DataRow(true, "文件.夹 (3)")]
    [DataRow(false, "压缩包.tar (3).gz")]
    public void Planning_RechecksBothKindsOfCollisionAndNeverReplansAfterQueue(bool directory, string expected)
    {
        using var fixture = new CompletionFixture();
        string name = directory ? "文件.夹" : "压缩包.tar.gz";
        string source = Path.Combine(fixture.DesktopPath, name);
        if (directory) Directory.CreateDirectory(source);
        else File.WriteAllText(source, "original");
        File.WriteAllText(Path.Combine(fixture.TargetPath, name), "occupied");
        var move = CaptureMove(source, fixture.TargetPath);
        Assert.IsTrue(move.AllowAutoRename);
        Directory.CreateDirectory(Path.Combine(fixture.TargetPath, expected.Replace("(3)", "(2)")));
        Assert.IsTrue(move.TryPlan(out string destination, out string error), error);
        Assert.AreEqual(Path.Combine(fixture.TargetPath, expected), destination);
        Assert.IsNull(move.CheckBeforeMove(destination, default, out bool isDirectory));
        Assert.AreEqual(directory, isDirectory);
        File.WriteAllText(destination, "new");
        StringAssert.Contains(move.CheckBeforeMove(destination, default, out _)!, "已被占用");
        Assert.AreEqual("new", File.ReadAllText(destination));
        Assert.IsTrue(Path.Exists(source));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Planning_RejectsSameNameReplacementAfterQueue(bool source)
    {
        using var fixture = new CompletionFixture();
        var move = CaptureMove(fixture.SourcePath, fixture.TargetPath);
        Assert.IsTrue(move.TryPlan(out string destination, out string error), error);
        if (source)
        {
            File.Move(fixture.SourcePath, fixture.SourcePath + ".original");
            File.WriteAllText(fixture.SourcePath, "replacement");
        }
        else
        {
            Directory.Move(fixture.TargetPath, fixture.TargetPath + ".original");
            Directory.CreateDirectory(fixture.TargetPath);
        }
        StringAssert.Contains(move.CheckBeforeMove(destination, default, out _)!,
            source ? "源项目已被替换" : "目标文件夹已被替换");
        Assert.IsFalse(Path.Exists(destination));
    }

    private static PhysicalFolderMoveRequest CaptureMove(string source, string target)
    {
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(source, out string sourceIdentity));
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(target, out string targetIdentity));
        return new PhysicalFolderMoveRequest(source, target, sourceIdentity, targetIdentity);
    }
}
