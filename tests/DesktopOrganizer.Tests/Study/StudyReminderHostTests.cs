using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyReminderHostTests
{
    [STATestMethod]
    public void HostShowsOneCardPerDueSegmentAndStartsOnlyTheStillCurrentCard()
    {
        var clock = new ManualFocusTimeProvider();
        var main = new MainWindow(false, backgroundLayoutWriter: _ => { }, focusTimeProvider: clock,
            focusWorkspaceStore: new MemoryFocusWorkspaceStore());
        try
        {
            var presented = new List<StudyReminderWindow>();
            main.ShowStudyReminderWindow = presented.Add;
            var day = ReadField<StudyDayCoordinator>(main, "_studyDay");
            var focus = ReadField<FocusWorkspaceController>(main, "_focusWorkspace");
            var missed = new StudyBlock("missed", "早读", 450, 20);
            var first = new StudyBlock("first", "读一段英语", 481, 1);
            var second = new StudyBlock("second", "英语精读", 482, 17);
            day.ReplaceDraft(day.Current with { Windows = [new(450, 499)], Blocks = [missed, first, second] });
            day.Adopt();
            main.RefreshStudyReminder();
            Assert.IsEmpty(presented);

            clock.Advance(TimeSpan.FromMinutes(1));
            main.RefreshStudyReminder();
            main.RefreshStudyReminder();
            Assert.HasCount(1, presented);
            Assert.AreEqual(first.Title, presented[0].BlockTitle.Text);
            Assert.IsNull(focus.Active);

            // The wall clock can cross a boundary before the next background tick.
            clock.Advance(TimeSpan.FromMinutes(1));
            presented[0].StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsNull(focus.Active, "已过时的浮窗不能启动上一段，也不能误启动新一段。");
            main.RefreshStudyReminder();
            main.RefreshStudyReminder();
            Assert.HasCount(2, presented);
            Assert.AreEqual(second.Title, presented[1].BlockTitle.Text);
            clock.Advance(TimeSpan.FromMinutes(3));
            main.RefreshStudyReminder();
            Assert.HasCount(2, presented, "剩余时间应在原来的浮窗里更新。");
            StringAssert.Contains(presented[1].StartButton.Content.ToString()!, "14 分钟");
            clock.Advance(TimeSpan.FromSeconds(30));
            presented[1].StartButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(second.Id, focus.Active?.PlanBlockId);
            Assert.AreEqual(13, focus.Active?.PlannedMinutes, "启动时应重新核对剩余的完整分钟。");
            Assert.AreEqual(FocusCountdownState.Running, focus.Countdown.State);
            CollectionAssert.AreEqual(new[] { second.Id }, day.Current.Blocks.Where(b => b.HasStarted).Select(b => b.Id).ToArray());
            main.RefreshStudyReminder();
            Assert.HasCount(2, presented);
        }
        finally { main.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void SnoozedReminderCannotStartTheFollowingSlotWhenItsOwnSlotHasExpired()
    {
        var clock = new ManualFocusTimeProvider();
        var main = new MainWindow(false, backgroundLayoutWriter: _ => { }, focusTimeProvider: clock,
            focusWorkspaceStore: new MemoryFocusWorkspaceStore());
        try
        {
            var presented = new List<StudyReminderWindow>();
            main.ShowStudyReminderWindow = presented.Add;
            var day = ReadField<StudyDayCoordinator>(main, "_studyDay");
            var focus = ReadField<FocusWorkspaceController>(main, "_focusWorkspace");
            var rest = new StudyBlock("rest", "喝水", 480, 3, true);
            var study = new StudyBlock("study", "精读", 483, 25);
            day.ReplaceDraft(day.Current with { Windows = [new(480, 508)], Blocks = [rest, study] });
            day.Adopt();
            main.RefreshStudyReminder();
            presented.Single().SnoozeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            clock.Advance(TimeSpan.FromMinutes(4));
            main.RefreshStudyReminder();
            Assert.HasCount(1, presented);
            clock.Advance(TimeSpan.FromMinutes(1));
            main.RefreshStudyReminder();
            var recall = presented[1];
            Assert.AreEqual(rest.Title, recall.BlockTitle.Text);
            Assert.IsFalse(recall.StartButton.IsEnabled);
            Assert.IsFalse(day.RespondToReminder(day.GetDueReminder()!, StudyReminderChoice.Start, recall.DisplayedRecommendation));
            recall.DismissButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual(study.Title, presented[2].BlockTitle.Text);
            Assert.IsNull(focus.Active);
        }
        finally { main.DisposeFocusCountdown(); }
    }

    private static T ReadField<T>(MainWindow main, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
}
