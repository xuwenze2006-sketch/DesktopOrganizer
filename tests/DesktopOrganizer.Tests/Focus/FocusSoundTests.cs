using System.Reflection;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusSoundTests
{
    [STATestMethod]
    [DataRow(false, "refresh")]
    [DataRow(true, "refresh")]
    [DataRow(false, "pause")]
    [DataRow(false, "quick")]
    [DataRow(false, "reset")]
    [DataRow(true, "skip")]
    public void NaturalCompletion_PlaysOnceAcrossAllCompletionPaths(bool rest, string action)
    {
        var clock = new ManualFocusTimeProvider();
        int sounds = 0;
        var window = Create(clock, () => sounds++);
        try
        {
            window.ControlPanel.Visibility = Visibility.Collapsed;
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = true;
            Click(rest ? window.FocusBreakButton : window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(rest ? 5 : 25));
            switch (action)
            {
                case "pause": Click(window.FocusPauseButton); break;
                case "quick": Click(window.FocusQuickPauseButton); break;
                case "reset": Click(window.FocusResetButton); break;
                case "skip": Click(window.FocusSkipBreakButton); break;
                default: window.RefreshFocusCountdown(); break;
            }
            window.RefreshFocusCountdown();
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, sounds);
            Assert.AreEqual(Visibility.Collapsed, window.ControlPanel.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.ExpandedCommands.Visibility);
            Assert.AreEqual($"本次已完成 {(rest ? 0 : 1)} 轮专注", window.FocusRoundsText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void MutedCompletion_DoesNotReplayWhenEnabled_AndNextRoundCanSound()
    {
        var clock = new ManualFocusTimeProvider();
        int sounds = 0;
        var window = Create(clock, () => sounds++);
        try
        {
            var toggle = Find<CheckBox>(window, "FocusSoundToggle");
            Assert.AreEqual(false, toggle.IsChecked);
            Click(window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(25));
            window.RefreshFocusCountdown();
            Assert.AreEqual(0, sounds);
            toggle.IsChecked = true;
            window.RefreshFocusCountdown();
            Assert.AreEqual(0, sounds);
            Click(window.FocusNextBreakButton);
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, sounds);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void PreviewAndMute_DoNotChangeRoundOrSaveSettings()
    {
        var clock = new ManualFocusTimeProvider();
        int sounds = 0;
        var window = Create(clock, () => sounds++);
        try
        {
            Click(window.Focus25Button);
            Click(Find<Button>(window, "FocusSoundPreviewButton"));
            Assert.AreEqual(1, sounds);
            Assert.AreEqual(false, Find<CheckBox>(window, "FocusSoundToggle").IsChecked);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = true;
            clock.Advance(TimeSpan.FromMinutes(3));
            Click(window.FocusPauseButton);
            clock.Advance(TimeSpan.FromHours(1));
            window.RefreshFocusCountdown();
            Click(window.FocusPauseButton);
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = false;
            clock.Advance(TimeSpan.FromMinutes(22));
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, sounds);
            Assert.AreEqual("本次已完成 1 轮专注", window.FocusRoundsText.Text);
            Assert.IsFalse((bool)typeof(MainWindow).GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EarlyEndAndPause_DoNotSound(bool rest)
    {
        var clock = new ManualFocusTimeProvider();
        int sounds = 0;
        var window = Create(clock, () => sounds++);
        try
        {
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = true;
            Click(rest ? window.FocusBreakButton : window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(1));
            Click(window.FocusPauseButton);
            clock.Advance(TimeSpan.FromHours(1));
            window.RefreshFocusCountdown();
            Click(window.FocusResetButton);
            Click(window.FocusResetButton);
            Assert.AreEqual(0, sounds);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void PlaybackFailure_DoesNotBreakCompletion_AndPreviewCanRetry()
    {
        var clock = new ManualFocusTimeProvider();
        int calls = 0;
        var window = Create(clock, () => { if (++calls == 1) throw new InvalidOperationException("test audio unavailable"); });
        try
        {
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = true;
            Click(window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(25));
            window.RefreshFocusCountdown();
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, calls);
            Assert.AreEqual("本次已完成 1 轮专注", window.FocusRoundsText.Text);
            StringAssert.Contains(Find<TextBlock>(window, "FocusSoundHint").Text, "未能播放");
            Click(Find<Button>(window, "FocusSoundPreviewButton"));
            Assert.AreEqual(2, calls);
            StringAssert.Contains(Find<TextBlock>(window, "FocusSoundHint").Text, "系统音量");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClosingOrDisposed_NeitherPreviewNorCompletionSounds(bool closing)
    {
        var clock = new ManualFocusTimeProvider();
        int sounds = 0;
        var window = Create(clock, () => sounds++);
        try
        {
            Find<CheckBox>(window, "FocusSoundToggle").IsChecked = true;
            Click(window.Focus25Button);
            if (closing) typeof(MainWindow).GetField("_isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
            else window.DisposeFocusCountdown();
            clock.Advance(TimeSpan.FromMinutes(25));
            Click(Find<Button>(window, "FocusSoundPreviewButton"));
            window.RefreshFocusCountdown();
            var timer = (FocusCountdown)typeof(MainWindow).GetField("_focusCountdown", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            timer.Refresh();
            Assert.AreEqual(0, sounds);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(25, 1d)]
    [DataRow(180, 1d)]
    [DataRow(25, 2d)]
    [DataRow(180, 2d)]
    public void StartingBreak_DoesNotPutEndBreakUnderTheSamePointer(int minutes, double scale)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.PanelExpanderButton);
            window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
            window.FocusDurationSlider.Value = minutes;
            Click(window.FocusCustomStartButton);
            clock.Advance(TimeSpan.FromMinutes(minutes));
            window.RefreshFocusCountdown();
            var panel = window.ControlPanel;
            window.RootGrid.Children.Remove(panel);
            var stage = new Grid();
            stage.Children.Add(panel);
            using var source = new FocusCountdownUiTests.OffscreenSource(stage);
            VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
            void Layout()
            {
                stage.Measure(new Size(438, double.PositiveInfinity));
                stage.Arrange(new Rect(new Point(), stage.DesiredSize));
                stage.UpdateLayout();
            }
            Rect Bounds(FrameworkElement e) => e.TransformToAncestor(panel).TransformBounds(new Rect(e.RenderSize));
            Layout();
            Rect startBreak = Bounds(window.FocusNextBreakButton);
            Assert.IsTrue(startBreak.Width > 0);
            Click(window.FocusNextBreakButton);
            Layout();
            Rect endBreak = Bounds(window.FocusSkipBreakButton);
            Assert.IsFalse(startBreak.IntersectsWith(endBreak), "The second click at the start-break position must not end the new break.");
            var button = window.FocusSkipBreakButton;
            var text = new FormattedText(button.Content.ToString()!, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(button.FontFamily, button.FontStyle, button.FontWeight, button.FontStretch), button.FontSize, Brushes.Black, scale);
            Assert.IsTrue(text.WidthIncludingTrailingWhitespace <= button.ActualWidth - button.Padding.Left - button.Padding.Right - 2,
                "The explicit end-break action and next duration must remain readable.");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    private static MainWindow Create(TimeProvider clock, Action play) =>
        new(false, focusTimeProvider: clock, playFocusSound: play);
    private static T Find<T>(MainWindow window, string name) where T : FrameworkElement
    {
        var control = window.FindName(name) as T;
        Assert.IsNotNull(control, name);
        return control;
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
