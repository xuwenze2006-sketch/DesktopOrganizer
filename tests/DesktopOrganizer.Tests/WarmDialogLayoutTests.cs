using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class WarmDialogLayoutTests
{
    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void Search_RealControlsKeepQueryResultsAndActionsInsideMinimumAndDefaultSize(double scale)
    {
        var (main, window, layout) = DesktopSearchFilterFlowTests.CreateWindow();
        try
        {
            window.QueryBox.Text = "不会匹配的很长关键词及完整标签";
            DesktopSearchFilterFlowTests.Select(window, "TagFilterSelector", "待处理");
            foreach (Size size in new[] { new Size(620, 420), new Size(760, 520) })
            {
                WithLayout(window, size, scale, root =>
                {
                    Assert.AreEqual(Visibility.Visible, window.EmptyResultsCard.Visibility);
                    Assert.IsTrue(window.ResultsList.ActualHeight >= 80, $"结果区高度：{window.ResultsList.ActualHeight}");
                    foreach (string name in new[] { "QueryBox", "ViewSelector", "FilterButton", "ActiveFilterText", "ClearFiltersButton", "EmptyResultsCard", "ClearEmptyFiltersButton", "LocateButton", "CopyPathButton", "ResultCountText" })
                        Inside((FrameworkElement)window.FindName(name), root);
                    Assert.IsTrue(Bounds(window.QueryBox, root).Bottom <= Bounds(window.ActiveFilterPanel, root).Top);
                    Assert.IsTrue(Bounds(window.ActiveFilterPanel, root).Bottom <= Bounds(window.ResultsList, root).Top);
                    Assert.IsNotNull(window.QueryBox.FocusVisualStyle);
                });
            }
            window.ViewSelector.SelectedIndex = 3;
            window.ClearEmptyFiltersButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("不会匹配的很长关键词及完整标签", window.QueryBox.Text);
            Assert.AreEqual(3, window.ViewSelector.SelectedIndex);
            Assert.AreEqual(Visibility.Collapsed, window.ActiveFilterPanel.Visibility);
            window.QueryBox.Text = string.Empty;
            window.ViewSelector.SelectedIndex = 0;
            string longFilter = string.Concat(Enumerable.Repeat("很长的学习资料名称", 12));
            layout.Groups[0].Name = longFilter;
            layout.ItemTags["作业.txt"] = [longFilter];
            DesktopSearchFilterFlowTests.Refresh(window);
            DesktopSearchFilterFlowTests.Select(window, "GroupFilterSelector", "study");
            DesktopSearchFilterFlowTests.Select(window, "TagFilterSelector", longFilter);
            window.LocateFeedbackText.Text = "整理已暂停，无法在桌面定位。\n可先打开文件或在资源管理器中查看；要定位，请关闭搜索，点击工具条“继续”，再打开搜索重试。";
            window.LocateFeedbackCard.Visibility = Visibility.Visible;
            WithLayout(window, new Size(620, 420), scale, root =>
            {
                Assert.IsTrue(window.ResultsList.ActualHeight >= 80, $"定位反馈应为结果区保留至少80高：{window.ResultsList.ActualHeight}");
                Inside(window.LocateFeedbackCard, root);
                Inside(window.LocateButton, root);
                Inside(window.CopyPathButton, root);
            });
            window.QueryBox.Text = "= (128 + 36) / 4";
            WithLayout(window, new Size(620, 420), scale, root =>
            {
                Assert.AreEqual(Visibility.Collapsed, window.EmptyResultsCard.Visibility);
                Assert.AreEqual(Visibility.Visible, window.CalculatorCard.Visibility);
                Inside(window.CopyCalculationButton, root);
                Inside(window.CalculatorResultText, root);
            });
        }
        finally { main.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void Inbox_EmptyLongContentAndMultipleSelectionKeepScopedActionsReachable(double scale)
    {
        var main = new MainWindow(startQuietly: false);
        try
        {
            AppLayoutData layout = Field<AppLayoutData>(main, "_appLayout");
            layout.InboxItems.Clear();
            layout.Groups.Clear();
            var empty = new InboxWindow(main);
            WithLayout(empty, new Size(640, 470), scale, root =>
            {
                Assert.AreEqual(Visibility.Visible, empty.EmptyInboxText.Visibility);
                Inside(empty.EmptyInboxText, root);
                Inside(empty.AcceptAllReliableButton, root);
            });
            for (int i = 0; i < 3; i++)
                layout.InboxItems[$"很长的待整理项目名称与材料说明_{new string('长', 50)}_{i}.txt"] = new InboxItemInfo
                {
                    SuggestedCategoryName = "文档",
                    MatchReason = "项目名称与内容来源提供整理建议；需要逐项核对，再决定是否接受。",
                    ReviewState = InboxReviewState.Pending
                };
            layout.Groups.Add(new GroupInfo { Id = "manual", Name = new string('组', 60) });
            var window = new InboxWindow(main);
            window.InboxList.SelectAll();
            Assert.IsFalse(window.AcceptButton.IsEnabled);
            Assert.IsFalse(window.LeaveButton.IsEnabled);
            Assert.IsFalse(window.DeferButton.IsEnabled);
            Assert.IsFalse(window.TagEditorBox.IsEnabled);
            StringAssert.Contains(window.SelectionSummaryText.Text, "单项操作和标签编辑暂不可用");
            foreach (Size size in new[] { new Size(640, 470), new Size(760, 570) })
                WithLayout(window, size, scale, root =>
                {
                    Assert.IsFalse(window.KeyboardHelpExpander.IsExpanded);
                    Assert.IsTrue(window.InboxList.ActualHeight >= 80, $"收件箱高度：{window.InboxList.ActualHeight}");
                    foreach (string name in new[] { "InboxCountText", "SelectionSummaryText", "TagEditorBox", "SaveTagsButton", "DiscardTagsButton", "AcceptButton", "LeaveButton", "DeferButton", "ManualGroupSelector", "MoveToManualGroupButton", "AcceptAllReliableButton" })
                        Inside((FrameworkElement)window.FindName(name), root);
                    Assert.IsTrue(Bounds(window.AcceptButton, root).Bottom < Bounds(window.AcceptAllReliableButton, root).Top);
                });
        }
        finally { main.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void Workspaces_LongSummaryScrollsAndAllActionsStayInsideMinimumAndDefaultSize(double scale)
    {
        var main = new MainWindow(startQuietly: false);
        try
        {
            AppLayoutData layout = Field<AppLayoutData>(main, "_appLayout");
            layout.Workspaces.Clear();
            var empty = new WorkspaceManagerWindow(main);
            WithLayout(empty, new Size(600, 360), scale, root => Inside(empty.CreateWorkspaceButton, root));
            layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "active", Name = new string('当', 80) });
            layout.Workspaces.Add(new WorkspaceProfileInfo { Id = "other", Name = new string('长', 120) });
            layout.ActiveWorkspaceId = "active";
            var window = new WorkspaceManagerWindow(main);
            Assert.IsFalse(window.ActivateWorkspaceButton.IsEnabled);
            window.WorkspaceList.SelectedIndex = 1;
            Assert.IsTrue(window.ActivateWorkspaceButton.IsEnabled);
            foreach (Size size in new[] { new Size(600, 360), new Size(710, 430) })
                WithLayout(window, size, scale, root =>
                {
                    Assert.IsTrue(window.WorkspaceList.ActualHeight >= 50);
                    foreach (string name in new[] { "WorkspaceList", "CreateWorkspaceButton", "ActivateWorkspaceButton", "DuplicateWorkspaceButton", "OverwriteWorkspaceButton", "RenameWorkspaceButton", "DeleteWorkspaceButton" })
                        Inside((FrameworkElement)window.FindName(name), root);
                    var scroll = Ancestors(window.PreviewText).OfType<ScrollViewer>().Single();
                    Assert.IsTrue(scroll.ScrollableHeight > 0, "长摘要须在预览区滚动，不能挤出底部操作。");
                    Assert.IsTrue(Bounds(window.CreateWorkspaceButton, root).Bottom <= Bounds(window.DuplicateWorkspaceButton, root).Top);
                    Assert.IsNotNull(window.ActivateWorkspaceButton.FocusVisualStyle);
                });
        }
        finally { main.DisposeFocusCountdown(); }
    }

    private static void WithLayout(Window window, Size windowSize, double scale, Action<FrameworkElement> verify)
    {
        var root = (FrameworkElement)window.Content;
        root.Margin = new Thickness(0);
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        var contentSize = new Size(windowSize.Width - 32, windowSize.Height - 64);
        root.Measure(contentSize);
        root.Arrange(new Rect(new Point(), contentSize));
        root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        verify(root);
        SaveRender(window, root, windowSize, scale);
    }

    private static void SaveRender(Window window, FrameworkElement root, Size size, double scale)
    {
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_DIALOG_QA_DIR");
        if (string.IsNullOrWhiteSpace(directory)) return;
        Directory.CreateDirectory(directory);
        string state = window switch
        {
            DesktopSearchWindow search when search.CalculatorCard.Visibility == Visibility.Visible => "calculator",
            DesktopSearchWindow search when search.LocateFeedbackCard.Visibility == Visibility.Visible => "feedback",
            DesktopSearchWindow => "empty",
            InboxWindow inbox when inbox.InboxList.Items.Count == 0 => "empty",
            InboxWindow => "multiple",
            WorkspaceManagerWindow workspace when workspace.WorkspaceList.Items.Count == 0 => "empty",
            _ => "long"
        };
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * scale),
            (int)Math.Ceiling(root.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (DrawingContext drawing = backdrop.RenderOpen())
            drawing.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(root.RenderSize));
        bitmap.Render(backdrop);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string name = FormattableString.Invariant($"{window.GetType().Name}-{state}-{size.Width}x{size.Height}-{scale}.png");
        using var output = File.Create(Path.Combine(directory, name));
        encoder.Save(output);
    }

    private static Rect Bounds(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));

    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = Bounds(element, root);
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -0.1 && bounds.Top >= -0.1 &&
                      bounds.Right <= root.ActualWidth + 0.1 && bounds.Bottom <= root.ActualHeight + 0.1,
            $"{element.Name}: {bounds}; available: {root.RenderSize}");
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject child)
    {
        for (DependencyObject? parent = VisualTreeHelper.GetParent(child); parent != null; parent = VisualTreeHelper.GetParent(parent))
            yield return parent;
    }

    private static T Field<T>(MainWindow window, string name) => (T)typeof(MainWindow)
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(window)!;
}
