using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusCountdownUiTests
{
    [STATestMethod]
    public void PresetsPauseAndFinish_UpdateCardWithoutSavingLayout()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
            Click(window.Focus25Button);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Assert.IsFalse(window.FocusPresets.IsEnabled);
            Assert.IsTrue(GetTimer(window).IsEnabled);
            clock.Advance(TimeSpan.FromMinutes(3));
            Click(window.FocusPauseButton);
            Assert.AreEqual("22:00", window.FocusTimeText.Text);
            Assert.AreEqual("继续计时", window.FocusPauseButton.Content);
            Assert.IsFalse(GetTimer(window).IsEnabled);
            clock.Advance(TimeSpan.FromHours(1));
            Click(window.FocusPauseButton);
            Assert.AreEqual("22:00", window.FocusTimeText.Text);
            clock.Advance(TimeSpan.FromMinutes(22));
            window.RefreshFocusCountdown();
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
            StringAssert.Contains(window.FocusStatusButton.Content.ToString(), "专注完成");
            StringAssert.Contains(window.FocusRoundsText.Text, "1 轮");
            Assert.AreEqual(100d, window.FocusProgress.Value);
            Assert.IsFalse(GetTimer(window).IsEnabled);
            Assert.IsTrue(window.FocusPresets.IsEnabled);
            Assert.IsFalse(window.FocusPauseButton.IsEnabled);
            Assert.IsFalse((bool)typeof(MainWindow).GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void EndingAfterDeadlineBeforeTimerTick_KeepsCompletionActions(bool rest, bool confirming)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Click(rest ? window.FocusBreakButton : window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(rest ? 5 : 25) - TimeSpan.FromSeconds(1));
            if (confirming) Click(window.FocusResetButton);
            clock.Advance(TimeSpan.FromSeconds(1));

            Click(window.FocusResetButton);

            Assert.AreEqual($"本次已完成 {(rest ? 0 : 1)} 轮专注", window.FocusRoundsText.Text);
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Visible, window.FocusStatusButton.Visibility);
            Assert.AreEqual(Visibility.Visible, window.FocusCompletionActions.Visibility);
            Assert.AreEqual("另选时长", window.FocusResetButton.Content);
            Assert.AreEqual(Visibility.Collapsed, window.FocusPauseButton.Visibility);
            Assert.IsFalse(GetTimer(window).IsEnabled);
            Assert.IsFalse((bool)typeof(MainWindow).GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
            // Only an explicit action from the completed view returns to duration settings.
            Click(window.FocusResetButton);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, window.FocusCompletionActions.Visibility);
            Assert.AreEqual(Visibility.Visible, window.FocusCustomControls.Visibility);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ConfirmingEnd_CrossingDeadlineInsideClickKeepsCompletion(bool rest)
    {
        var clock = new AdvancingReadClock();
        int sounds = 0;
        var window = new MainWindow(false, focusTimeProvider: clock, playFocusSound: () => sounds++);
        try
        {
            window.FocusSoundToggle.IsChecked = true;
            Click(rest ? window.FocusBreakButton : window.Focus25Button);
            Click(window.FocusResetButton);
            Assert.AreEqual("确认结束", window.FocusResetButton.Content);
            clock.Timestamp = TimeSpan.FromMinutes(rest ? 5 : 25).Ticks - TimeSpan.TicksPerMillisecond * 10;
            clock.Step = TimeSpan.TicksPerMillisecond * 10;

            Click(window.FocusResetButton);

            Assert.AreEqual(1, sounds);
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Visible, window.FocusCompletionActions.Visibility);
            Assert.AreEqual($"本次已完成 {(rest ? 0 : 1)} 轮专注", window.FocusRoundsText.Text);
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, sounds);
            Click(window.FocusNextFocusButton);
            Assert.AreEqual(rest ? "25:00" : "25:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, window.FocusCompletionActions.Visibility);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    private sealed class AdvancingReadClock : TimeProvider
    {
        public long Timestamp { get; set; }
        public long Step { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp()
        {
            long current = Timestamp;
            Timestamp += Step;
            return current;
        }
    }

    [STATestMethod]
    public void HiddenOrCollapsedPanel_DoesNotStopOrReopenOnCompletion()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.FocusBreakButton);
            Click(window.HidePanelCommandButton);
            clock.Advance(TimeSpan.FromMinutes(6));
            window.RefreshFocusCountdown();
            Assert.AreEqual(Visibility.Collapsed, window.ControlPanel.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.ExpandedCommands.Visibility);
            StringAssert.Contains(window.FocusStatusButton.Content.ToString(), "休息结束");
            StringAssert.Contains(window.FocusRoundsText.Text, "0 轮");
            Click(window.ControlPanelRestoreButton);
            Click(window.FocusStatusButton);
            Assert.AreSame(window.FocusCommandTab, window.ControlPanelTabs.SelectedItem);
            Assert.AreEqual(Visibility.Visible, window.ExpandedCommands.Visibility);
            Click(window.FocusResetButton);
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
            Assert.IsTrue(window.FocusPresets.IsEnabled);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void Dispose_StopsTimerAndIgnoresLateCallbacks()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        Click(window.Focus45Button);
        Assert.AreEqual("45:00", window.FocusTimeText.Text);
        window.DisposeFocusCountdown();
        window.DisposeFocusCountdown();
        Assert.IsFalse(GetTimer(window).IsEnabled);
        clock.Advance(TimeSpan.FromHours(1));
        window.RefreshFocusCountdown();
        Click(window.Focus25Button);
        Assert.AreEqual("45:00", window.FocusTimeText.Text);
        Assert.IsFalse(GetTimer(window).IsEnabled);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [STATestMethod]
    public void FocusTab_MouseSelectsWithoutSwallowingPresetInput()
    {
        var window = new MainWindow(false);
        try
        {
            window.ControlPanelTabs.ApplyTemplate();
            window.ControlPanelTabs.Measure(new Size(420, 214));
            window.ControlPanelTabs.Arrange(new Rect(0, 0, 420, 214));
            var select = MouseDown();
            window.FocusCommandTab.RaiseEvent(select);
            Assert.IsTrue(select.Handled);
            Assert.AreSame(window.FocusCommandTab, window.ControlPanelTabs.SelectedItem);
            window.ControlPanelTabs.UpdateLayout();
            var preset = MouseDown();
            window.Focus25Button.RaiseEvent(preset);
            Assert.IsFalse(preset.Handled);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void StartingOrOpeningAtBottomEdge_KeepsTheExpandedPanelOnScreen(bool openFromOtherTab)
    {
        var window = new MainWindow(false);
        try
        {
            Rect workArea = SystemParameters.WorkArea;
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.PanelExpanderButton);
            if (openFromOtherTab)
            {
                Click(window.Focus25Button);
                window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            }
            else window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
            window.ControlPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double height = window.ControlPanel.DesiredSize.Height - window.ControlPanel.Margin.Top;
            window.ControlPanel.Margin = new Thickness(14, Math.Max(14, workArea.Height - height - 14), 0, 0);
            window.RootGrid.Measure(new Size(workArea.Width, workArea.Height));
            window.RootGrid.Arrange(new Rect(0, 0, workArea.Width, workArea.Height));
            Click(openFromOtherTab ? window.FocusStatusButton : window.Focus25Button);
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
            window.RootGrid.UpdateLayout();
            Assert.IsTrue(window.ControlPanel.Margin.Top + window.ControlPanel.ActualHeight <= workArea.Height - 13);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("idle", 1d)]
    [DataRow("idle-long", 1d)]
    [DataRow("idle-long", 2d)]
    [DataRow("sound-enabled", 1d)]
    [DataRow("sound-failed", 2d)]
    [DataRow("running", 1d)]
    [DataRow("paused", 1d)]
    [DataRow("paused", 2d)]
    [DataRow("completed", 1d)]
    [DataRow("completed", 2d)]
    [DataRow("break", 1d)]
    [DataRow("break-running", 1d)]
    [DataRow("break-paused", 2d)]
    [DataRow("break-long-next", 1d)]
    [DataRow("break-long-next", 2d)]
    [DataRow("custom", 1d)]
    [DataRow("custom-completed", 2d)]
    [DataRow("overnight", 2d)]
    [DataRow("confirm-running", 1d)]
    [DataRow("confirm-paused", 2d)]
    [DataRow("confirm-break", 1d)]
    public void FocusCard_FitsExistingPanelWidthAndAllControlsRemainVisible(string state, double scale)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock,
            playFocusSound: () => { if (state == "sound-failed") throw new InvalidOperationException("test sound unavailable"); });
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.PanelExpanderButton);
            window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
            window.FocusSettingsExpander.IsExpanded = true;
            if (state is "sound-enabled" or "sound-failed")
            {
                window.FocusSoundSelector.SelectedIndex = 4; // Longest option name.
                window.BreakSoundSelector.SelectedIndex = 4;
                window.FocusSoundToggle.IsChecked = true;
                Click(window.FocusSoundPreviewButton);
            }
            else if (state == "idle-long") window.FocusDurationSlider.Value = 180;
            else if (state is "custom" or "custom-completed" or "overnight")
            {
                clock.UtcNow = new DateTimeOffset(2026, 10, 20, 15, 50, 0, TimeSpan.Zero);
                window.FocusDurationSlider.Value = 180;
                Click(window.FocusCustomStartButton);
            }
            else if (state == "break-long-next")
            {
                window.FocusDurationSlider.Value = 180;
                Click(window.FocusBreakButton);
            }
            else if (state != "idle") Click(state is "break" or "break-running" or "break-paused" or "confirm-break" ? window.FocusBreakButton : window.Focus25Button);
            if (state is "paused" or "confirm-paused" or "break-paused") Click(window.FocusPauseButton);
            if (state.StartsWith("confirm-", StringComparison.Ordinal)) Click(window.FocusResetButton);
            if (state is "completed" or "break")
            {
                clock.Advance(TimeSpan.FromMinutes(30));
                window.RefreshFocusCountdown();
            }
            if (state == "custom-completed")
            {
                clock.Advance(TimeSpan.FromMinutes(180));
                window.RefreshFocusCountdown();
            }
            var panel = window.ControlPanel;
            window.RootGrid.Children.Remove(panel);
            panel.Margin = new Thickness(0);
            var stage = new Grid();
            stage.Children.Add(panel);
            using var source = new OffscreenSource(stage);
            VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
            stage.Measure(new Size(438, double.PositiveInfinity));
            stage.Arrange(new Rect(new Point(), stage.DesiredSize));
            stage.UpdateLayout();
            Assert.AreEqual(438d, panel.ActualWidth, 1,
                $"visibility={panel.Visibility}; visible={panel.IsVisible}; desired={panel.DesiredSize}; render={panel.RenderSize}; parent={panel.Parent}; expanded={window.ExpandedCommands.Visibility}; margin={panel.Margin}");
            bool idle = state is "idle" or "idle-long" or "sound-enabled" or "sound-failed";
            // Settings grow naturally, while a bounded viewport keeps the card reachable.
            Assert.IsTrue(window.FocusCardScroll.ActualHeight <= window.FocusCardScroll.MaxHeight + 1);
            Assert.IsTrue(window.FocusCardScroll.ViewportHeight > 0);
            bool completed = state is "completed" or "break" or "custom-completed";
            Assert.AreEqual(idle ? Visibility.Visible : Visibility.Collapsed, window.FocusPresets.Visibility);
            Assert.AreEqual(idle ? Visibility.Visible : Visibility.Collapsed, window.FocusCustomControls.Visibility);
            Assert.AreEqual(idle ? Visibility.Collapsed : Visibility.Visible, window.FocusRoundDetails.Visibility);
            Assert.AreEqual(completed ? Visibility.Visible : Visibility.Collapsed, window.FocusCompletionActions.Visibility);
            Assert.AreEqual(!idle && !completed ? Visibility.Visible : Visibility.Collapsed, window.FocusPauseButton.Visibility);
            var elements = new List<FrameworkElement>
                { window.FocusTimeText, window.FocusHintText, window.FocusRoundsText, window.FocusTotalText, window.FocusPhaseText,
                  window.FocusSoundToggle, window.FocusSoundPreviewButton, window.FocusSoundHint,
                  window.FocusSoundSelector, window.BreakSoundSelector, window.BreakSoundPreviewButton };
            if (idle) elements.AddRange([window.Focus25Button, window.Focus45Button, window.FocusBreakButton,
                window.FocusCustomControls, window.FocusDurationSlider, window.FocusDurationEditButton, window.FocusCustomMinutesText, window.FocusCustomStartButton]);
            else elements.AddRange([window.FocusRoundText, window.FocusElapsedText, window.FocusResetButton]);
            if (!idle && !completed)
            {
                elements.Add(window.FocusPauseButton);
                elements.Add(window.FocusSkipBreakButton.Visibility == Visibility.Visible ? window.FocusSkipBreakButton : window.FocusActivityHint);
            }
            if (completed)
            {
                elements.Add(window.FocusNextFocusButton);
                if (state != "break") elements.Add(window.FocusNextBreakButton);
            }
            foreach (FrameworkElement element in elements)
            {
                Rect bounds = Bounds(element, window.FocusTimerCard);
                Assert.IsTrue(bounds.Left >= 0 && bounds.Right <= window.FocusTimerCard.ActualWidth + 1, element.Name);
                Assert.IsTrue(bounds.Top >= 0 && bounds.Bottom <= window.FocusTimerCard.ActualHeight + 1, element.Name);
            }
            Rect time = Bounds(window.FocusTimeText, panel);
            Assert.IsTrue(Bounds(window.FocusTotalText, panel).Bottom <= Bounds(window.FocusSoundToggle, panel).Top);
            Assert.IsTrue(Bounds(window.FocusSoundToggle, panel).Right <= Bounds(window.FocusSoundHint, panel).Left);
            Assert.IsTrue(Bounds(window.FocusSoundToggle, panel).Bottom <= Bounds(window.FocusSoundSelector, panel).Top);
            Assert.IsTrue(Bounds(window.FocusSoundSelector, panel).Right <= Bounds(window.FocusSoundPreviewButton, panel).Left);
            Assert.IsTrue(Bounds(window.FocusSoundSelector, panel).Bottom <= Bounds(window.BreakSoundSelector, panel).Top);
            Assert.IsTrue(Bounds(window.BreakSoundSelector, panel).Right <= Bounds(window.BreakSoundPreviewButton, panel).Left);
            Assert.IsTrue(window.FocusSoundSelector.ActualWidth >= 150);
            Rect hint = Bounds(window.FocusHintText, panel);
            Assert.IsTrue(time.Right <= hint.Left);
            FrameworkElement detailsRow = idle ? window.FocusPresets : window.FocusRoundDetails;
            Assert.IsTrue(time.Bottom <= Bounds(detailsRow, panel).Top);
            if (idle)
            {
                Assert.IsTrue(window.FocusDurationSlider.ActualWidth >= 100);
                Assert.IsTrue(Bounds(window.Focus25Button, panel).Bottom <= Bounds(window.FocusCustomControls, panel).Top);
                Assert.IsTrue(Bounds(window.FocusTotalText, panel).Bottom <= Bounds(window.Focus25Button, panel).Top);
            }
            if (completed)
                Assert.IsTrue(Bounds(window.FocusRoundDetails, panel).Bottom <= Bounds(window.FocusCompletionActions, panel).Top);
            if (window.FocusSkipBreakButton.Visibility == Visibility.Visible)
            {
                Assert.IsTrue(Bounds(window.FocusRoundDetails, panel).Bottom <= Bounds(window.FocusSkipBreakButton, panel).Top);
                Assert.IsTrue(Bounds(window.FocusSkipBreakButton, panel).Bottom <= Bounds(window.FocusPauseButton, panel).Top);
            }
            if (!idle)
            {
                Rect status = Bounds(window.FocusStatusButton, panel);
                Assert.IsTrue(status.Width >= window.FocusStatusButton.DesiredSize.Width);
                Assert.IsTrue(status.Right <= panel.ActualWidth);
                if (!completed)
                {
                    Rect quick = Bounds(window.FocusQuickPauseButton, panel);
                    Assert.IsTrue(quick.Width >= 80 && quick.Right <= panel.ActualWidth);
                    Assert.IsTrue(status.Right < quick.Left);
                    Assert.IsTrue(quick.Bottom <= Bounds(window.ExpandedCommands, panel).Top);
                }
            }
            if (window.FocusEndTimeText.Visibility == Visibility.Visible)
            {
                Rect endTime = Bounds(window.FocusEndTimeText, panel);
                Assert.IsTrue(endTime.Left >= time.Right && endTime.Right <= panel.ActualWidth);
                Assert.IsTrue(endTime.Top >= hint.Bottom && endTime.Bottom <= Bounds(detailsRow, panel).Top);
            }
            foreach (TabItem tab in window.ControlPanelTabs.Items)
            {
                Assert.IsTrue(tab.ActualWidth >= 70, "五个页签都应保留可点击宽度。");
                Assert.IsTrue(Bounds(tab, panel).Right <= panel.ActualWidth);
            }
            SaveRender(panel, state, scale);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(2d)]
    public void CollapsedFocus_PauseAndStatusFitCompactWidth(double scale)
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            window.FocusDurationSlider.Value = 180;
            Click(window.FocusCustomStartButton);
            Click(window.FocusQuickPauseButton);
            var panel = window.ControlPanel;
            window.RootGrid.Children.Remove(panel);
            panel.Margin = new Thickness(0);
            var stage = new Grid();
            stage.Children.Add(panel);
            using var source = new OffscreenSource(stage);
            VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
            stage.Measure(new Size(318, double.PositiveInfinity));
            stage.Arrange(new Rect(new Point(), stage.DesiredSize));
            stage.UpdateLayout();
            Assert.AreEqual(Visibility.Collapsed, window.ExpandedCommands.Visibility);
            Assert.AreEqual(318d, panel.ActualWidth, 1);
            Rect status = Bounds(window.FocusStatusButton, panel);
            Rect quick = Bounds(window.FocusQuickPauseButton, panel);
            Assert.IsTrue(status.Width >= window.FocusStatusButton.DesiredSize.Width);
            Assert.IsTrue(status.Right < quick.Left);
            Assert.IsTrue(quick.Width >= 80 && quick.Right <= panel.ActualWidth - 8);
            Assert.IsTrue(panel.ActualHeight <= 100);
            SaveRender(panel, "compact-paused", scale);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    private static void SaveRender(FrameworkElement panel, string state, double scale)
    {
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_FOCUS_QA_DIR");
        if (string.IsNullOrEmpty(directory)) return;
        Directory.CreateDirectory(directory);
        var image = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth * scale),
            (int)Math.Ceiling(panel.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        image.Render(panel);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var output = File.Create(Path.Combine(directory, $"focus-{state}-{scale}.png"));
        encoder.Save(output);
    }

    private static Rect Bounds(FrameworkElement element, Visual parent) =>
        element.TransformToAncestor(parent).TransformBounds(new Rect(element.RenderSize));

    private static MouseButtonEventArgs MouseDown() => new(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
    {
        RoutedEvent = Mouse.PreviewMouseDownEvent
    };

    private static DispatcherTimer GetTimer(MainWindow window) => (DispatcherTimer)typeof(MainWindow)
        .GetField("_focusTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    internal sealed class OffscreenSource : PresentationSource, IDisposable
    {
        private readonly Visual _root;
        private bool _disposed;
        public OffscreenSource(Visual root) { _root = root; AddSource(); RootChanged(null, root); }
        public override Visual RootVisual { get => _root; set => throw new NotSupportedException(); }
        public override bool IsDisposed => _disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
        public void Dispose() { RootChanged(_root, null); RemoveSource(); _disposed = true; }
    }
}
