using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopItemRenameTests
{
    [TestMethod]
    [DataRow("")]
    [DataRow(".")]
    [DataRow("..")]
    [DataRow(@"..\别的目录")]
    [DataRow("子目录/文件")]
    [DataRow("报告.txt:数据")]
    [DataRow("报告?.txt")]
    [DataRow("报告.")]
    [DataRow("报告 ")]
    [DataRow("NUL.txt")]
    [DataRow("con .txt")]
    [DataRow("CoM¹.pdf")]
    [DataRow("LPT9")]
    [DataRow("CONOUT$")]
    public void ValidateName_RejectsInvalidWindowsLeafName(string name)
    {
        Assert.IsNotNull(DesktopItemRename.ValidateName(name));
    }

    [TestMethod]
    [DataRow("实验 记录.txt")]
    [DataRow(".gitignore")]
    [DataRow("COM10.log")]
    [DataRow("auxiliary")]
    public void ValidateName_AllowsOrdinaryWindowsNames(string name)
    {
        Assert.IsNull(DesktopItemRename.ValidateName(name));
    }

    [TestMethod]
    [DataRow("作业.txt", "实验记录.txt", false)]
    [DataRow("软件.lnk", "快捷入口.lnk", false)]
    [DataRow("project.v1", "Project.V1", true)]
    [DataRow("report.md", "REPORT.md", false)]
    [DataRow("旧资料", "新资料", true)]
    public void Execute_RenamesSameItemInPlaceAndKeepsContents(string oldName, string newName, bool directory)
    {
        WithTemporaryDirectory(root =>
        {
            string source = Path.Combine(root, oldName);
            if (directory) Directory.CreateDirectory(source);
            File.WriteAllText(directory ? Path.Combine(source, "内容") : source, "保留");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(source, out string identity));

            DesktopItemRename.Execute(source, newName, identity);

            string renamed = Directory.EnumerateFileSystemEntries(root).Single();
            Assert.AreEqual(newName, Path.GetFileName(renamed));
            Assert.AreEqual("保留", File.ReadAllText(directory ? Path.Combine(renamed, "内容") : renamed));
            Assert.IsTrue(FileOperationIdentityGuard.Matches(renamed, identity));
        });
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Execute_RejectsExistingDestinationWithoutReplacingEitherItem(bool sourceFolder, bool targetFolder)
    {
        WithTemporaryDirectory(root =>
        {
            string source = Path.Combine(root, "来源");
            string target = Path.Combine(root, "已有");
            if (sourceFolder) Directory.CreateDirectory(source); else File.WriteAllText(source, "来源");
            if (targetFolder) Directory.CreateDirectory(target); else File.WriteAllText(target, "已有");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(source, out string sourceId));
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(target, out string targetId));

            Assert.Throws<IOException>(() => DesktopItemRename.Execute(source, "已有", sourceId));

            Assert.IsTrue(FileOperationIdentityGuard.Matches(source, sourceId));
            Assert.IsTrue(FileOperationIdentityGuard.Matches(target, targetId));
        });
    }

    [TestMethod]
    public void Execute_RejectsSamePathReplacementAndInvalidDestination()
    {
        WithTemporaryDirectory(root =>
        {
            string path = Path.Combine(root, "项目");
            File.WriteAllText(path, "原文件");
            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(path, out string identity));
            File.Move(path, Path.Combine(root, "留存"));
            File.WriteAllText(path, "替换文件");

            Assert.Throws<IOException>(() => DesktopItemRename.Execute(path, "改名", identity));
            Assert.Throws<ArgumentException>(() => DesktopItemRename.Execute(path, @"..\越界", identity));
            Assert.AreEqual("替换文件", File.ReadAllText(path));
            Assert.IsFalse(File.Exists(Path.Combine(root, "改名")));
        });
    }

    private static void WithTemporaryDirectory(Action<string> test)
    {
        DirectoryInfo directory = Directory.CreateTempSubdirectory("DesktopOrganizer.Rename.");
        try { test(directory.FullName); }
        finally { directory.Delete(recursive: true); }
    }
}
