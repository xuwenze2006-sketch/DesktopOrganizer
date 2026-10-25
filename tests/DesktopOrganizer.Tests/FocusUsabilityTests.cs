using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusUsabilityTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EarlyEnd_CanReturnWithoutLosingRunningOrPausedRound(bool paused)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = 17;
            Click(window.FocusCustomStartButton);
            clock.Advance(TimeSpan.FromMinutes(8));
            if (paused) Click(window.FocusPauseButton);
            Click(window.FocusResetButton);
            Assert.AreEqual("确认结束", window.FocusResetButton.Content);
            Assert.AreEqual("返回本轮", window.FocusPauseButton.Content);
            Assert.AreEqual("09:00", window.FocusTimeText.Text);
            clock.Advance(TimeSpan.FromSeconds(20));
            window.RefreshFocusCountdown();
            Assert.AreEqual(paused ? "09:00" : "08:40", window.FocusTimeText.Text);
            Click(window.FocusPauseButton);
            Assert.AreEqual(paused ? "继续计时" : "暂停计时", window.FocusPauseButton.Content);
            Assert.AreEqual("结束本轮", window.FocusResetButton.Content);
            Click(window.FocusResetButton);
            Click(window.FocusResetButton);
            Assert.AreEqual("17:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
            StringAssert.Contains(window.FocusRoundsText.Text, "0 轮");
            Assert.AreEqual("本次已专注 8 分钟", Find<TextBlock>(window, "FocusTotalText").Text);
            Assert.IsFalse(LayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void EndConfirmation_NaturalCompletionWinsAndDoesNotLeakIntoNextRound()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = 1;
            Click(window.FocusCustomStartButton);
            clock.Advance(TimeSpan.FromSeconds(59));
            Click(window.FocusResetButton);
            Assert.AreEqual("确认结束", window.FocusResetButton.Content);
            clock.Advance(TimeSpan.FromSeconds(1));
            window.RefreshFocusCountdown();
            Assert.AreEqual("另选时长", window.FocusResetButton.Content);
            StringAssert.Contains(window.FocusRoundsText.Text, "1 轮");
            Click(Find<Button>(window, "FocusNextFocusButton"));
            Assert.AreEqual("暂停计时", window.FocusPauseButton.Content);
            Assert.AreEqual("结束本轮", window.FocusResetButton.Content);
            Assert.AreEqual("01:00", window.FocusTimeText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EndConfirmation_ReturnOccupiesOriginalEndPosition(bool paused)
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.PanelExpanderButton);
            window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
            Click(window.Focus25Button);
            if (paused) Click(window.FocusPauseButton);
            var panel = window.ControlPanel;
            window.RootGrid.Children.Remove(panel);
            panel.Margin = new Thickness(0);
            var stage = new Grid();
            stage.Children.Add(panel);
            using var source = new FocusCountdownUiTests.OffscreenSource(stage);
            void Layout()
            {
                stage.Measure(new Size(438, double.PositiveInfinity));
                stage.Arrange(new Rect(new Point(), stage.DesiredSize));
                stage.UpdateLayout();
            }
            Rect Bounds(FrameworkElement element) => element.TransformToAncestor(window.FocusTimerCard)
                .TransformBounds(new Rect(element.RenderSize));
            Layout();
            Rect previousEnd = Bounds(window.FocusResetButton);
            Assert.IsTrue(previousEnd.Width > 0);
            Click(window.FocusResetButton);
            Layout();
            Rect cancel = Bounds(window.FocusPauseButton);
            Assert.IsTrue(cancel.Contains(previousEnd), "An accidental repeated click at the old end position must return to the round.");
            Assert.IsTrue(Bounds(window.FocusResetButton).Right < cancel.Left, "Confirmation must require a different click position.");
            Click(window.FocusPauseButton);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
            Assert.AreEqual(paused ? "继续计时" : "暂停计时", window.FocusPauseButton.Content);
            Assert.AreEqual("结束本轮", window.FocusResetButton.Content);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void OrganizerPause_NamesItsTargetAndKeepsFocusRunning()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Assert.AreEqual("暂停整理", window.QuickPauseButton.Content);
            Click(window.Focus25Button);
            typeof(MainWindow).GetMethod("SetOrganizerPaused", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, [true]);
            Assert.AreEqual("继续整理", window.QuickPauseButton.Content);
            clock.Advance(TimeSpan.FromMinutes(1));
            window.RefreshFocusCountdown();
            Assert.AreEqual("24:00", window.FocusTimeText.Text);
            Assert.AreEqual("暂停计时", window.FocusPauseButton.Content);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("1", 1)]
    [DataRow("180", 180)]
    [DataRow(" 97 ", 97)]
    public void DirectMinuteEntry_UpdatesPreviewWithoutStartingOrSaving(string text, int expected)
    {
        var window = new MainWindow(false);
        try
        {
            Assert.IsFalse(Find<Button>(window, "FocusDurationEditButton").Focusable);
            Edit(window, dialog =>
            {
                Assert.AreEqual("25", Find<TextBox>(dialog, "InputBox").Text);
                Find<TextBox>(dialog, "InputBox").Text = text;
                Assert.IsTrue(Find<Button>(dialog, "OkButton").IsEnabled);
                SetResult(dialog, text.Trim());
                return true;
            });
            Assert.AreEqual((double)expected, window.FocusDurationSlider.Value);
            Assert.AreEqual($"{expected:00}:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
            Assert.IsFalse(LayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("")]
    [DataRow("0")]
    [DataRow("181")]
    [DataRow("2.5")]
    [DataRow("-1")]
    [DataRow("abc")]
    public void DirectMinuteEntry_InvalidTextStaysEditableAndCannotConfirm(string text)
    {
        var window = new MainWindow(false);
        try
        {
            Edit(window, dialog =>
            {
                var input = Find<TextBox>(dialog, "InputBox");
                input.Text = text;
                Button confirm = Find<Button>(dialog, "OkButton");
                Assert.IsFalse(confirm.IsEnabled);
                Assert.AreEqual(Visibility.Visible, Find<TextBlock>(dialog, "ValidationText").Visibility);
                StringAssert.Contains(Find<TextBlock>(dialog, "ValidationText").Text, "1–180");
                Click(confirm); // A queued action must also respect validation.
                Assert.AreEqual(string.Empty, dialog.ResultText);
                input.Text = "97";
                Assert.IsTrue(confirm.IsEnabled);
                Assert.AreEqual(Visibility.Collapsed, Find<TextBlock>(dialog, "ValidationText").Visibility);
                return false;
            });
            Assert.AreEqual(25d, window.FocusDurationSlider.Value);
            Assert.AreEqual("25:00", window.FocusTimeText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("cancel")]
    [DataRow("running")]
    [DataRow("paused")]
    [DataRow("disposed")]
    [DataRow("closing")]
    public void DirectMinuteEntry_CancelAndLateConfirmationCannotOverwriteState(string change)
    {
        var window = new MainWindow(false);
        try
        {
            Edit(window, dialog =>
            {
                SetResult(dialog, "97");
                if (change is "running" or "paused") Click(window.Focus25Button);
                if (change == "paused") Click(window.FocusPauseButton);
                if (change == "disposed") window.DisposeFocusCountdown();
                if (change == "closing") typeof(MainWindow)
                    .GetField("_isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
                return change != "cancel";
            });
            Assert.AreEqual(25d, window.FocusDurationSlider.Value);
            Assert.AreEqual(change is "running" or "paused" ? "25:00" : "25:00", window.FocusTimeText.Text);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void DirectMinuteEntry_IsNotOfferedDuringRunningPausedOrDisposedState()
    {
        var window = new MainWindow(false);
        try
        {
            Click(window.Focus25Button);
            int calls = 0;
            bool? Presenter(SimpleInputDialog _) { calls++; return false; }
            Edit(window, Presenter);
            Click(window.FocusPauseButton);
            Edit(window, Presenter);
            window.DisposeFocusCountdown();
            Edit(window, Presenter);
            Assert.AreEqual(0, calls);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DirectMinuteEntry_HoldsPanelOpenUntilAcceptedOrCancelled(bool accepted)
    {
        var window = CreateExpandedFocus();
        try
        {
            var collapse = CollapseTimer(window);
            Assert.IsTrue(collapse.IsEnabled);
            Edit(window, dialog =>
            {
                Assert.IsFalse(collapse.IsEnabled, "Entering minutes must suspend the pending automatic collapse.");
                InvokePanelMethod(window, "ScheduleControlPanelAutoCollapse"); // Pointer leaves for the dialog.
                Assert.IsFalse(collapse.IsEnabled);
                InvokePanelMethod(window, "ControlPanelAutoCollapseTimer_Tick", null, EventArgs.Empty);
                Assert.AreEqual(Visibility.Visible, window.ExpandedCommands.Visibility);
                SetResult(dialog, "97");
                return accepted;
            });
            Assert.AreEqual(Visibility.Visible, window.ExpandedCommands.Visibility);
            Assert.AreEqual(accepted ? 97d : 25d, window.FocusDurationSlider.Value);
            Assert.AreEqual(Visibility.Visible, window.FocusCustomStartButton.Visibility);
            Assert.AreEqual(Visibility.Collapsed, window.FocusStatusButton.Visibility);
            Assert.IsFalse(LayoutDirty(window));
            Assert.IsTrue(collapse.IsEnabled, "The normal automatic collapse rule resumes after the editor closes.");
            InvokePanelMethod(window, "ControlPanelAutoCollapseTimer_Tick", null, EventArgs.Empty);
            Assert.AreEqual(Visibility.Collapsed, window.ExpandedCommands.Visibility);
        }
        finally { CollapseTimer(window).Stop(); window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void DirectMinuteEntry_RejectsReentryAndAllowsEditingAgainAfterFailure()
    {
        var window = CreateExpandedFocus();
        try
        {
            int nestedCalls = 0;
            Assert.ThrowsExactly<InvalidOperationException>(() => Edit(window, _ =>
            {
                Edit(window, nested => { nestedCalls++; return false; });
                throw new InvalidOperationException("test presenter failure");
            }));
            Assert.AreEqual(0, nestedCalls, "A pending click must not open a second editor.");
            Assert.IsTrue(CollapseTimer(window).IsEnabled);
            Edit(window, dialog => { SetResult(dialog, "41"); return true; });
            Assert.AreEqual(41d, window.FocusDurationSlider.Value);
            Assert.AreEqual("41:00", window.FocusTimeText.Text);
        }
        finally { CollapseTimer(window).Stop(); window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow("closing")]
    [DataRow("disposed")]
    [DataRow("hidden")]
    public void DirectMinuteEntry_ExitDoesNotRestartCollapseOrReopenHiddenPanel(string change)
    {
        var window = CreateExpandedFocus();
        try
        {
            Edit(window, _ =>
            {
                if (change == "closing") typeof(MainWindow).GetField("_isClosing", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, true);
                else if (change == "disposed") window.DisposeFocusCountdown();
                else window.ControlPanel.Visibility = Visibility.Collapsed;
                return false;
            });
            Assert.IsFalse(CollapseTimer(window).IsEnabled);
            if (change == "hidden") Assert.AreEqual(Visibility.Collapsed, window.ControlPanel.Visibility);
            Assert.AreEqual(25d, window.FocusDurationSlider.Value);
        }
        finally { CollapseTimer(window).Stop(); window.DisposeFocusCountdown(); }
    }

    private static MainWindow CreateExpandedFocus()
    {
        var window = new MainWindow(false);
        window.ControlPanel.Visibility = Visibility.Visible;
        Click(window.PanelExpanderButton);
        window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
        return window;
    }

    private static DispatcherTimer CollapseTimer(MainWindow window) => (DispatcherTimer)typeof(MainWindow)
        .GetField("_controlPanelAutoCollapseTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void InvokePanelMethod(MainWindow window, string name, params object?[] args) =>
        typeof(MainWindow).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);

    private static void Edit(MainWindow window, Func<SimpleInputDialog, bool?> presenter)
    {
        // Match the desktop-attached owner policy without showing either window.
        typeof(MainWindow).GetField("_isAttachedToDesktop", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, true);
        window.EditFocusDuration(presenter);
    }

    private static T Find<T>(Window window, string name) where T : FrameworkElement
    {
        var element = window.FindName(name) as T;
        Assert.IsNotNull(element, name);
        return element;
    }

    private static void SetResult(SimpleInputDialog dialog, string text) =>
        typeof(SimpleInputDialog).GetProperty(nameof(SimpleInputDialog.ResultText))!.SetValue(dialog, text);

    private static bool LayoutDirty(MainWindow window) => (bool)typeof(MainWindow)
        .GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
