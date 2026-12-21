using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class IconToolTipTests
{
    [STATestMethod]
    [DataRow("file", false, false)]
    [DataRow("file", false, true)]
    [DataRow("file", true, true)]
    [DataRow("folder", false, false)]
    [DataRow("folder", true, false)]
    [DataRow("shell", false, false)]
    [DataRow("shell", true, false)]
    public void HoverMatchesTheTileAndKeepsItsAvailableOperations(string kind, bool grouped, bool editMode)
    {
        using var f = new DesktopPathRefreshTests.Fixture();
        f.Layout.IsEditMode = editMode;
        const string parsingName = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
        string name = kind switch { "shell" => "此电脑", "folder" => "学习资料", _ => "项目入口.lnk" };
        string path = kind == "shell" ? ShellItemLocation.Encode(parsingName, true) : Path.Combine(f.UserA, name);
        if (kind == "folder") Directory.CreateDirectory(path);
        f.Field<Dictionary<string, BitmapSource?>>("_iconCache")[f.IconCacheKey(path)] = null;
        var group = grouped ? new GroupInfo { Name = "资料" } : null;
        var tile = (Border)f.Invoke("CreateIconVisual", path, name, group)!;
        Assert.IsFalse(tile.ToolTip is ToolTip, "图标首次悬停前应只保留轻量占位。");

        var hint = OpenHint(tile);
        var lines = Lines(hint);
        string title = kind == "file" ? "项目入口" : name;
        Assert.AreEqual(title, lines[0].Text);
        Assert.AreEqual(title, AutomationProperties.GetName(tile));
        string text = string.Join("\n", lines.Select(line => line.Text));
        StringAssert.Contains(text, kind == "shell" ? parsingName : path);
        if (kind == "shell") Assert.IsFalse(text.Contains(path));
        StringAssert.Contains(text, "双击");
        StringAssert.Contains(text, "Ctrl");
        Assert.AreEqual(grouped, text.Contains("Shift", StringComparison.OrdinalIgnoreCase));
        string expectedAction = kind switch
        {
            "shell" => "系统项目",
            "folder" => "真实文件",
            _ when grouped => "批量",
            _ when editMode => "调整位置",
            _ => "虚拟分类"
        };
        StringAssert.Contains(text, expectedAction);
        if (kind == "folder" && grouped)
        {
            StringAssert.Contains(text, "中央");
            StringAssert.Contains(text, "边缘");
        }
        if (kind == "shell" && grouped) StringAssert.Contains(text, "自由图标");
        Assert.AreSame(hint, OpenHint(tile));
    }

    [STATestMethod]
    public void LongNameAndLocationWrapWithinTheSharedFluentHint()
    {
        using var f = new DesktopPathRefreshTests.Fixture();
        string name = string.Concat(Enumerable.Repeat("专业课程课堂笔记", 10)) + ".txt";
        string path = Path.Combine(f.UserA, "归档资料", name);
        f.Field<Dictionary<string, BitmapSource?>>("_iconCache")[f.IconCacheKey(path)] = null;
        var tip = OpenHint(f.CreateIcon(path, name));
        ToolTip reference = DesktopContextMenuAppearance.CreateToolTip("对照");
        Assert.IsNotNull(tip.Style);
        Assert.AreSame(reference.Style, tip.Style);
        Assert.AreEqual(reference.Placement, tip.Placement);

        var content = (FrameworkElement)tip.Content;
        content.Measure(new Size(tip.MaxWidth - tip.Padding.Left - tip.Padding.Right, double.PositiveInfinity));
        foreach (string expected in new[] { name, path })
        {
            TextBlock line = Lines(tip).Single(block => block.Text == expected);
            Assert.AreEqual(TextWrapping.Wrap, line.TextWrapping);
            Assert.AreEqual(TextTrimming.None, line.TextTrimming);
            Assert.IsTrue(line.DesiredSize.Height > line.FontSize * 2, "完整的长文本应实际分为多行。");
        }
    }

    internal static ToolTip OpenHint(Border tile)
    {
        // WPF 创建悬停事件的构造器是内部的；从真正的命中区域发送，不需要移动用户鼠标。
        var opening = (ToolTipEventArgs)Activator.CreateInstance(typeof(ToolTipEventArgs),
            BindingFlags.Instance | BindingFlags.NonPublic, null, [true], null)!;
        tile.RaiseEvent(opening);
        return (ToolTip)tile.ToolTip;
    }

    internal static TextBlock[] Lines(ToolTip hint) => ((StackPanel)hint.Content).Children.OfType<TextBlock>().ToArray();
}
