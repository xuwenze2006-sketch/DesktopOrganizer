using System.IO;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopRenameMenuTests
{
    [STATestMethod]
    public void FreeAndGroupedMenus_OfferRenameForOnePhysicalItemOnly()
    {
        using var fixture = CreateFixture();
        fixture.Synchronize();
        foreach (GroupInfo? group in new GroupInfo?[] { null, new() { Name = "项目" } })
        {
            var menu = fixture.Window.CreateIconContextMenu(fixture.Folder, "folder", group);
            fixture.Selected.Clear();
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var rename = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "重命名…"));
            Assert.IsTrue(rename.IsEnabled);
            Assert.AreEqual("F2", rename.InputGestureText);

            fixture.Selected.Add("source.txt");
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            Assert.IsFalse(rename.IsEnabled && rename.Visibility == Visibility.Visible);
        }

        string shellPath = ShellItemLocation.Encode("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true);
        var shellMenu = fixture.Window.CreateIconContextMenu(shellPath, "系统项目", null);
        Assert.IsFalse(shellMenu.Items.OfType<MenuItem>().Any(item => Equals(item.Header, "重命名…")));
    }

    [STATestMethod]
    [DataRow("source.txt", false, "source")]
    [DataRow("report.final.lnk", false, "report.final")]
    [DataRow(".gitignore", false, ".gitignore")]
    [DataRow("项目.v1", true, "项目.v1")]
    public void RenameDialog_SelectsEditableNameAndCancelLeavesOriginal(string name, bool folder, string selectedText)
    {
        using var fixture = CreateFixture();
        string path = Path.Combine(fixture.Target, name);
        if (folder) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "保留原始内容");
        fixture.Synchronize();
        fixture.Selected.Add(name);
        bool prompted = false;
        fixture.RunFileCommand(() => fixture.Window.RenameDesktopItemAsync(name, path, dialog =>
        {
            prompted = true;
            dialog.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Assert.AreEqual(name, dialog.InputBox.Text);
            Assert.AreEqual(selectedText, dialog.InputBox.SelectedText);
            dialog.InputBox.Text = "取消后不应创建";
            return false;
        }));
        Assert.IsTrue(prompted);
        Assert.IsTrue(folder ? Directory.Exists(path) : File.ReadAllText(path) == "保留原始内容");
        Assert.IsFalse(Path.Exists(Path.Combine(fixture.Target, "取消后不应创建")));
        Assert.IsFalse(File.Exists(fixture.Field<string>("_fileOperationJournalPath")));
    }

    [STATestMethod]
    public void RenameDialog_UnchangedNameCreatesNoJournalEntry()
    {
        using var fixture = CreateFixture();
        fixture.Synchronize();
        fixture.Selected.Add("source.txt");
        bool prompted = false;
        fixture.RunFileCommand(() => fixture.Window.RenameDesktopItemAsync("source.txt", fixture.Source, dialog =>
        {
            prompted = true;
            return dialog.TryAcceptInput();
        }));
        Assert.IsTrue(prompted);
        Assert.IsTrue(File.Exists(fixture.Source));
        Assert.IsFalse(File.Exists(fixture.Field<string>("_fileOperationJournalPath")));
    }

    [STATestMethod]
    public void RenameDialog_SourceReplacedWhileTypingLeavesReplacementUntouched()
    {
        using var fixture = CreateFixture();
        fixture.Synchronize();
        fixture.Selected.Add("source.txt");
        string saved = Path.Combine(fixture.Target, "留存.txt");
        fixture.RunFileCommand(() => fixture.Window.RenameDesktopItemAsync("source.txt", fixture.Source, dialog =>
        {
            File.Move(fixture.Source, saved);
            File.WriteAllText(fixture.Source, "同路径的新文件");
            dialog.InputBox.Text = "新名称.txt";
            return dialog.TryAcceptInput();
        }));
        Assert.IsTrue(File.Exists(saved));
        Assert.AreEqual("同路径的新文件", File.ReadAllText(fixture.Source));
        Assert.IsFalse(Path.Exists(Path.Combine(fixture.Target, "新名称.txt")));
        Assert.IsFalse(File.Exists(fixture.Field<string>("_fileOperationJournalPath")));
    }

    [STATestMethod]
    public void RenameDialog_CorrectConflictAndKeepSelectionGroupTagsAndDiskIdentity()
    {
        using var fixture = CreateFixture();
        string common = fixture.Field<DesktopPathSnapshot>("_desktopPaths").CommonDesktop.Path!;
        string occupied = Path.Combine(common, "公共资料.txt");
        File.WriteAllText(occupied, "公共桌面原文件");
        fixture.Synchronize();

        const string original = "source.txt";
        const string renamed = "新版资料.txt";
        var layout = fixture.Field<AppLayoutData>("_appLayout");
        var group = new GroupInfo { Name = "测试资料", ItemNames = [original], ManuallyAssignedItemNames = [original] };
        layout.Groups.Add(group);
        layout.ItemTags[original] = ["重要"];
        string? originalId = layout.ItemIdentities[original].FileId;
        Assert.IsNotNull(originalId);
        fixture.Selected.Add(original);
        fixture.RunFileCommand(() => fixture.Window.RenameDesktopItemAsync(original, fixture.Source, dialog =>
        {
            // 模拟输入期间刚在公共桌面出现的同名项目，桌面快照尚未来得及更新。
            File.WriteAllText(Path.Combine(common, "刚创建.txt"), "新文件");
            foreach (string conflict in new[] { "folder", "公共资料.txt", "刚创建.txt", "末尾空格.txt " })
            {
                dialog.InputBox.Text = conflict;
                Assert.IsFalse(dialog.TryAcceptInput());
                Assert.AreEqual(conflict, dialog.InputBox.Text);
                Assert.AreEqual(Visibility.Visible, dialog.ValidationText.Visibility);
            }
            dialog.InputBox.Text = renamed;
            return dialog.TryAcceptInput();
        }));

        string destination = Path.Combine(fixture.Target, renamed);
        Assert.IsTrue(File.Exists(destination), fixture.Window.StatusText.Text);
        Assert.IsFalse(File.Exists(fixture.Source));
        Assert.IsTrue(FileOperationIdentityGuard.Matches(destination, originalId));
        Assert.AreEqual("公共桌面原文件", File.ReadAllText(occupied));
        Assert.IsTrue(Directory.Exists(fixture.Folder));
        CollectionAssert.AreEqual(new[] { renamed }, group.ItemNames);
        CollectionAssert.AreEqual(new[] { "重要" }, layout.ItemTags[renamed]);
        Assert.IsTrue(fixture.Selected.SetEquals([renamed]));
        Assert.IsEmpty(fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        var saved = new FileOperationJournalStore(fixture.Field<string>("_fileOperationJournalPath")).Load();
        Assert.AreEqual(FileOperationJournalLoadState.Ready, saved.State);
        var entry = saved.Journal!.Entries.Single();
        Assert.AreEqual(FileOperationJournalKind.Rename, entry.Kind);
        Assert.AreEqual(FileOperationJournalState.Succeeded, entry.State);
        Assert.AreEqual(destination, entry.DestinationPath);
    }

    private static Fixture CreateFixture()
    {
        var fixture = new Fixture();
        fixture.Set("_isAttachedToDesktop", true);
        fixture.Set("_isSafeModeActive", false);
        return fixture;
    }
}
