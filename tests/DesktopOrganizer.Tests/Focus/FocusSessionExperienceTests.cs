using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusSessionExperienceTests
{
    [TestMethod]
    public void FocusedTime_RetainsPartialRoundsAndExcludesPauseBreakAndOverrun()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(1, isBreak: false);
        clock.Advance(TimeSpan.FromSeconds(20.25));
        timer.Refresh();
        Assert.AreEqual(TimeSpan.FromSeconds(20.25), FocusedTime(timer));
        timer.Refresh();
        timer.PauseOrResume();
        clock.Advance(TimeSpan.FromHours(1));
        timer.Refresh();
        Assert.AreEqual(TimeSpan.FromSeconds(20.25), FocusedTime(timer));
        timer.PauseOrResume();
        clock.Advance(TimeSpan.FromSeconds(15.5));
        timer.Reset();
        Assert.AreEqual(TimeSpan.FromSeconds(35.75), FocusedTime(timer));
        Assert.AreEqual(0, timer.CompletedFocusRounds);

        timer.Start(1, isBreak: true);
        clock.Advance(TimeSpan.FromMinutes(2));
        timer.Refresh();
        Assert.AreEqual(TimeSpan.FromSeconds(35.75), FocusedTime(timer));
        timer.Start(1, isBreak: false);
        clock.Advance(TimeSpan.FromMinutes(3));
        timer.Refresh();
        timer.Refresh();
        timer.Reset();
        Assert.AreEqual(TimeSpan.FromSeconds(95.75), FocusedTime(timer));
        Assert.AreEqual(1, timer.CompletedFocusRounds);
        timer.Start(1, isBreak: false);
        clock.Advance(TimeSpan.FromSeconds(24.25));
        timer.Reset();
        Assert.AreEqual(TimeSpan.FromMinutes(2), FocusedTime(timer));
        Assert.AreEqual(1, timer.CompletedFocusRounds);
    }

    [STATestMethod]
    public void IdlePreviewAndActiveSummary_DistinguishSelectionFromActualRound()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            window.FocusDurationSlider.Value = 17;
            Assert.AreEqual("17:00", window.FocusTimeText.Text);
            Click(window.Focus45Button);
            Assert.AreEqual("45:00", window.FocusTimeText.Text);
            Assert.AreEqual(17d, window.FocusDurationSlider.Value);
            Assert.AreEqual(Visibility.Collapsed, window.FocusPresets.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.FocusCustomControls.Visibility);
            StringAssert.Contains(Find<TextBlock>(window, "FocusRoundText").Text, "45 分钟");
            clock.Advance(TimeSpan.FromMinutes(10));
            window.RefreshFocusCountdown();
            StringAssert.Contains(Find<TextBlock>(window, "FocusElapsedText").Text, "10:00");
            StringAssert.Contains(Find<TextBlock>(window, "FocusTotalText").Text, "10 分钟");
            Click(window.FocusPauseButton);
            Assert.AreEqual("继续计时", window.FocusPauseButton.Content);
            clock.Advance(TimeSpan.FromHours(1));
            window.RefreshFocusCountdown();
            StringAssert.Contains(Find<TextBlock>(window, "FocusElapsedText").Text, "10:00");
            Click(window.FocusResetButton);
            Click(window.FocusResetButton);
            Assert.AreEqual("17:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Visible, window.FocusCustomControls.Visibility);
            StringAssert.Contains(Find<TextBlock>(window, "FocusTotalText").Text, "10 分钟");
            StringAssert.Contains(window.FocusRoundsText.Text, "0 轮");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void CompletionActions_RepeatActualFocusDurationAfterBreakAndKeepSelection()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = 17;
            Click(window.Focus45Button);
            clock.Advance(TimeSpan.FromMinutes(45));
            window.RefreshFocusCountdown();
            Assert.AreEqual(Visibility.Visible, Find<Grid>(window, "FocusCompletionActions").Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.FocusCustomControls.Visibility);
            StringAssert.Contains(Find<Button>(window, "FocusNextFocusButton").Content.ToString(), "45 分钟");
            Click(Find<Button>(window, "FocusNextBreakButton"));
            Assert.AreEqual("05:00", window.FocusTimeText.Text);
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            Assert.AreEqual(Visibility.Collapsed, Find<Button>(window, "FocusNextBreakButton").Visibility);
            StringAssert.Contains(Find<TextBlock>(window, "FocusTotalText").Text, "45 分钟");
            Click(Find<Button>(window, "FocusNextFocusButton"));
            Assert.AreEqual("45:00", window.FocusTimeText.Text);
            Assert.AreEqual(17d, window.FocusDurationSlider.Value);
            StringAssert.Contains(window.FocusRoundsText.Text, "1 轮");
            clock.Advance(TimeSpan.FromMinutes(10));
            Click(window.FocusResetButton);
            Click(window.FocusResetButton);
            StringAssert.Contains(Find<TextBlock>(window, "FocusTotalText").Text, "55 分钟");
            Assert.IsFalse(GetLayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void InitialBreak_OffersSelectedFocusDurationWithoutInventingACompletedRound()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = 17;
            Click(window.FocusBreakButton);
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            StringAssert.Contains(Find<Button>(window, "FocusNextFocusButton").Content.ToString(), "17 分钟");
            StringAssert.Contains(Find<TextBlock>(window, "FocusTotalText").Text, "0 分钟");
            Click(Find<Button>(window, "FocusNextFocusButton"));
            Assert.AreEqual("17:00", window.FocusTimeText.Text);
            StringAssert.Contains(window.FocusRoundsText.Text, "0 轮");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void HiddenCompletionActions_CannotReplaceActiveOrIdleTimer()
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            Click(window.Focus25Button);
            Button focus = Find<Button>(window, "FocusNextFocusButton");
            Button rest = Find<Button>(window, "FocusNextBreakButton");
            Click(focus); Click(rest);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Click(window.FocusPauseButton);
            Click(focus); Click(rest);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Assert.AreEqual("继续计时", window.FocusPauseButton.Content);
            Click(window.FocusResetButton);
            Click(window.FocusResetButton);
            Click(focus); Click(rest);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    private static TimeSpan FocusedTime(FocusCountdown timer)
    {
        return timer.FocusedTime;
    }

    private static T Find<T>(MainWindow window, string name) where T : FrameworkElement
    {
        var element = window.FindName(name) as T;
        Assert.IsNotNull(element, name);
        return element;
    }

    private static bool GetLayoutDirty(MainWindow window) => (bool)typeof(MainWindow)
        .GetField("_layoutDirty", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
