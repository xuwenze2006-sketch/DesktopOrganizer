using System.Reflection;
using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAgendaHostTests
{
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
