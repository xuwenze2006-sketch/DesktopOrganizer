using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DesktopOrganizer.Tests;

public sealed partial class LightDesktopLayoutTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void OpenDrawerHeaderExplainsTheOperationsAvailableInThisMode(bool editing)
    {
        using var f = new Fixture();
        var group = f.Group("文档");
        f.Layout.IsEditMode = editing;
        f.Invoke("RebuildDesktopIcons");
        f.Invoke("OpenLightDesktopDrawer", group);
        f.Measure();
        var header = (Border)((Grid)((Border)f.Visual(group)).Child).Children[0];
        var tip = (ToolTip)header.ToolTip;
        string hint = string.Join("\n", HintTextBlocks(tip).Select(text => text.Text));
        StringAssert.Contains(hint, group.Name);
        StringAssert.Contains(hint, editing ? "入口的手柄" : "关闭内容");
        StringAssert.Contains(hint, "Ctrl");
        Assert.IsFalse(hint.Contains("自动适应尺寸"));
        var close = FindChildren<Button>(header).Single(button => Equals(button.Content, "▾"));
        Assert.AreEqual("关闭内容，保留入口", ((ToolTip)close.ToolTip).Content);
    }

    [STATestMethod]
    public void CategoryHintShowsCurrentActionAndPreservesTheFullNameAfterRefresh()
    {
        using var f = new Fixture();
        var group = f.Group("文档");
        group.Name = string.Concat(Enumerable.Repeat("课程讲义与阅读资料", 8));
        f.AddItem(group, "新讲义.txt");
        f.Invoke("RebuildDesktopIcons");
        f.Measure();

        ToggleButton Entry() => f.Field<Dictionary<string, ToggleButton>>("_lightDesktopEntryButtons")[group.Id];
        string ReadHint(bool open)
        {
            var button = Entry();
            var tip = (ToolTip)button.ToolTip;
            var text = HintTextBlocks(tip).ToArray();
            var title = text.Single(block => block.Text.Contains(group.Name, StringComparison.Ordinal));
            Assert.AreNotEqual(TextWrapping.NoWrap, title.TextWrapping, "长名称在提示中应能换行。");
            StringAssert.Contains(AutomationProperties.GetName(button), group.Name);
            Assert.AreEqual(open, button.IsChecked);
            string hint = string.Join(" ", text.Select(block => block.Text));
            StringAssert.Contains(hint, $"{group.ItemNames.Count} 项");
            StringAssert.Contains(hint, "右键");
            return hint;
        }

        StringAssert.Contains(ReadHint(false), "展开");
        Entry().IsChecked = true;
        f.Measure();
        string open = ReadHint(true);
        StringAssert.Contains(open, "收起");
        StringAssert.Contains(open, "Esc");
        f.Invoke("StopGroupPeek");
        f.Measure();
        StringAssert.Contains(ReadHint(false), "展开");
    }

    [STATestMethod]
    public void CategoryAndDragHandleHintsUseTheSameFluentThemeAsTheGroupMenu()
    {
        using var f = new Fixture();
        f.Layout.IsEditMode = true;
        f.Invoke("RebuildDesktopIcons");
        f.Measure();
        var entry = f.Field<Dictionary<string, Border>>("_lightDesktopEntries")[f.Group("文档").Id];
        var category = (ToolTip)FindChildren<ToggleButton>(entry).Single().ToolTip;
        var grip = FindChildren<Border>(entry).Single(element => element.Name == "LightDesktopEntryDragHandle");
        var drag = (ToolTip)grip.ToolTip;
        var theme = entry.ContextMenu.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);
        foreach (var hint in new[] { category, drag })
        {
            Assert.IsTrue(hint.Resources.MergedDictionaries.Contains(theme));
            Assert.AreSame(theme[typeof(ToolTip)], hint.Style);
        }
        string dragHint = drag.Content as string ?? string.Join(" ", HintTextBlocks(drag).Select(block => block.Text));
        StringAssert.Contains(dragHint, "拖");
    }

    private static IEnumerable<TextBlock> HintTextBlocks(ToolTip tip)
    {
        if (tip.Content is TextBlock text) return [text];
        return FindChildren<TextBlock>((FrameworkElement)tip.Content);
    }
}
