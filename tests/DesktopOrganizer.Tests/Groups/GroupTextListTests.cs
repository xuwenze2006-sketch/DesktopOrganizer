namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupTextListTests
{
    [TestMethod]
    public void Checklist_PreservesOrderAndEscapesNamesAsPlainText()
    {
        GroupTextList result = GroupTextListFormatter.Create("学习 [计划]", [
            new("02_习题.pdf", @"D:\课程\02_习题.pdf"),
            new("01 [讲义].pdf", @"D:\课程\01 [讲义].pdf")
        ], GroupTextListFormat.Checklist);

        Assert.AreEqual("## 学习 \\[计划\\]（2 项）\r\n\r\n- [ ] 02\\_习题.pdf\r\n- [ ] 01 \\[讲义\\].pdf", result.Text);
        Assert.AreEqual(2, result.ItemCount);
        Assert.AreEqual(0, result.SkippedCount);
    }

    [TestMethod]
    public void MarkdownNames_CannotCreateLinksHtmlOrExtraTasks()
    {
        GroupTextList result = GroupTextListFormatter.Create("<b>&课表</b>\r\n额外标题", [
            new("[资料](https://example.invalid) `代码` *重点* \\ 路径\n- [ ] 额外项目", "unused")
        ], GroupTextListFormat.Checklist);
        StringAssert.Contains(result.Text, "\\<b\\>\\&课表\\</b\\>");
        StringAssert.Contains(result.Text, "\\[资料\\](https://example.invalid)");
        StringAssert.Contains(result.Text, "\\`代码\\` \\*重点\\* \\\\ 路径");
        Assert.AreEqual(3, result.Text.Split('\n').Length, "换行只能来自清单格式，不能由名称注入新条目。");
    }

    [TestMethod]
    public void Names_AreOnePerLineWithoutMarkdownOrPaths()
    {
        GroupTextList result = GroupTextListFormatter.Create("课程", [
            new("[01] 第一讲.pdf", @"D:\[01] 第一讲.pdf"),
            new("A_B.txt", @"D:\A_B.txt")
        ], GroupTextListFormat.Names);
        Assert.AreEqual("[01] 第一讲.pdf\r\nA_B.txt", result.Text);
    }

    [TestMethod]
    public void Paths_KeepExactTextAndSkipNonFileSystemLocations()
    {
        GroupTextList result = GroupTextListFormatter.Create("资料", [
            new("讲义", @"D:\课程资料\讲义 一.pdf"),
            new("共享", @"\\server\课程\作业.pdf"),
            new("虚拟项目", ShellItemLocation.Encode("::{00000000-0000-0000-0000-000000000001}", true)),
            new("相对路径", @"folder\file.txt"),
            new("空路径", ""),
            new("换行", "D:\\bad\nname")
        ], GroupTextListFormat.Paths);
        Assert.AreEqual("D:\\课程资料\\讲义 一.pdf\r\n\\\\server\\课程\\作业.pdf", result.Text);
        Assert.AreEqual(2, result.ItemCount);
        Assert.AreEqual(4, result.SkippedCount);
    }

    [TestMethod]
    public void EmptyList_ReturnsNoClipboardText()
    {
        foreach (GroupTextListFormat format in Enum.GetValues<GroupTextListFormat>())
        {
            GroupTextList result = GroupTextListFormatter.Create("空分组", [], format);
            Assert.AreEqual(string.Empty, result.Text);
            Assert.AreEqual(0, result.ItemCount);
        }
        Assert.AreEqual(string.Empty, GroupTextListFormatter.Create("无真实路径", [new("虚拟项目", "shell")],
            GroupTextListFormat.Paths).Text);
    }
}
