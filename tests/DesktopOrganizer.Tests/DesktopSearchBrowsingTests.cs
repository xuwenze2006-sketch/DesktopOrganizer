using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchBrowsingTests
{
    [STATestMethod]
    public void InitialResults_ReportAllMatchesAndMakeTheRemainderReachable()
    {
        var (_, window, _) = CreateWindow(73);
        Assert.AreEqual(50, window.ResultsList.Items.Count);
        Assert.AreEqual("已显示 50 / 共 73 项", window.ResultCountText.Text);
        LoadMore(window);
        Assert.AreEqual(73, window.ResultsList.Items.Count);
        Assert.AreEqual("共 73 项", window.ResultCountText.Text);
        CollectionAssert.AreEqual(Enumerable.Range(0, 73).Select(Name).ToArray(), Names(window));
    }

    [STATestMethod]
    public void RepeatedLoading_KeepsSelectionAndExposesEveryResultExactlyOnce()
    {
        var (_, window, _) = CreateWindow(123);
        window.QueryBox.Text = "item";
        object? source = window.ResultsList.ItemsSource;
        window.ResultsList.SelectedIndex = 42;
        LoadMore(window);
        Assert.AreEqual(100, window.ResultsList.Items.Count);
        Assert.AreEqual(Name(42), SelectedName(window));
        Assert.AreSame(source, window.ResultsList.ItemsSource);
        window.ResultsList.SelectedIndex = 98;
        LoadMore(window);
        Assert.AreEqual(Name(98), SelectedName(window));
        CollectionAssert.AreEqual(Enumerable.Range(0, 123).Select(Name).ToArray(), Names(window));
        Assert.AreEqual(Visibility.Collapsed, MoreButton(window).Visibility);
        Assert.IsFalse(MoreButton(window).IsEnabled);
    }

    [STATestMethod]
    public void LoadingAfterSnapshotChanges_ReplacesCurrentPrefixWithoutDuplicates()
    {
        var (_, window, items) = CreateWindow(123);
        window.ResultsList.SelectedIndex = 42;
        items.Remove(Name(1));
        items.Remove(Name(2));
        items.Add("000-new.txt", @"C:\Desktop\000-new.txt");
        LoadMore(window);
        Assert.AreEqual("已显示 100 / 共 122 项", window.ResultCountText.Text);
        CollectionAssert.AreEqual(items.Keys.Order(StringComparer.OrdinalIgnoreCase).Take(100).ToArray(), Names(window));
        Assert.AreEqual(Name(42), SelectedName(window));
        items.Clear();
        LoadMore(window);
        Assert.AreEqual("共 0 项", window.ResultCountText.Text);
        Assert.AreEqual(0, window.ResultsList.Items.Count);
        Assert.IsFalse(window.ResultActionPanel.IsEnabled);
        Assert.IsFalse(MoreButton(window).IsEnabled);
    }

    [STATestMethod]
    public void QueryAndViewChanges_ResetExpandedRangeAndKeepAccurateCounts()
    {
        var (main, window, _) = CreateWindow(123);
        LoadMore(window);
        window.QueryBox.Text = "item-000";
        Assert.AreEqual("已显示 50 / 共 100 项", window.ResultCountText.Text);
        LoadMore(window);
        Assert.AreEqual(100, window.ResultsList.Items.Count);
        var layout = (AppLayoutData)typeof(MainWindow).GetField("_appLayout",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        layout.Groups.Add(new GroupInfo { Id = "group", Name = "已分类", ItemNames = [Name(0), Name(1)] });
        window.ViewSelector.SelectedIndex = 1;
        // The unshown window is not IsLoaded; exercise the same refresh called by its view event.
        Invoke(window, "RefreshResults");
        Assert.AreEqual("已显示 50 / 共 98 项", window.ResultCountText.Text);
        Assert.AreEqual(Name(2), Names(window)[0]);
        window.QueryBox.Text = "not found";
        Assert.AreEqual("共 0 项", window.ResultCountText.Text);
        Assert.AreEqual(Visibility.Collapsed, MoreButton(window).Visibility);
    }

    [STATestMethod]
    public void CalculatorRoundTrip_HidesPagingAndReturnsToFirstBatch()
    {
        var (_, window, _) = CreateWindow(123);
        LoadMore(window);
        window.QueryBox.Text = "=1+1";
        Assert.AreEqual(Visibility.Collapsed, ((FrameworkElement)window.FindName("ResultPagingPanel")).Visibility);
        Assert.AreEqual(Visibility.Collapsed, MoreButton(window).Visibility);
        Assert.AreEqual(0, window.ResultsList.Items.Count);
        window.QueryBox.Text = string.Empty;
        Assert.AreEqual("已显示 50 / 共 123 项", window.ResultCountText.Text);
        Assert.AreEqual(50, window.ResultsList.Items.Count);
    }

    [STATestMethod]
    [DataRow(620d, 420d, false, false)]
    [DataRow(760d, 520d, false, false)]
    [DataRow(620d, 420d, true, false)]
    [DataRow(620d, 420d, false, true)]
    public void Loading_PreservesSettledViewportAndKeepsControlsInsideWindow(double width, double height, bool feedback, bool tagged)
    {
        var (main, window, _) = CreateWindow(123);
        var layout = (AppLayoutData)typeof(MainWindow).GetField("_appLayout",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        if (tagged)
        {
            for (int i = 0; i < 123; i++) layout.ItemTags[Name(i)] = ["工作"];
            window.QueryBox.Text = "item";
        }
        var root = (Grid)window.Content;
        root.Background = Brushes.White;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        window.ResultsList.SelectedIndex = 5;
        if (feedback)
        {
            typeof(MainWindow).GetField("_organizerPaused", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(main, true);
            Invoke(window, "Locate_Click", window, new RoutedEventArgs());
        }
        Layout(root, width, height);
        Assert.IsGreaterThanOrEqualTo(80d, window.ResultsList.ActualHeight);
        AssertInside(MoreButton(window), root);
        AssertInside(window.ResultActionPanel, root);
        var scroll = Descendants(window.ResultsList).OfType<ScrollViewer>().First();
        scroll.ScrollToVerticalOffset(30);
        Layout(root, width, height);
        double offset = scroll.VerticalOffset;
        Assert.IsGreaterThan(0d, offset);
        if (tagged) layout.ItemTags[Name(30)] = ["已更新"];
        LoadMore(window);
        Layout(root, width, height);
        Assert.AreEqual(offset, scroll.VerticalOffset, 0.01, "处理布局和排队事件后仍应停留在原浏览位置。");
        Assert.AreEqual(Name(5), SelectedName(window));
        Assert.IsLessThan(window.ResultsList.Items.Count,
            Descendants(window.ResultsList).OfType<ListBoxItem>().Count(), "只创建可见行容器。");
        AssertInside(MoreButton(window), root);
        if (tagged)
        {
            object updated = window.ResultsList.Items[30];
            StringAssert.Contains((string)updated.GetType().GetProperty("Summary")!.GetValue(updated)!, "已更新");
        }
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_SEARCH_RENDER_DIR");
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(directory, $"search-{width}-{height}-{feedback}-{tagged}.png"));
            encoder.Save(stream);
        }
        bool focused = MoreButton(window).Focus();
        Console.WriteLine($"Offscreen keyboard focus available before final batch: {focused}");
        LoadMore(window);
        Layout(root, width, height);
        Assert.AreEqual(123, window.ResultsList.Items.Count);
        Assert.AreEqual(offset, scroll.VerticalOffset, 0.01);
        Assert.AreEqual(Name(5), SelectedName(window));
        Assert.AreEqual(Visibility.Collapsed, MoreButton(window).Visibility);
        if (focused) Assert.IsTrue(window.ResultsList.IsKeyboardFocusWithin);
    }

    private static void Layout(Grid root, double width, double height)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            root.Measure(new Size(width - 32, height - 32));
            root.Arrange(new Rect(0, 0, width - 32, height - 32));
            root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
    }

    private static void AssertInside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(bounds.Left >= 0 && bounds.Top >= 0 && bounds.Right <= root.ActualWidth + 0.1 &&
            bounds.Bottom <= root.ActualHeight + 0.1, $"{element.Name}: {bounds}, root {root.RenderSize}");
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child)) yield return descendant;
        }
    }

    private static void Invoke(DesktopSearchWindow window, string method, params object[] arguments) =>
        typeof(DesktopSearchWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, arguments);

    private static string SelectedName(DesktopSearchWindow window) =>
        (string)window.ResultsList.SelectedItem.GetType().GetProperty("DisplayName")!.GetValue(window.ResultsList.SelectedItem)!;

    private static Button MoreButton(DesktopSearchWindow window) => (Button)window.FindName("LoadMoreButton");

    [TestMethod]
    [DataRow("name")]
    [DataRow("tags")]
    [DataRow("group")]
    [DataRow("type")]
    [DataRow("multi")]
    [DataRow("none")]
    public void TopResults_AllocationDoesNotGrowWithEveryMatchingItem(string field)
    {
        long small = MeasureSearchAllocation(1000, field);
        long large = MeasureSearchAllocation(10000, field);
        Console.WriteLine($"TOP50 {field} allocations: 1000={small}; 10000={large}");
        Assert.IsLessThan(100_000L, large);
        Assert.IsLessThan(20_000L, large - small, "只返回前50项，不应为每个命中分配评分对象与排序数组。");
    }

    private static long MeasureSearchAllocation(int count, string field)
    {
        var items = Enumerable.Range(0, count).ToDictionary(Name, i => @"C:\Desktop\" + Name(i));
        var metadata = field is "tags" or "multi"
            ? items.Keys.ToDictionary(name => name, _ => new DesktopSearchItemMetadata(["needle"]))
            : new Dictionary<string, DesktopSearchItemMetadata>();
        var categories = field == "type"
            ? items.Keys.ToDictionary(name => name, _ => new DesktopCategoryDefinition("needle", "文档", 0))
            : new Dictionary<string, DesktopCategoryDefinition>();
        GroupInfo[] groups = field == "group" ? [new GroupInfo { Id = "group", Name = "needle", ItemNames = items.Keys.ToList() }] : [];
        var index = DesktopSearchIndex.Build(items, categories, groups, metadata);
        var request = new DesktopSearchRequest(field switch { "name" => "item", "multi" => "item needle", _ => "needle" },
            DesktopSmartView.All, DateTimeOffset.UtcNow);
        for (int i = 0; i < 3; i++) index.Search(request);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++) Assert.HasCount(field == "none" ? 0 : 50, index.Search(request));
        return (GC.GetAllocatedBytesForCurrentThread() - before) / 5;
    }

    private static (MainWindow Main, DesktopSearchWindow Window, Dictionary<string, string> Items) CreateWindow(int count)
    {
        var main = new MainWindow(startQuietly: false);
        var items = (Dictionary<string, string>)typeof(MainWindow).GetField("_desktopItems",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
        items.Clear();
        for (int i = 0; i < count; i++) items.Add(Name(i), @"C:\Desktop\" + Name(i));
        return (main, new DesktopSearchWindow(main, _ => { }), items);
    }

    private static string Name(int index) => $"item-{index:D5}.txt";
    private static string[] Names(DesktopSearchWindow window) => window.ResultsList.Items.Cast<object>()
        .Select(item => (string)item.GetType().GetProperty("DisplayName")!.GetValue(item)!).ToArray();

    private static void LoadMore(DesktopSearchWindow window)
    {
        var button = window.FindName("LoadMoreButton") as Button;
        Assert.IsNotNull(button, "搜索结果必须提供继续浏览入口。");
        Assert.IsTrue(button.IsEnabled);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}
