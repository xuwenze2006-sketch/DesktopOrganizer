using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchSelectionIntentTests
{
    [STATestMethod]
    [DataRow("mouse")]
    [DataRow("queryUp")]
    [DataRow("listUp")]
    [DataRow("listHome")]
    public void ConfirmingFirstResult_PreservesItWhenRankingChanges(string route)
    {
        string? copied = null;
        var window = Fixture(text => copied = text);
        var root = (Grid)window.Content;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        Layout(root);
        Assert.AreEqual("a-common.txt", SelectedName(window));
        if (route == "mouse")
        {
            var row = (ListBoxItem)window.ResultsList.ItemContainerGenerator.ContainerFromIndex(0);
            Assert.IsNotNull(row);
            RaiseMouse(row, MouseButton.Left);
        }
        else
        {
            UIElement target = route == "queryUp" ? window.QueryBox : window.ResultsList;
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0,
                route == "listHome" ? Key.Home : Key.Up) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(key);
        }

        window.QueryBox.Text = "common";

        Assert.AreEqual("a-common.txt", SelectedName(window));
        window.CopyPathButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.AreEqual(@"C:\Desktop\a-common.txt", copied);
        window.QueryBox.Text = "common-b";
        Assert.AreEqual("common-b.txt", SelectedName(window));
        window.QueryBox.Text = "common";
        Assert.AreEqual("common-b.txt", SelectedName(window));
    }

    [STATestMethod]
    [DataRow("blank")]
    [DataRow("scrollbar")]
    [DataRow("right")]
    public void NonSelectionMouseInput_DoesNotPinAutomaticResult(string route)
    {
        var window = Fixture(_ => Assert.Fail("不应复制路径。"));
        var root = (Grid)window.Content;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        Layout(root);
        UIElement target = route switch
        {
            "right" => (ListBoxItem)window.ResultsList.ItemContainerGenerator.ContainerFromIndex(0),
            "scrollbar" => Descendants(window.ResultsList).OfType<ScrollBar>().First(),
            _ => window.ResultsList
        };
        RaiseMouse(target, route == "right" ? MouseButton.Right : MouseButton.Left);
        window.QueryBox.Text = "common";
        Assert.AreEqual("common-b.txt", SelectedName(window));
    }

    private static void RaiseMouse(UIElement target, MouseButton button)
    {
        var args = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, button)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent
        };
        target.RaiseEvent(args);
        Assert.IsFalse(args.Handled, "选择记录不应抢占正常鼠标操作。");
    }

    private static void Layout(Grid root)
    {
        root.Measure(new Size(740, 500));
        root.Arrange(new Rect(0, 0, 740, 500));
        root.UpdateLayout();
    }

    private static DesktopSearchWindow Fixture(Action<string> writeClipboard)
    {
        var main = new MainWindow(startQuietly: false);
        var items = (Dictionary<string, string>)typeof(MainWindow)
            .GetField("_desktopItems", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        items.Clear();
        items["a-common.txt"] = @"C:\Desktop\a-common.txt";
        items["common-b.txt"] = @"C:\Desktop\common-b.txt";
        return new DesktopSearchWindow(main, writeClipboard, readModifiers: () => ModifierKeys.None);
    }

    private static string SelectedName(DesktopSearchWindow window) =>
        (string)window.ResultsList.SelectedItem.GetType().GetProperty("DisplayName")!
            .GetValue(window.ResultsList.SelectedItem)!;

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }
}
