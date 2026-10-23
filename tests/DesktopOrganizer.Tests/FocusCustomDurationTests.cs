using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Reflection;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusCustomDurationTests
{
    [STATestMethod]
    public void SliderAndThumb_DoNotClearDesktopSelection()
    {
        var slider = new Slider
        {
            Minimum = 1, Maximum = 180, Value = 30,
            Template = new ControlTemplate(typeof(Slider)) { VisualTree = new FrameworkElementFactory(typeof(Thumb), "TestThumb") }
        };
        slider.ApplyTemplate();
        slider.Measure(new Size(160, 28));
        slider.Arrange(new Rect(0, 0, 160, 28));
        var thumb = (Thumb)slider.Template.FindName("TestThumb", slider);
        Assert.IsNotNull(thumb);
        Assert.IsFalse(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, slider));
        Assert.IsFalse(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, thumb));
        Assert.IsTrue(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, new Border()));
    }

    [STATestMethod]
    public void CustomDuration_StartsChosenMinutes_AndLocksControlsWhileActive()
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            var slider = window.FindName("FocusDurationSlider") as Slider;
            var start = window.FindName("FocusCustomStartButton") as Button;
            Assert.IsNotNull(slider, "专注页应提供自定义分钟滑块。");
            Assert.IsNotNull(start);
            slider.Value = 17;
            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.AreEqual("17:00", window.FocusTimeText.Text);
            Assert.IsFalse(slider.IsEnabled);
            Assert.IsFalse(start.IsEnabled);
            window.FocusPauseButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsFalse(slider.IsEnabled, "暂停也不能覆盖本轮时长。");
            window.FocusResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.FocusResetButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.IsTrue(slider.IsEnabled);
            Assert.IsTrue(start.IsEnabled);
            Assert.AreEqual(17d, slider.Value, "结束本轮保留本次运行选择，便于重复开始。");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void StepButtons_RespectBoundsAndDoNotSaveOrChangeDesktopSelection()
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        try
        {
            var selected = (HashSet<string>)typeof(MainWindow).GetField("_selectedItemNames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            selected.Add("资料.pdf");
            window.FocusDurationSlider.Value = 1;
            Click(window.FocusLessButton);
            Assert.AreEqual(1d, window.FocusDurationSlider.Value);
            Assert.IsFalse(window.FocusLessButton.IsEnabled);
            Click(window.FocusMoreButton);
            Assert.AreEqual(2d, window.FocusDurationSlider.Value);
            Assert.AreEqual("2 分钟", window.FocusCustomMinutesText.Text);
            window.FocusDurationSlider.Value = 180;
            Click(window.FocusMoreButton);
            Assert.AreEqual(180d, window.FocusDurationSlider.Value);
            Assert.IsFalse(window.FocusMoreButton.IsEnabled);
            Click(window.FocusLessButton);
            Assert.AreEqual(179d, window.FocusDurationSlider.Value);
            CollectionAssert.AreEqual(new[] { "资料.pdf" }, selected.ToArray());
            Assert.IsFalse((bool)typeof(MainWindow).GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(1)]
    [DataRow(180)]
    public void CustomRounds_CompleteOnceAndRestoreControls(int minutes)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            window.FocusDurationSlider.Value = minutes;
            Click(window.FocusCustomStartButton);
            Assert.AreEqual($"{minutes:00}:00", window.FocusTimeText.Text);
            Assert.AreEqual(Visibility.Visible, window.FocusEndTimeText.Visibility);
            Assert.IsFalse(window.FocusDurationSlider.Focusable);
            Click(window.FocusMoreButton);
            Click(window.FocusLessButton);
            Assert.AreEqual((double)minutes, window.FocusDurationSlider.Value);
            // 即使失效的点击绕过禁用状态，也不能覆盖运行中或暂停中的计时。
            window.FocusDurationSlider.Value = 17;
            Click(window.FocusCustomStartButton);
            Assert.AreEqual($"{minutes:00}:00", window.FocusTimeText.Text);
            Click(window.FocusPauseButton);
            Click(window.FocusCustomStartButton);
            Assert.AreEqual($"{minutes:00}:00", window.FocusTimeText.Text);
            StringAssert.Contains(window.FocusEndTimeText.Text, "继续后");
            Click(window.FocusPauseButton);
            clock.Advance(TimeSpan.FromMinutes(minutes));
            window.RefreshFocusCountdown();
            window.RefreshFocusCountdown();
            Assert.AreEqual("00:00", window.FocusTimeText.Text);
            Assert.IsTrue(window.FocusCustomControls.IsEnabled);
            Assert.AreEqual(Visibility.Collapsed, window.FocusEndTimeText.Visibility);
            StringAssert.Contains(window.FocusRoundsText.Text, "1 轮");
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void Dispose_IgnoresLateCustomStartStepAndSliderEvents()
    {
        var window = new MainWindow(false, focusTimeProvider: new ManualFocusTimeProvider());
        window.DisposeFocusCountdown();
        Click(window.FocusCustomStartButton);
        Click(window.FocusMoreButton);
        Assert.AreEqual("30:00", window.FocusTimeText.Text);
        Assert.AreEqual(30d, window.FocusDurationSlider.Value);
        window.FocusDurationSlider.Value = 60;
        Assert.AreEqual("30 分钟", window.FocusCustomMinutesText.Text);
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [STATestMethod]
    [DataRow(0x001E, true)] // WM_TIMECHANGE
    [DataRow(0x000F, false)] // WM_PAINT
    public void SystemTimeMessage_RefreshesEstimateAndLocalZoneCacheWithoutRestart(int message, bool shouldRefresh)
    {
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock);
        try
        {
            Click(window.FocusCustomStartButton);
            Assert.AreEqual("预计今天 08:30 结束", window.FocusEndTimeText.Text);
            clock.UtcNow = clock.UtcNow.AddHours(1); // 单调时钟保持不变。
            TimeZoneInfo previousLocal = TimeZoneInfo.Local;
            object[] arguments = [IntPtr.Zero, message, IntPtr.Zero, IntPtr.Zero, false];
            typeof(MainWindow).GetMethod("WindowProc", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, arguments);
            Assert.AreEqual(shouldRefresh ? "预计今天 09:30 结束" : "预计今天 08:30 结束", window.FocusEndTimeText.Text);
            Assert.AreEqual("30:00", window.FocusTimeText.Text);
            Assert.AreEqual(!shouldRefresh, ReferenceEquals(previousLocal, TimeZoneInfo.Local));
            Assert.IsFalse((bool)arguments[4], "时间通知仍应交给后续窗口处理器。");
        }
        finally { window.DisposeFocusCountdown(); }
    }
}
