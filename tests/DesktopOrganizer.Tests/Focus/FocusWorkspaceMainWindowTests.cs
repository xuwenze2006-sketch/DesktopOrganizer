using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusWorkspaceMainWindowTests
{
    [STATestMethod]
    public void SoundSelectors_UseRoundedWarmTemplatesAndKeepFiveIndependentChoices()
    {
        using var ui = new Fixture(new MemoryFocusWorkspaceStore());
        foreach (var selector in new[] { ui.Window.FocusSoundSelector, ui.Window.BreakSoundSelector })
        {
            selector.ApplyTemplate();
            var surface = (Border)selector.Template.FindName("SoundSurface", selector);
            Assert.AreEqual(new CornerRadius(7), surface.CornerRadius);
            Assert.AreEqual(FontWeights.Normal, selector.FontWeight);
            Assert.AreEqual(5, selector.Items.Count);
            Assert.IsInstanceOfType<System.Windows.Controls.Primitives.Popup>(selector.Template.FindName("PART_Popup", selector));
        }
        ui.Window.FocusSoundSelector.SelectedIndex = 4;
        Assert.AreEqual(1, ui.Window.BreakSoundSelector.SelectedIndex);
        Assert.IsFalse(ui.Window.FocusSoundToggle.IsChecked == true);
    }

    [STATestMethod]
    public void MainActions_RecordLockedTaskAndOnlyActualFocusedTime()
    {
        var store = new MemoryFocusWorkspaceStore();
        var state = store.Load().State;
        store.SaveState(state with { Revision = 1, SelectedTaskId = "task", Tasks =
            [new("task", "准备计算物理作业", false, DateTimeOffset.UtcNow)] });
        using var ui = new Fixture(store);
        Assert.AreEqual("准备计算物理作业", ui.Window.FocusTargetText.Text);
        Click(ui.Window.FocusStartSelectedButton);
        Assert.AreEqual("task", ui.Controller.Active!.TaskId);
        ui.Clock.Advance(TimeSpan.FromSeconds(10));
        Click(ui.Window.FocusPauseButton);
        ui.Clock.Advance(TimeSpan.FromMinutes(10));
        Click(ui.Window.FocusPauseButton);
        ui.Clock.Advance(TimeSpan.FromSeconds(10));
        Click(ui.Window.FocusResetButton);
        Click(ui.Window.FocusResetButton);
        Wait(ui.Controller.FlushAsync());
        var row = store.ReadHistory().Rows.Single();
        Assert.AreEqual("准备计算物理作业", row.TaskTitle);
        Assert.AreEqual(TimeSpan.FromSeconds(20).Ticks, row.FocusedTicks);
        Assert.AreEqual(FocusSessionOutcome.EarlyEnded, row.Outcome);
        Assert.IsFalse(store.Load().State.Tasks.Single().IsCompleted);
        Assert.IsFalse(Field<bool>(ui.Window, "_layoutDirty"));
    }

    [STATestMethod]
    public void PreferencesPersistAcrossMemoryWindows_WhileMasterSoundAlwaysStartsOff()
    {
        var store = new MemoryFocusWorkspaceStore();
        using (var ui = new Fixture(store))
        {
            ui.Window.FocusDurationSlider.Value = 39;
            ui.Window.FocusSoundSelector.SelectedIndex = 2;
            ui.Window.BreakSoundSelector.SelectedIndex = 3;
            ui.Window.FocusSoundToggle.IsChecked = true;
            Wait(ui.Window.SaveFocusPreferencesAsync());
            Assert.IsFalse(Field<bool>(ui.Window, "_layoutDirty"));
        }
        using var restored = new Fixture(store);
        Assert.AreEqual(39d, restored.Window.FocusDurationSlider.Value);
        Assert.AreEqual(2, restored.Window.FocusSoundSelector.SelectedIndex);
        Assert.AreEqual(3, restored.Window.BreakSoundSelector.SelectedIndex);
        Assert.IsFalse(restored.Window.FocusSoundToggle.IsChecked == true);
        Assert.AreEqual(FocusCountdownState.Idle, restored.Controller.Countdown.State);
    }

    [STATestMethod]
    public void ApplyingPresetAfterCompletion_ReplacesOldDraftAndNextRoundMinutes()
    {
        var store = new MemoryFocusWorkspaceStore();
        using var ui = new Fixture(store);
        Click(ui.Window.Focus25Button);
        ui.Clock.Advance(TimeSpan.FromMinutes(25));
        ui.Window.RefreshFocusCountdown();
        Wait(ui.Controller.FlushAsync());
        ui.Window.FocusDurationSlider.Value = 60; // A debounce draft in an already-open main panel.
        Wait(ui.Controller.ApplyPresetAsync("builtin-45-5"));
        Wait(ui.Window.SaveFocusPreferencesAsync());
        Assert.AreEqual(45d, ui.Window.FocusDurationSlider.Value);
        Assert.AreEqual("builtin-45-5", store.Load().State.SelectedPresetId);
        StringAssert.Contains(ui.Window.FocusNextFocusButton.Content.ToString()!, "45");
        Click(ui.Window.FocusNextFocusButton);
        Assert.AreEqual("45:00", ui.Window.FocusTimeText.Text);
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void SmallWorkArea_SettingsScrollAndPrimaryActionRemainsReachable(double scale)
    {
        using var ui = new Fixture(new MemoryFocusWorkspaceStore());
        var window = ui.Window;
        Assert.IsFalse(window.FocusSettingsExpander.IsExpanded);
        window.ControlPanel.Visibility = Visibility.Visible;
        Click(window.PanelExpanderButton);
        window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
        Drain();
        window.ApplyFocusPanelBounds(new Rect(0, 0, 380, 400));
        var panel = window.ControlPanel;
        window.RootGrid.Children.Remove(panel);
        panel.Margin = new Thickness();
        var stage = new Grid();
        stage.Children.Add(panel);
        using var source = new FocusCountdownUiTests.OffscreenSource(stage);
        VisualTreeHelper.SetRootDpi(stage, new DpiScale(scale, scale));
        void Layout()
        {
            stage.Measure(new Size(380, double.PositiveInfinity));
            stage.Arrange(new Rect(new Point(), stage.DesiredSize));
            stage.UpdateLayout();
        }
        Layout();
        Assert.IsTrue(panel.ActualWidth <= 380);
        Assert.IsTrue(panel.ActualHeight <= 400);
        InsideViewport(window.FocusStartSelectedButton, window.FocusCardScroll);
        window.FocusSettingsExpander.IsExpanded = true;
        Layout();
        Assert.IsTrue(window.FocusCardScroll.ScrollableHeight > 0);
        Assert.IsFalse(Field<DispatcherTimer>(window, "_controlPanelAutoCollapseTimer").IsEnabled);
        window.FocusCardScroll.ScrollToEnd();
        Layout();
        InsideViewport(window.BreakSoundPreviewButton, window.FocusCardScroll);
        window.FocusCardScroll.ScrollToHome();
        Layout();
        InsideViewport(window.FocusStartSelectedButton, window.FocusCardScroll);
    }

    private static void InsideViewport(FrameworkElement element, ScrollViewer viewport)
    {
        var bounds = element.TransformToAncestor(viewport).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -1 && bounds.Top >= -1 &&
            bounds.Right <= viewport.ActualWidth + 1 && bounds.Bottom <= viewport.ActualHeight + 1,
            $"{element.Name}: {bounds}; viewport {viewport.RenderSize}");
    }
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static T Field<T>(object value, string name) => (T)value.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(value)!;
    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    private static void Wait(Task task)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(10)) { Drain(); Thread.Sleep(1); }
        Assert.IsTrue(task.IsCompleted, "离线异步操作须及时完成");
        task.GetAwaiter().GetResult();
        Drain();
    }
    private sealed class Fixture : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        public ManualFocusTimeProvider Clock { get; } = new();
        public MainWindow Window { get; }
        public FocusWorkspaceController Controller => Field<FocusWorkspaceController>(Window, "_focusWorkspace");
        public Fixture(MemoryFocusWorkspaceStore store)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Window = new(false, focusTimeProvider: Clock, focusWorkspaceStore: store);
            Wait(Controller.InitializeAsync());
            Wait(Controller.FlushAsync());
        }
        public void Dispose()
        {
            Window.DisposeFocusCountdown();
            Wait(Controller.FlushAsync());
            Field<DispatcherTimer>(Window, "_controlPanelAutoCollapseTimer").Stop();
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }
}
