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
        if (scale == 1 && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DESKTOPORGANIZER_DIALOG_QA_DIR")))
            SaveNormalPreviews();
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
                    var inputHost = (ScrollViewer)window.QueryBox.Template.FindName("PART_ContentHost", window.QueryBox);
                    Assert.IsTrue(inputHost.ViewportHeight >= window.QueryBox.FontSize,
                        $"查询文字与光标必须具有完整行高，实际视口：{inputHost.ViewportHeight}");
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
                    Assert.AreEqual("共 3 项", window.InboxCountText.Text);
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
            // Long names are now a single-line title; use actual multiline detail
            // content to exercise the independently scrollable summary region.
            window.PreviewText.Text += "\n" + string.Join("\n", Enumerable.Range(1, 14)
                .Select(index => $"分组 {index}：课程笔记和本周作业会恢复到保存的位置。"));
            foreach (Size size in new[] { new Size(600, 360), new Size(710, 430) })
                WithLayout(window, size, scale, root =>
                {
                    Assert.IsTrue(window.WorkspaceList.ActualHeight >= 50);
                    foreach (string name in new[] { "WorkspaceList", "CreateWorkspaceButton", "ActivateWorkspaceButton", "DuplicateWorkspaceButton", "OverwriteWorkspaceButton", "RenameWorkspaceButton", "DeleteWorkspaceButton" })
                        Inside((FrameworkElement)window.FindName(name), root);
                    var title = (TextBlock)window.FindName("SelectedSnapshotNameText");
                    Assert.AreEqual(TextTrimming.CharacterEllipsis, title.TextTrimming);
                    Assert.AreEqual(new string('长', 120), title.ToolTip);
                    var scroll = Ancestors(window.PreviewText).OfType<ScrollViewer>().Single();
                    Assert.IsTrue(scroll.ScrollableHeight > 0, $"长摘要须滚动；viewport={scroll.ViewportHeight}, extent={scroll.ExtentHeight}, text={window.PreviewText.Text.Length}, render={window.PreviewText.RenderSize}");
                    Assert.IsTrue(Bounds(window.CreateWorkspaceButton, root).Bottom <= Bounds(window.DuplicateWorkspaceButton, root).Top);
                    Assert.IsNotNull(window.ActivateWorkspaceButton.FocusVisualStyle);
                });
        }
        finally { main.DisposeFocusCountdown(); }
    }

    private static void WithLayout(Window window, Size windowSize, double scale, Action<FrameworkElement> verify, string? previewName = null)
    {
        var root = (FrameworkElement)window.Content;
        Thickness margin = root.Margin;
        double originalWidth = root.Width, originalHeight = root.Height;
        System.Windows.Documents.TextElement.SetFontFamily(root, window.FontFamily);
        System.Windows.Documents.TextElement.SetFontSize(root, window.FontSize);
        System.Windows.Documents.TextElement.SetForeground(root, window.Foreground);
        root.Margin = new Thickness(0);
        try
        {
            using var source = new FocusCountdownUiTests.OffscreenSource(root);
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            // Reserve native window borders/caption, then honor the actual content inset.
            var contentSize = new Size(windowSize.Width - 16 - margin.Left - margin.Right,
                windowSize.Height - 40 - margin.Top - margin.Bottom);
            root.Width = contentSize.Width;
            root.Height = contentSize.Height;
            root.Measure(contentSize);
            root.Arrange(new Rect(new Point(), contentSize));
            root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
            Assert.AreEqual(contentSize.Width, root.ActualWidth, 1, "离屏内容宽度必须对应目标窗口");
            Assert.AreEqual(contentSize.Height, root.ActualHeight, 1, "离屏内容高度必须对应目标窗口");
            verify(root);
            SaveRender(window, root, windowSize, scale, margin, previewName);
        }
        finally { root.Width = originalWidth; root.Height = originalHeight; root.Margin = margin; }
    }

    private static void SaveRender(Window window, FrameworkElement root, Size size, double scale, Thickness margin, string? previewName = null)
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
        var outerSize = new Size(root.ActualWidth + margin.Left + margin.Right, root.ActualHeight + margin.Top + margin.Bottom);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(outerSize.Width * scale),
            (int)Math.Ceiling(outerSize.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (DrawingContext drawing = backdrop.RenderOpen())
        {
            drawing.DrawRectangle(window.Background ?? Brushes.White, null, new Rect(outerSize));
            drawing.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top }, null, new Rect(new Point(margin.Left, margin.Top), root.RenderSize));
        }
        bitmap.Render(backdrop);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        string name = previewName ?? FormattableString.Invariant($"{window.GetType().Name}-{state}-{size.Width}x{size.Height}-{scale}.png");
        using var output = File.Create(Path.Combine(directory, name));
        encoder.Save(output);
    }

    private static void SaveNormalPreviews()
    {
        // Representative display-only fixtures, separate from long-text stress cases.
        // These windows are never shown and their default stores are in memory.
        var (main, search, layout) = DesktopSearchFilterFlowTests.CreateWindow();
        try
        {
            search.QueryBox.Text = "作业";
            WithLayout(search, new Size(760, 520), 1, _ => { }, "normal-search.png");

            layout.InboxItems.Clear();
            layout.Groups.Clear();
            layout.ItemTags.Clear();
            var desktopItems = Field<Dictionary<string, string>>(main, "_desktopItems");
            desktopItems.Clear();
            layout.Groups.Add(new GroupInfo { Id = "course", Name = "课程资料" });
            foreach (var (name, reason) in new[]
            {
                ("计算物理·第五周作业.pdf", "PDF 文档，建议归入课程资料。"),
                ("读书笔记.docx", "文字文档，等待确认分类。"),
                ("课程时间表.png", "图片文件，可以归入学习资料。")
            })
            {
                desktopItems[name] = @"C:\Desktop\" + name;
                layout.InboxItems[name] = new InboxItemInfo
                {
                    SuggestedCategoryName = name.EndsWith("png") ? "图片" : "文档",
                    MatchReason = reason,
                    ReviewState = InboxReviewState.Pending
                };
            }
            layout.ItemTags["计算物理·第五周作业.pdf"] = ["课程", "本周"];
            var inbox = new InboxWindow(main);
            WithLayout(inbox, new Size(760, 570), 1, _ => { }, "normal-inbox.png");

            layout.Workspaces.Clear();
            layout.Workspaces.Add(new WorkspaceProfileInfo
            {
                Id = "daily", Name = "日常桌面", UpdatedUtc = new DateTime(2026, 10, 25, 1, 30, 0, DateTimeKind.Utc)
            });
            layout.Workspaces.Add(new WorkspaceProfileInfo
            {
                Id = "study", Name = "学习专注", UpdatedUtc = new DateTime(2026, 10, 25, 2, 0, 0, DateTimeKind.Utc),
                Layout = new WorkspaceLayoutState { Groups = [new GroupInfo { Name = "课程资料" }, new GroupInfo { Name = "本周作业" }] }
            });
            layout.ActiveWorkspaceId = "daily";
            var workspace = new WorkspaceManagerWindow(main);
            workspace.WorkspaceList.SelectedIndex = 1;
            WithLayout(workspace, new Size(710, 430), 1, _ => { }, "normal-workspaces.png");
        }
        finally { main.DisposeFocusCountdown(); }
    }

    private static Rect Bounds(FrameworkElement element, Visual root) =>
        element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));

    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = Bounds(element, root);
        // Parent and child layout rounding may differ by one physical pixel.
        DpiScale dpi = VisualTreeHelper.GetDpi(root);
        double toleranceX = 1 / dpi.DpiScaleX + 0.01;
        double toleranceY = 1 / dpi.DpiScaleY + 0.01;
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -toleranceX && bounds.Top >= -toleranceY &&
                      bounds.Right <= root.ActualWidth + toleranceX && bounds.Bottom <= root.ActualHeight + toleranceY,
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
