using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusFlowShortcutsTests
{
    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void QuickPause_WorksWithoutOpeningFocusOrChangingOrganizer(bool isBreak, bool expanded)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            if (expanded) Click(window.PanelExpanderButton);
            var tab = window.ControlPanelTabs.SelectedItem;
            Visibility expansion = window.ExpandedCommands.Visibility;
            object organizerLabel = window.QuickPauseButton.Content;
            Click(isBreak ? window.FocusBreakButton : window.Focus25Button);
            Button quick = FindButton(window, "FocusQuickPauseButton");
            Assert.AreEqual(Visibility.Visible, quick.Visibility);
            Assert.AreEqual("暂停计时", quick.Content);
            clock.Advance(TimeSpan.FromMinutes(1));
            Click(quick);
            Assert.AreEqual(isBreak ? "04:00" : "24:00", window.FocusTimeText.Text);
            Assert.AreEqual("继续计时", quick.Content);
            clock.Advance(TimeSpan.FromHours(1));
            Click(quick);
            Assert.AreEqual(isBreak ? "04:00" : "24:00", window.FocusTimeText.Text);
            Assert.AreEqual("暂停计时", quick.Content);
            Assert.AreEqual(expansion, window.ExpandedCommands.Visibility);
            Assert.AreSame(tab, window.ControlPanelTabs.SelectedItem);
            Assert.AreEqual(organizerLabel, window.QuickPauseButton.Content);
            Assert.IsFalse(LayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void QuickPause_DuringEndConfirmationPerformsItsNamedAction(bool paused)
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            Click(window.Focus25Button);
            if (paused) Click(window.FocusPauseButton);
            Click(window.FocusResetButton);
            Button quick = FindButton(window, "FocusQuickPauseButton");
            Assert.AreEqual(paused ? "继续计时" : "暂停计时", quick.Content);
            Click(quick);
            Assert.AreEqual(paused ? "暂停计时" : "继续计时", window.FocusPauseButton.Content);
            Assert.AreEqual("结束本轮", window.FocusResetButton.Content);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void QuickPause_LateClickAtDeadlineDoesNotRestartCompletedRound()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Button quick = FindButton(window, "FocusQuickPauseButton");
            Assert.AreEqual(Visibility.Collapsed, quick.Visibility);
            Click(quick);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Click(window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(25));
            Click(quick);
            Click(quick);
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, quick.Visibility);
            Assert.AreEqual("本次已完成 1 轮专注", window.FocusRoundsText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void EndBreakAndFocus_UsesLastActualRoundAndDoesNotCountBreak(bool paused, bool expired)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = 17;
            Click(window.Focus45Button);
            clock.Advance(TimeSpan.FromMinutes(45));
            window.RefreshFocusCountdown();
            Click(window.FocusNextBreakButton);
            clock.Advance(TimeSpan.FromMinutes(expired ? 5 : 1));
            if (paused) Click(window.FocusPauseButton);
            Button skip = FindButton(window, "FocusSkipBreakButton");
            Assert.AreEqual(Visibility.Visible, skip.Visibility);
            StringAssert.Contains(skip.Content.ToString(), "45 分钟");
            Click(skip);
            Assert.AreEqual("45:00", window.FocusTimeText.Text);
            Assert.AreEqual("专注中", window.FocusPhaseText.Text);
            Assert.AreEqual("本次已完成 1 轮专注", window.FocusRoundsText.Text);
            Assert.AreEqual("本次已专注 45 分钟", window.FocusTotalText.Text);
            Assert.AreEqual(17d, window.FocusDurationSlider.Value);
            Assert.AreEqual(Visibility.Collapsed, skip.Visibility);
            clock.Advance(TimeSpan.FromSeconds(10));
            Click(skip); // Repeated/queued click must not restart the new focus round.
            window.RefreshFocusCountdown();
            Assert.AreEqual("44:50", window.FocusTimeText.Text);
            Assert.IsFalse(LayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void EndInitialBreak_UsesSelectedDurationAndHonorsEndConfirmation()
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            window.FocusDurationSlider.Value = 180;
            Button skip = FindButton(window, "FocusSkipBreakButton");
            Click(skip);
            Assert.AreEqual("180:00", window.FocusTimeText.Text);
            Click(window.FocusBreakButton);
            Click(window.FocusResetButton);
            Assert.AreEqual(Visibility.Collapsed, skip.Visibility);
            Click(skip);
            Assert.AreEqual("05:00", window.FocusTimeText.Text);
            Assert.AreEqual("确认结束", window.FocusResetButton.Content);
            Click(window.FocusPauseButton); // Return to the break.
            Assert.AreEqual(Visibility.Visible, skip.Visibility);
            StringAssert.Contains(skip.Content.ToString(), "180 分钟");
            Click(skip);
            Assert.AreEqual("180:00", window.FocusTimeText.Text);
            Assert.AreEqual("本次已完成 0 轮专注", window.FocusRoundsText.Text);
            Assert.AreEqual("本次已专注 0 分钟", window.FocusTotalText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void EndBreakShortcut_AfterCompletionDoesNotStartAnUnexpectedRound()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Click(window.FocusBreakButton);
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            Button skip = FindButton(window, "FocusSkipBreakButton");
            Assert.AreEqual(Visibility.Collapsed, skip.Visibility);
            Click(skip);
            Assert.AreEqual("休息结束", window.FocusPhaseText.Text);
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Shortcuts_AfterClosingOrDisposalDoNothing(bool closing)
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            Click(window.FocusBreakButton);
            if (closing) typeof(MainWindow).GetField("_isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
            else window.DisposeFocusCountdown();
            Click(FindButton(window, "FocusQuickPauseButton"));
            Click(FindButton(window, "FocusSkipBreakButton"));
            Assert.AreEqual("05:00", window.FocusTimeText.Text);
            Assert.AreEqual("暂停计时", window.FocusPauseButton.Content);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    private static Button FindButton(MainWindow window, string name)
    {
        var button = window.FindName(name) as Button;
        Assert.IsNotNull(button, name);
        return button;
    }
    private static bool LayoutDirty(MainWindow window) => (bool)typeof(MainWindow)
        .GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
