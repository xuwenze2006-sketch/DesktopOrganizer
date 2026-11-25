using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAgendaViewTests
{
    private static readonly DateOnly Day = new(2026, 11, 25);

    [STATestMethod]
    public void EmptyDayKeepsOnePlanningActionAndDistinguishesAnUnreadablePlan()
    {
        var view = new DesktopAgendaView();
        view.Render(new DesktopAgendaSnapshot(Day, [], null));
        Assert.AreEqual("安排今天", view.OpenPlanButton.Content);
        Assert.AreEqual(Visibility.Collapsed, view.AgendaRows.Visibility);
        StringAssert.Contains(view.AgendaNote.Text, "还没有安排");
        StringAssert.Contains(view.DayLabel.Text, "11月25日");
        int opens = 0;
        view.OpenPlanRequested += () => opens++;
        view.OpenPlanButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(1, opens);

        view.Render(new DesktopAgendaSnapshot(Day.AddDays(1), [], "今日计划暂时无法读取。"));
        Assert.AreEqual("查看计划", view.OpenPlanButton.Content);
        Assert.AreEqual("今日计划暂时无法读取。", view.AgendaNote.Text);
        StringAssert.Contains(view.DayLabel.Text, "11月26日");
    }

    [STATestMethod]
    public void AllDayOpensInTheCardAndRefreshPreservesItsScrollUntilTheDayChanges()
    {
        var view = new DesktopAgendaView();
        var all = Enumerable.Range(0, 12).Select(i =>
            new DesktopAgendaRow($"{8 + i:00}:00–{8 + i:00}:25", $"任务 {i + 1}", "待开始", false)).ToArray();
        var snapshot = new DesktopAgendaSnapshot(Day, all[4..7], null) { AllRows = all };
        view.Render(snapshot);
        using var source = new FocusCountdownUiTests.OffscreenSource(view);
        Layout(view);
        Assert.AreEqual("展开全天（12 项）", view.ExpandDayButton.Content);
        Assert.AreEqual(3, view.AgendaRows.Items.Count);

        view.ExpandDayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(view);
        Assert.AreEqual("收起", view.ExpandDayButton.Content);
        CollectionAssert.AreEqual(all, view.AgendaRows.Items.Cast<DesktopAgendaRow>().ToArray());
        Assert.IsTrue(view.AgendaScroll.ScrollableHeight > 0);
        Assert.IsTrue(view.AgendaScroll.ActualHeight <= view.AgendaScroll.MaxHeight);
        view.AgendaScroll.ScrollToBottom();
        Layout(view);
        double bottom = view.AgendaScroll.VerticalOffset;
        Assert.IsTrue(bottom > 0);
        var sourceBeforeRefresh = view.AgendaRows.ItemsSource;
        view.Render(snapshot with { AllRows = all.ToArray(), Note = "有一份草稿等待应用。" });
        Layout(view);
        Assert.AreSame(sourceBeforeRefresh, view.AgendaRows.ItemsSource);
        Assert.AreEqual(bottom, view.AgendaScroll.VerticalOffset);

        view.ExpandDayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(3, view.AgendaRows.Items.Count);
        view.ExpandDayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        view.Render(snapshot with { Date = Day.AddDays(1) });
        Layout(view);
        Assert.AreEqual(3, view.AgendaRows.Items.Count);
        Assert.AreEqual(0d, view.AgendaScroll.VerticalOffset);
        view.ExpandDayButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        view.Render(new DesktopAgendaSnapshot(Day.AddDays(1), [all[0]], null) { AllRows = [all[0]] });
        Assert.AreEqual(1, view.AgendaRows.Items.Count);
        Assert.AreEqual(Visibility.Collapsed, view.ExpandDayButton.Visibility);
    }

    [STATestMethod]
    public void CurrentRowIsDistinctAndLongTitlesLeaveTimeStatusAndActionVisible()
    {
        var view = new DesktopAgendaView();
        DesktopAgendaRow[] today =
        [
            new DesktopAgendaRow("14:00–14:25", "英语听力跟读", "专注中", true),
            new DesktopAgendaRow("14:25–14:30", "喝水，歇一会儿", "休息", false),
            new DesktopAgendaRow("14:30–14:55", "整理量子力学课堂笔记与例题", "待开始", false),
            new DesktopAgendaRow("14:55–15:00", "休息", "休息", false),
            new DesktopAgendaRow("15:00–15:25", "复习上午的错题", "待开始", false)
        ];
        var snapshot = new DesktopAgendaSnapshot(Day, today[..3], null) { AllRows = today };
        view.Render(snapshot);
        using var source = new FocusCountdownUiTests.OffscreenSource(view);
        Layout(view);
        Assert.AreEqual("查看计划", view.OpenPlanButton.Content);
        Assert.AreEqual(Visibility.Collapsed, view.AgendaNote.Visibility);
        Assert.IsNotNull(RowPart<Border>(0, "RowSurface").Background);
        Assert.IsNull(RowPart<Border>(1, "RowSurface").Background);
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_AGENDA_QA") == "1") SavePreview(view);

        view.MaxWidth = 240;
        Layout(view);
        var title = RowPart<TextBlock>(2, "RowTitle");
        Assert.AreEqual(TextTrimming.CharacterEllipsis, title.TextTrimming);
        Assert.AreEqual(snapshot.Rows[2].Title, title.ToolTip);
        Assert.IsTrue(title.ActualWidth > 0);
        foreach (var element in new FrameworkElement[] { title, RowPart<TextBlock>(2, "RowStatus"), view.OpenPlanButton })
        {
            var bounds = element.TransformToAncestor(view).TransformBounds(new Rect(element.RenderSize));
            Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && new Rect(view.RenderSize).Contains(bounds), element.Name);
        }

        T RowPart<T>(int index, string name) where T : FrameworkElement
        {
            var presenter = (ContentPresenter)view.AgendaRows.ItemContainerGenerator.ContainerFromIndex(index);
            return (T)view.AgendaRows.ItemTemplate.FindName(name, presenter);
        }
    }

    [STATestMethod]
    public void LateStartGuidanceKeepsTheTimelineVisibleAndClearsAnExpiredAction()
    {
        var view = new DesktopAgendaView();
        view.Render(new DesktopAgendaSnapshot(Day, [
            new DesktopAgendaRow("14:00–14:25", "英语听力跟读", "当前时段", true),
            new DesktopAgendaRow("14:25–14:30", "喝水，歇一会儿", "休息", false),
            new DesktopAgendaRow("14:30–14:55", "复习课堂笔记", "待开始", false)], null));
        using var source = new FocusCountdownUiTests.OffscreenSource(view);
        var timeline = view.AgendaRows.ItemsSource;
        int starts = 0;
        view.StartSuggestedRequested += () => starts++;
        Assert.AreEqual(Visibility.Collapsed, view.GuidancePanel.Visibility);

        var block = new StudyBlock("listening", "英语听力跟读", 840, 25);
        var suggestion = new StudyRecommendation(Day, block, 12, true, 1);
        var advice = StudyRecommendationText.Guidance(suggestion);
        view.RenderGuidance(advice, StudyRecommendationText.StartLabel(suggestion));
        Layout(view);
        Assert.AreEqual(advice, view.GuidanceText.Text);
        Assert.AreEqual("开始专注 · 12 分钟", view.StartSuggestedButton.Content);
        Assert.AreEqual("查看计划", view.OpenPlanButton.Content);
        Assert.IsTrue(view.StartSuggestedButton.IsVisible);
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_RENDER_AGENDA_QA") == "1")
            SavePreview(view, "desktop-agenda-guidance.png");

        view.MaxWidth = 240;
        Layout(view);
        foreach (var part in new FrameworkElement[] { view.GuidanceText, view.StartSuggestedButton, view.AgendaRows })
        {
            var bounds = part.TransformToAncestor(view).TransformBounds(new Rect(part.RenderSize));
            Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && new Rect(view.RenderSize).Contains(bounds), part.Name);
        }
        view.StartSuggestedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(1, starts);

        view.RenderGuidance("休息一下，14:30 继续。", null);
        Layout(view);
        Assert.IsTrue(view.GuidanceText.IsVisible);
        Assert.AreEqual(Visibility.Collapsed, view.StartSuggestedButton.Visibility);
        view.StartSuggestedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(1, starts);
        view.RenderGuidance(null, null);
        Assert.AreEqual(Visibility.Collapsed, view.GuidancePanel.Visibility);
        Assert.AreSame(timeline, view.AgendaRows.ItemsSource);
    }

    private static void Layout(FrameworkElement view)
    {
        view.Measure(new Size(400, 400));
        view.Arrange(new Rect(view.DesiredSize));
        view.UpdateLayout();
    }

    private static void SavePreview(DesktopAgendaView view, string name = "desktop-agenda.png")
    {
        const double scale = 1.5;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth * scale), (int)Math.Ceiling(view.ActualHeight * scale),
            96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(view);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var directory = Directory.CreateDirectory(Path.Combine(TestProjectFiles.Root, "artifacts", "desktop-agenda", "render"));
        using var stream = File.Create(Path.Combine(directory.FullName, name));
        encoder.Save(stream);
    }
}
