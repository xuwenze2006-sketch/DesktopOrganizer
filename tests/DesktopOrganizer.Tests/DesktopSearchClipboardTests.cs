using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchClipboardTests
{
    [TestMethod]
    [DataRow(Key.C, ModifierKeys.Control | ModifierKeys.Shift, false, "CopyPath")]
    [DataRow(Key.C, ModifierKeys.Control | ModifierKeys.Shift, true, "None")]
    [DataRow(Key.C, ModifierKeys.Control, false, "None")]
    [DataRow(Key.C, ModifierKeys.Shift, false, "None")]
    [DataRow(Key.C, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt, false, "None")]
    [DataRow(Key.C, ModifierKeys.None, false, "None")]
    public void CopyShortcut_PreservesTextCopyAndRequiresExactInitialGesture(
        Key key, ModifierKeys modifiers, bool isRepeat, string expected)
    {
        Assert.AreEqual(expected,
            DesktopSearchWindow.ResolveKeyboardAction(key, modifiers, isRepeat).ToString());
    }

    [STATestMethod]
    public void CopyButton_OnlyEnablesForSelectedFileSystemPaths()
    {
        var main = CreateMainWindow();
        var search = new DesktopSearchWindow(main);
        var button = search.FindName("CopyPathButton") as Button;
        Assert.IsNotNull(button, "快速搜索需要可直接复制所选路径的按钮。");

        search.QueryBox.Text = "report";
        Assert.IsTrue(button.IsEnabled);
        search.ResultsList.SelectedIndex = -1;
        Assert.IsFalse(button.IsEnabled);

        search.QueryBox.Text = "shell";
        Assert.IsFalse(button.IsEnabled, "Shell 虚拟项目没有可复制的文件系统路径。");
        search.QueryBox.Text = "missing";
        Assert.IsFalse(button.IsEnabled);
        search.QueryBox.Text = "report";
        Assert.IsTrue(button.IsEnabled);
    }

    [STATestMethod]
    [DataRow("report", @"D:\学习资料\实验 报告.txt", false)]
    [DataRow("shared", @"\\server\课程资料\小组 报告.txt", true)]
    public void CopyAction_CopiesExactSelectedPathAndKeepsSearchState(
        string query, string expectedPath, bool useKeyboardAction)
    {
        var copied = new List<string>();
        var search = new DesktopSearchWindow(CreateMainWindow(), copied.Add);
        search.QueryBox.Text = query;
        object selected = search.ResultsList.SelectedItem;
        bool closed = false;
        search.Closed += (_, _) => closed = true;

        if (useKeyboardAction)
        {
            Assert.IsTrue(ExecuteCopyShortcut(search));
        }
        else
        {
            search.CopyPathButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        CollectionAssert.AreEqual(new[] { expectedPath }, copied);
        Assert.IsFalse(closed);
        Assert.AreEqual(query, search.QueryBox.Text);
        Assert.AreSame(selected, search.ResultsList.SelectedItem);
        Assert.AreEqual(Visibility.Visible, search.CopyFeedbackText.Visibility);
        StringAssert.Contains(search.CopyFeedbackText.Text, "已复制");
        Assert.IsFalse(DesktopSearchWindow.ShouldCloseAfterAction(DesktopSearchKeyboardAction.CopyPath));

        search.QueryBox.Text = "missing";
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
        search.QueryBox.Text = query == "report" ? "shared" : "report";
        Assert.IsTrue(ExecuteCopyShortcut(search));
        Assert.AreEqual(2, copied.Count);
        Assert.AreEqual(query == "report"
            ? @"\\server\课程资料\小组 报告.txt"
            : @"D:\学习资料\实验 报告.txt", copied[1]);
    }

    [STATestMethod]
    public void CopyAction_ClipboardBusyShowsFailureAndAllowsRetry()
    {
        bool fail = true;
        string? copied = null;
        var search = new DesktopSearchWindow(CreateMainWindow(), text =>
        {
            if (fail) throw new ExternalException("Clipboard is busy");
            copied = text;
        });
        search.QueryBox.Text = "report";
        object selected = search.ResultsList.SelectedItem;

        Assert.IsTrue(ExecuteCopyShortcut(search));

        Assert.IsNull(copied);
        Assert.AreSame(selected, search.ResultsList.SelectedItem);
        Assert.AreEqual("report", search.QueryBox.Text);
        StringAssert.Contains(search.CopyFeedbackText.Text, "无法复制");
        Assert.IsTrue(search.CopyPathButton.IsEnabled);
        fail = false;

        Assert.IsTrue(ExecuteCopyShortcut(search));

        Assert.AreEqual(@"D:\学习资料\实验 报告.txt", copied);
        StringAssert.Contains(search.CopyFeedbackText.Text, "已复制");
    }

    [STATestMethod]
    [DataRow("shell")]
    [DataRow("missing")]
    [DataRow("relative")]
    [DataRow("empty")]
    public void CopyAction_WithoutFileSystemSelectionDoesNotTouchClipboard(string query)
    {
        var copied = new List<string>();
        var search = new DesktopSearchWindow(CreateMainWindow(), copied.Add);
        search.QueryBox.Text = query;

        Assert.IsFalse(ExecuteCopyShortcut(search));

        Assert.IsEmpty(copied);
        Assert.AreEqual(Visibility.Collapsed, search.CopyFeedbackText.Visibility);
    }

    [STATestMethod]
    [DataRow(760d, 520d, 1d)]
    [DataRow(620d, 420d, 1d)]
    [DataRow(620d, 420d, 2d)]
    public void CopyFeedback_AndAllActionsFitAtMinimumWindowSize(double width, double height, double scale)
    {
        var search = new DesktopSearchWindow(CreateMainWindow(), _ => { });
        search.QueryBox.Text = "report";
        search.CopyPathButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var root = (Grid)search.Content;
        search.Content = null;
        root.Background = Brushes.White;
        root.Measure(new Size(width - 32, height - 32));
        root.Arrange(new Rect(0, 0, width - 32, height - 32));
        root.UpdateLayout();

        Assert.IsTrue(search.ResultsList.ActualHeight >= 80);
        Assert.AreEqual(Visibility.Visible, search.CopyFeedbackText.Visibility);
        foreach (Button button in search.ResultActionPanel.Children.OfType<Button>())
        {
            Rect bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
            Assert.IsTrue(bounds.Left >= 0 && bounds.Right <= root.ActualWidth + 1,
                $"{button.Content} must fit horizontally.");
            Assert.IsTrue(bounds.Bottom <= root.ActualHeight + 1);
            Assert.IsTrue(button.ActualWidth >= button.MinWidth);
        }
        Grid footer = (Grid)search.ResultActionPanel.Parent;
        FrameworkElement closePanel = footer.Children.OfType<FrameworkElement>()
            .Single(element => Grid.GetRow(element) == 1);
        Rect closeBounds = closePanel.TransformToAncestor(root).TransformBounds(new Rect(closePanel.RenderSize));
        Rect actionBounds = search.ResultActionPanel.TransformToAncestor(root)
            .TransformBounds(new Rect(search.ResultActionPanel.RenderSize));
        Assert.IsTrue(actionBounds.Bottom <= closeBounds.Top + 1, "Action rows must not overlap Close.");
        Assert.IsTrue(closeBounds.Left >= 0);
        Assert.IsTrue(closeBounds.Right <= root.ActualWidth + 1);
        Assert.IsTrue(closeBounds.Bottom <= root.ActualHeight + 1);

        string? outputDirectory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_SEARCH_COPY_QA_DIR");
        if (!string.IsNullOrWhiteSpace(outputDirectory))
        {
            Directory.CreateDirectory(outputDirectory);
            var bitmap = new RenderTargetBitmap(
                (int)Math.Ceiling((root.ActualWidth + root.Margin.Left + root.Margin.Right) * scale),
                (int)Math.Ceiling((root.ActualHeight + root.Margin.Top + root.Margin.Bottom) * scale),
                96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(outputDirectory, $"search-copy-{width}-{scale}.png"));
            encoder.Save(stream);
        }
    }

    private static bool ExecuteCopyShortcut(DesktopSearchWindow search)
    {
        DesktopSearchKeyboardAction action = DesktopSearchWindow.ResolveKeyboardAction(
            Key.C, ModifierKeys.Control | ModifierKeys.Shift, false);
        return (bool)typeof(DesktopSearchWindow)
            .GetMethod("TryExecuteSelectedAction", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(search, [action])!;
    }

    private static MainWindow CreateMainWindow()
    {
        var main = new MainWindow(startQuietly: false);
        var items = (Dictionary<string, string>)typeof(MainWindow)
            .GetField("_desktopItems", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(main)!;
        items.Clear();
        items["report.txt"] = @"D:\学习资料\实验 报告.txt";
        items["shared.txt"] = @"\\server\课程资料\小组 报告.txt";
        items["shell"] = ShellItemLocation.Encode("::{00000000-0000-0000-0000-000000000001}", true);
        items["relative"] = @"folder\file.txt";
        items["empty"] = string.Empty;
        return main;
    }
}
