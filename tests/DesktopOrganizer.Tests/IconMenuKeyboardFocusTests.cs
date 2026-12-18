using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class IconMenuKeyboardFocusTests
{
    [STATestMethod]
    public void NonActivatingHost_PreservesKeyboardMenuAnchorAndSelectionWhenMenuCloses()
    {
        using var fixture = new DesktopFileClipboardTests.Fixture();
        fixture.Items["报告"] = fixture.Source;
        fixture.Items["资料"] = fixture.Folder;
        fixture.Selected.UnionWith(["报告", "资料"]);
        var window = fixture.Window;
        object? Invoke(string method, params object?[] arguments) =>
            typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, arguments);
        var file = (FrameworkElement)Invoke("CreateIconVisual", fixture.Source, "报告", null)!;
        var folder = (FrameworkElement)Invoke("CreateIconVisual", fixture.Folder, "资料", null)!;
        var root = new StackPanel();
        root.Children.Add(file);
        root.Children.Add(folder);
        using var host = new HwndSource(new HwndSourceParameters("Icon keyboard anchor", 100, 200)
        {
            PositionX = -16000, PositionY = -16000,
            WindowStyle = unchecked((int)0x90000000), ExtendedWindowStyle = 0x08000080
        }) { RootVisual = root };
        fixture.Set("_lastIconMenuAnchor", "资料");
        Assert.IsTrue(folder.Focusable);
        Assert.AreEqual("资料", AutomationProperties.GetName(folder));
        Assert.AreSame(folder, Invoke("GetKeyboardMenuAnchor"));
        var menu = (ContextMenu)Invoke("EnsureIconContextMenu", folder)!;
        Assert.AreSame(menu, Invoke("EnsureIconContextMenu", folder));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsNull(Invoke("GetKeyboardMenuAnchor"), "An open menu must own subsequent context keys.");
        Assert.IsFalse((bool)Invoke("CanExecuteDesktopKeyboardCommand",
            NativeMethods.DesktopKeyboardCommand.ClearSelection)!, "Escape belongs to the menu.");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsTrue(fixture.Selected.SetEquals(["报告", "资料"]));
        Assert.AreSame(folder, Invoke("GetKeyboardMenuAnchor"));
        Assert.IsFalse(window.IsActive, "Closing the menu must not activate the desktop host.");
        folder.Visibility = Visibility.Collapsed;
        Assert.AreSame(file, Invoke("GetKeyboardMenuAnchor"));
    }
}
