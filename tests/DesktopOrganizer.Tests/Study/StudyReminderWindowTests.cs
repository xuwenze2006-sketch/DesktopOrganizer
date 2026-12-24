using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StudyReminderWindowTests
{
    [TestMethod]
    public void ReminderUsesForegroundMonitorAndFallsBackToThePet()
    {
        var petScreen = new DesktopMonitorRegion { DeviceName = "main", Bounds = new Rect(0, 0, 1920, 1080) };
        var browserScreen = new DesktopMonitorRegion { DeviceName = "other", Bounds = new Rect(1920, 0, 2560, 1440) };
        var geometry = new DesktopGeometry([petScreen, browserScreen]);
        var pet = new Point(120, 100);
        Assert.AreSame(browserScreen, StudyReminderScreen.SelectMonitor(geometry, "OTHER", pet));
        Assert.AreSame(petScreen, StudyReminderScreen.SelectMonitor(geometry, null, pet));
        Assert.AreSame(petScreen, StudyReminderScreen.SelectMonitor(geometry, "disconnected", pet));
    }

    [TestMethod]
    public void ReminderFitsAboveTaskbarAtTargetScreenDpiAndNegativeOrigin()
    {
        var work = new Rect(-2560, -120, 2560, 1380);
        var result = StudyReminderScreen.PixelBounds(work, new Size(348, 174), 144, 144);
        Assert.AreEqual(new Int32Rect(-546, 975, 522, 261), result);
    }

    [STATestMethod]
    [DataRow(false, "StartButton", "Start")]
    [DataRow(true, "SnoozeButton", "Snooze")]
    [DataRow(false, "DismissButton", "Dismiss")]
    public void ReminderShowsTheScheduledBlockAndReportsTheSelectedActionOnClose(
        bool isBreak, string buttonName, string expectedChoice)
    {
        var block = new StudyBlock("block", isBreak ? "喝水走一走" : new string('英', 120), 19 * 60, 5, isBreak);
        var reminder = new StudyReminderWindow(block, DesktopPetWidget.CatCharacterId);
        Assert.IsFalse(reminder.ShowActivated);
        Assert.IsFalse(reminder.ShowInTaskbar);
        Assert.IsTrue(reminder.Topmost);
        Assert.IsNotNull(reminder.PetPortrait.Source);
        StringAssert.Contains(reminder.SpeakerText.Text, isBreak ? "休息提醒" : "学习提醒");
        Assert.AreEqual(block.Title, reminder.BlockTitle.Text);
        Assert.AreEqual("19:00–19:05 · 5 分钟", reminder.TimeText.Text);

        var root = (FrameworkElement)reminder.Content;
        var size = new Size(reminder.Width, reminder.Height);
        using (var source = new FocusCountdownUiTests.OffscreenSource(root))
        {
            root.Measure(size);
            root.Arrange(new Rect(size));
            root.UpdateLayout();
            var bounds = new Rect(size);
            foreach (var action in new[] { reminder.StartButton, reminder.SnoozeButton, reminder.DismissButton })
            {
                var rect = action.TransformToAncestor(root).TransformBounds(new Rect(action.RenderSize));
                Assert.IsTrue(rect.Width > 0 && rect.Height > 0 && bounds.Contains(rect), action.Name);
            }
        }
        StudyReminderChoice? choice = null;
        reminder.Closed += (_, _) => choice = reminder.Choice;
        var button = (Button)reminder.FindName(buttonName);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(expectedChoice, choice?.ToString());
    }
}
