using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAgendaHostTests
{
    [STATestMethod]
    public void LateArrivalCardRechecksTimeAndStartsOnlyTheDisplayedSlot()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, backgroundLayoutWriter: _ => { }, focusTimeProvider: clock,
            focusWorkspaceStore: new MemoryFocusWorkspaceStore());
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var day = (StudyDayCoordinator)typeof(MainWindow).GetField("_studyDay", fields)!.GetValue(window)!;
        var focus = (FocusWorkspaceController)typeof(MainWindow).GetField("_focusWorkspace", fields)!.GetValue(window)!;
        var card = window.AgendaCard;
        void Invoke(string method) => typeof(MainWindow).GetMethod(method, fields)!.Invoke(window, null);
        void ClickStart() => card.StartSuggestedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        try
        {
            Invoke("InitializeDesktopAgenda");
            var earlier = new StudyBlock("earlier", "背单词", 450, 20);
            var current = new StudyBlock("current", "英语跟读", 480, 25);
            var later = new StudyBlock("later", "错题复习", 505, 15);
            day.ReplaceDraft(day.Current with { Windows = [new(450, 520)], Blocks = [earlier, current, later] });
            Assert.AreEqual(Visibility.Collapsed, card.StartSuggestedButton.Visibility);
            clock.Advance(TimeSpan.FromMinutes(10));
            day.Adopt();
            StringAssert.Contains(card.GuidanceText.Text, current.Title);
            StringAssert.Contains(card.GuidanceText.Text, "1 段");
            StringAssert.Contains(card.StartSuggestedButton.Content.ToString()!, "15 分钟");
            Assert.AreEqual(Visibility.Visible, card.StartSuggestedButton.Visibility);
            clock.Advance(TimeSpan.FromMinutes(15));
            ClickStart();
            Assert.IsNull(focus.Active, "时段已变，点击旧建议应先展示当前时段。");
            StringAssert.Contains(card.GuidanceText.Text, later.Title);
            clock.Advance(TimeSpan.FromMinutes(3));
            ClickStart();
            Assert.AreEqual(later.Id, focus.Active?.PlanBlockId);
            Assert.AreEqual(12, focus.Active?.PlannedMinutes);
            Assert.AreEqual(15, day.Current.Blocks.Single(b => b.Id == later.Id).Minutes);
            Assert.AreEqual(Visibility.Collapsed, card.StartSuggestedButton.Visibility);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void DesktopAgendaFollowsTheAppliedPlanIndependentlyOfTheControlPanel()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, backgroundLayoutWriter: _ => { }, focusTimeProvider: clock,
            focusWorkspaceStore: new MemoryFocusWorkspaceStore());
        window.Content = null;
        using var source = new FocusCountdownUiTests.OffscreenSource(window.RootGrid);
        const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var study = (StudyDayCoordinator)typeof(MainWindow).GetField("_studyDay", fields)!.GetValue(window)!;
        var paused = typeof(MainWindow).GetField("_organizerPaused", fields)!;
        var card = window.AgendaCard;

        try
        {
            window.ControlPanel.Visibility = Visibility.Collapsed;
            Invoke("InitializeDesktopAgenda");
            Assert.IsTrue(card.IsVisible);
            Assert.AreEqual("安排今天", card.OpenPlanButton.Content);

            var block = new StudyBlock("listening", "英语跟读", 480, 25);
            study.ReplaceDraft(study.Current with { Windows = [new(480, 505)], Blocks = [block] });
            Assert.IsEmpty(card.AgendaRows.Items.Cast<DesktopAgendaRow>());
            StringAssert.Contains(card.AgendaNote.Text, "草稿");
            study.Adopt();
            Assert.AreEqual(block.Title, card.AgendaRows.Items.Cast<DesktopAgendaRow>().Single().Title);
            var rows = card.AgendaRows.ItemsSource;
            clock.Advance(TimeSpan.FromSeconds(5));
            Invoke("RefreshDesktopAgenda");
            Assert.AreSame(rows, card.AgendaRows.ItemsSource);

            paused.SetValue(window, true);
            Invoke("RefreshDesktopAgenda");
            Assert.IsFalse(card.IsVisible);
            paused.SetValue(window, false);
            Invoke("RefreshDesktopAgenda");
            Assert.IsTrue(card.IsVisible);
            Assert.IsFalse(window.ControlPanel.IsVisible);
            Assert.AreSame(rows, card.AgendaRows.ItemsSource);
        }
        finally { window.DisposeFocusCountdown(); }

        void Invoke(string method) => typeof(MainWindow).GetMethod(method, fields)!.Invoke(window, null);
    }
}
