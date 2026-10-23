using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchFilterFlowTests
{
    [STATestMethod]
    public void CombinedFilters_RequireActualTagTypeAndGroupInsteadOfFilenameWords()
    {
        var (_, window, _) = CreateWindow();
        Select(window, "TagFilterSelector", "待处理");
        CollectionAssert.AreEqual(new[] { "作业.png", "作业.txt", "私人.txt" }, Names(window));
        Select(window, "TypeFilterSelector", "documents");
        Select(window, "GroupFilterSelector", "study");
        CollectionAssert.AreEqual(new[] { "作业.txt" }, Names(window));
        Assert.AreEqual(Visibility.Visible, Element(window, "ActiveFilterPanel").Visibility);
        window.QueryBox.Text = "不存在";
        Assert.AreEqual(0, window.ResultsList.Items.Count);
        Assert.IsTrue(((Button)Element(window, "ClearFiltersButton")).IsEnabled);
    }

    [STATestMethod]
    public void ClearFilters_KeepsQueryAndSmartView()
    {
        var (_, window, _) = CreateWindow();
        window.QueryBox.Text = "作业";
        window.ViewSelector.SelectedIndex = 3; // pending confirmation
        Select(window, "TagFilterSelector", "待处理");
        Assert.HasCount(2, Names(window));
        ((Button)Element(window, "ClearFiltersButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual("作业", window.QueryBox.Text);
        Assert.AreEqual(3, window.ViewSelector.SelectedIndex);
        CollectionAssert.AreEqual(new[] { "作业.png", "作业.txt", "作业待处理.txt" }, Names(window));
        Assert.AreEqual(Visibility.Collapsed, Element(window, "ActiveFilterPanel").Visibility);
    }

    [STATestMethod]
    public void SnapshotRenameAndRemoval_PreserveFilterWithoutBroadeningResults()
    {
        var (_, window, layout) = CreateWindow();
        Select(window, "GroupFilterSelector", "study");
        layout.Groups[0].Name = "新的学习组";
        Refresh(window);
        StringAssert.Contains(((TextBlock)Element(window, "ActiveFilterText")).Text, "新的学习组");
        layout.Groups.Clear();
        Refresh(window);
        Assert.AreEqual(0, window.ResultsList.Items.Count);
        Assert.AreEqual("study", ((ComboBox)Element(window, "GroupFilterSelector")).SelectedValue);
        StringAssert.Contains(((TextBlock)Element(window, "ActiveFilterText")).Text, "已不存在");
        ((Button)Element(window, "ClearFiltersButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.HasCount(4, Names(window));
    }

    [STATestMethod]
    public void PaginationAndCalculator_PreserveSelectedFilters()
    {
        var (main, window, layout) = CreateWindow();
        var items = Field<Dictionary<string, string>>(main, "_desktopItems");
        for (int i = 0; i < 80; i++)
        {
            string name = $"note-{i:D3}.txt";
            items[name] = @"C:\Desktop\" + name;
            layout.ItemTags[name] = ["完整 空格标签"];
        }
        Refresh(window);
        Select(window, "TagFilterSelector", "完整 空格标签");
        Assert.AreEqual("已显示 50 / 共 80 项", window.ResultCountText.Text);
        var root = (Grid)window.Content;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        Measure(root, 588, 388);
        window.ResultsList.SelectedIndex = 8;
        var scroll = Descendants(window.ResultsList).OfType<ScrollViewer>().First();
        scroll.ScrollToVerticalOffset(30);
        Measure(root, 588, 388);
        double offset = scroll.VerticalOffset;
        Assert.IsTrue(offset > 0);
        ((Button)Element(window, "LoadMoreButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Measure(root, 588, 388);
        Assert.AreEqual(80, window.ResultsList.Items.Count);
        Assert.AreEqual(offset, scroll.VerticalOffset, 0.01);
        Assert.AreEqual("note-008.txt", window.ResultsList.SelectedItem.GetType().GetProperty("DisplayName")!.GetValue(window.ResultsList.SelectedItem));
        window.QueryBox.Text = "=1+1";
        Assert.IsFalse(Element(window, "FilterButton").IsEnabled);
        window.QueryBox.Text = string.Empty;
        Assert.AreEqual("已显示 50 / 共 80 项", window.ResultCountText.Text);
        Assert.AreEqual("完整 空格标签", ((ComboBox)Element(window, "TagFilterSelector")).SelectedValue);
    }

    [TestMethod]
    [DataRow(true, false, true)]
    [DataRow(true, true, false)]
    [DataRow(false, false, false)]
    public void EscapePolicy_DismissesPopupOnlyAfterItsSelectorIsClosed(bool popupOpen, bool selectorOpen, bool expected)
    {
        Assert.AreEqual(expected, DesktopSearchWindow.ShouldDismissFilters(System.Windows.Input.Key.Escape, popupOpen, selectorOpen));
        Assert.IsFalse(DesktopSearchWindow.ShouldDismissFilters(System.Windows.Input.Key.Enter, popupOpen, selectorOpen));
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }

    internal static (MainWindow Main, DesktopSearchWindow Window, AppLayoutData Layout) CreateWindow()
    {
        var main = new MainWindow(startQuietly: false);
        var items = Field<Dictionary<string, string>>(main, "_desktopItems");
        var types = Field<Dictionary<string, DesktopCategoryDefinition>>(main, "_desktopCategories");
        var layout = Field<AppLayoutData>(main, "_appLayout");
        items.Clear();
        types.Clear();
        layout.Groups.Clear();
        layout.ItemTags.Clear();
        foreach (string name in new[] { "作业.txt", "作业.png", "作业待处理.txt", "私人.txt" })
        {
            items[name] = @"C:\Desktop\" + name;
            types[name] = name.EndsWith("png") ? new("images", "图片", 1) : new("documents", "文档", 2);
            if (!name.Contains("待处理")) layout.ItemTags[name] = ["待处理"];
        }
        layout.Groups.Add(new GroupInfo { Id = "study", Name = "学习", ItemNames = ["作业.txt", "作业.png", "作业待处理.txt"] });
        // Pending metadata is set through the same inbox model used by the production index cache.
        foreach (string name in items.Keys.Where(name => name.StartsWith("作业")))
            layout.InboxItems[name] = new InboxItemInfo();
        return (main, new DesktopSearchWindow(main, _ => { }), layout);
    }

    [STATestMethod]
    public void SameNamedGroups_RemainSeparatelySelectable_AndRemovedTagCanReturn()
    {
        var (_, window, layout) = CreateWindow();
        layout.Groups.Add(new GroupInfo { Id = "private", Name = "学习", ItemNames = ["私人.txt"] });
        Refresh(window);
        var group = (ComboBox)Element(window, "GroupFilterSelector");
        var labels = group.Items.Cast<object>().Skip(1).Select(item => item.GetType().GetProperty("Display")!.GetValue(item)).ToArray();
        Assert.AreEqual(2, labels.Distinct().Count());
        Select(window, "GroupFilterSelector", "private");
        Select(window, "TagFilterSelector", "待处理");
        CollectionAssert.AreEqual(new[] { "私人.txt" }, Names(window));
        layout.ItemTags.Clear();
        Refresh(window);
        Assert.AreEqual(0, window.ResultsList.Items.Count);
        Assert.AreEqual("待处理", ((ComboBox)Element(window, "TagFilterSelector")).SelectedValue);
        layout.ItemTags["私人.txt"] = ["待处理"];
        Refresh(window);
        CollectionAssert.AreEqual(new[] { "私人.txt" }, Names(window));
        Assert.IsFalse(((TextBlock)Element(window, "ActiveFilterText")).Text.Contains("已不存在"));
    }

    [STATestMethod]
    [DataRow(620d, 420d, false)]
    [DataRow(620d, 420d, true)]
    [DataRow(760d, 520d, false)]
    public void ActiveLongFilters_KeepSummaryClearActionAndResultsUsable(double width, double height, bool feedback)
    {
        var (main, window, layout) = CreateWindow();
        string longName = string.Concat(Enumerable.Repeat("很长的学习资料名称", 12));
        layout.Groups[0].Name = longName;
        layout.ItemTags["作业.txt"] = [longName];
        Refresh(window);
        Select(window, "GroupFilterSelector", "study");
        Select(window, "TagFilterSelector", longName);
        if (feedback)
        {
            typeof(MainWindow).GetField("_organizerPaused", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, true);
            typeof(DesktopSearchWindow).GetMethod("Locate_Click", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [window, new RoutedEventArgs()]);
        }
        var root = (Grid)window.Content;
        root.Background = Brushes.White;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        Measure(root, width - 32, height - 32);
        Assert.IsTrue(window.ResultsList.ActualHeight >= 80, $"results height: {window.ResultsList.ActualHeight}");
        foreach (string name in new[] { "FilterButton", "ClearFiltersButton", "ActiveFilterText", "ViewSelector", "QueryBox" })
            Inside(Element(window, name), root);
        Assert.IsTrue(window.QueryBox.ActualWidth >= 180);
        Assert.IsTrue(Element(window, "ActiveFilterText").ActualWidth >= 150);
        SaveRender(root, $"filters-{width}-{height}-{feedback}.png");
        var popup = (System.Windows.Controls.Primitives.Popup)window.FindName("FilterPopup");
        var popupContent = (Border)popup.Child;
        popup.Child = null; // Measure the real popup content without creating a native popup window.
        using var popupSource = new FocusCountdownUiTests.OffscreenSource(popupContent);
        Measure(popupContent, 320, 360);
        foreach (string name in new[] { "TypeFilterSelector", "GroupFilterSelector", "TagFilterSelector", "ClearPopupFiltersButton" })
            Inside(Element(window, name), popupContent);
        SaveRender(popupContent, $"popup-{width}-{feedback}.png");
    }

    private static void Measure(FrameworkElement root, double width, double height)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= root.ActualWidth + 0.1 && bounds.Bottom <= root.ActualHeight + 0.1,
            $"{element.Name}: {bounds}; root: {root.RenderSize}");
    }

    private static void SaveRender(FrameworkElement root, string name)
    {
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_FILTER_RENDER_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth + root.Margin.Left + root.Margin.Right),
            (int)Math.Ceiling(root.ActualHeight + root.Margin.Top + root.Margin.Bottom), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(directory, name));
        encoder.Save(stream);
    }

    internal static T Field<T>(object instance, string name) => (T)instance.GetType()
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
    internal static void Refresh(DesktopSearchWindow window) => typeof(DesktopSearchWindow)
        .GetMethod("RefreshResults", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null);
    internal static FrameworkElement Element(DesktopSearchWindow window, string name)
    {
        Assert.IsInstanceOfType<FrameworkElement>(window.FindName(name), $"缺少可视筛选控件：{name}");
        return (FrameworkElement)window.FindName(name);
    }
    internal static void Select(DesktopSearchWindow window, string name, string value)
    {
        var selector = (ComboBox)Element(window, name);
        selector.SelectedValue = value;
        Assert.AreEqual(value, selector.SelectedValue, $"筛选值必须来自完整快照：{value}");
    }
    internal static string[] Names(DesktopSearchWindow window) => window.ResultsList.Items.Cast<object>()
        .Select(item => (string)item.GetType().GetProperty("DisplayName")!.GetValue(item)!).ToArray();
}
