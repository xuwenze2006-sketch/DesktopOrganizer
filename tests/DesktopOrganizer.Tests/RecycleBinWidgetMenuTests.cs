using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RecycleBinWidgetMenuTests
{
    [STATestMethod]
    public void WidgetMenu_UsesTheIconMenuThemeForItsThreeCommands()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var menu = window.RecycleBinWidget.ContextMenu;
        var iconMenu = window.CreateIconContextMenu(fixture.Source, "source.txt", null);
        var fluentTheme = iconMenu.Resources.MergedDictionaries.Single(dictionary =>
            dictionary.Source?.OriginalString.Contains("PresentationFramework.Fluent;", StringComparison.Ordinal) == true);
        Assert.IsTrue(menu.Resources.MergedDictionaries.Contains(fluentTheme));
        Assert.IsNotNull(menu.Style);
        Assert.AreSame(iconMenu.Style, menu.Style);

        var commands = menu.Items.OfType<MenuItem>().ToArray();
        CollectionAssert.AreEqual(new[] { "打开回收站", "清空回收站…", "隐藏回收站组件" },
            commands.Select(item => (string)item.Header).ToArray());
        foreach (var command in commands)
            Assert.IsInstanceOfType<TextBlock>(command.Icon, command.Header.ToString());
        Assert.AreSame(window.RecycleBinContextEmptyMenuItem, commands[1]);

        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreSame(menu, fixture.Field<ContextMenu?>("_openGroupContextMenu"));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(fixture.Field<ContextMenu?>("_openGroupContextMenu"));
    }

    [STATestMethod]
    public void ClearCommand_TracksStatusChangesOnTheExistingMenu()
    {
        using var fixture = new Fixture();
        var window = fixture.Window;
        var clear = window.RecycleBinWidget.ContextMenu.Items.OfType<MenuItem>()
            .Single(item => Equals(item.Header, "清空回收站…"));
        var applyStatus = typeof(MainWindow).GetMethod("ApplyRecycleBinStatus",
            BindingFlags.Instance | BindingFlags.NonPublic)!;

        Assert.IsFalse(clear.IsEnabled);
        Check(new RecycleBinStatus(true, 0, 0, 0), expected: false);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: true);
        fixture.Set("_isRecycleBinEmptying", true);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: false);
        fixture.Set("_isRecycleBinEmptying", false);
        Check(new RecycleBinStatus(true, 2, 100, 0), expected: true);
        Check(new RecycleBinStatus(false, 0, 0, -1), expected: false);

        void Check(RecycleBinStatus status, bool expected)
        {
            applyStatus.Invoke(window, [status]);
            Assert.AreEqual(expected, clear.IsEnabled);
            Assert.AreEqual(expected, window.RecycleBinEmptyButton.IsEnabled);
        }
    }
}
