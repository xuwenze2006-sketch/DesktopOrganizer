using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusSoundSelectionTests
{
    [STATestMethod]
    public void FocusAndBreak_OfferIndependentSoundChoices_WithoutEnablingSound()
    {
        var window = new MainWindow(false);
        try
        {
            var focus = window.FindName("FocusSoundSelector") as ComboBox;
            var rest = window.FindName("BreakSoundSelector") as ComboBox;
            Assert.IsNotNull(focus, "Focus completion needs a sound selector.");
            Assert.IsNotNull(rest, "Break completion needs its own sound selector.");
            Assert.AreEqual(5, focus.Items.Count);
            Assert.AreEqual(5, rest.Items.Count);
            Assert.AreEqual(FocusSoundKind.SoftChime, focus.SelectedValue);
            Assert.AreEqual(FocusSoundKind.ClearBell, rest.SelectedValue);
            focus.ApplyTemplate();
            var surface = (Grid)VisualTreeHelper.GetChild(focus, 0);
            var selectedLabel = surface.Children.OfType<ContentPresenter>().Single();
            selectedLabel.ApplyTemplate();
            Assert.AreEqual("柔和钟声", ((TextBlock)VisualTreeHelper.GetChild(selectedLabel, 0)).Text);
            Assert.AreEqual(false, window.FocusSoundToggle.IsChecked);
            Assert.IsFalse((bool)typeof(MainWindow).GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void SoundSelectorAndItsContent_DoNotClearDesktopSelection()
    {
        var selector = new ComboBox
        {
            Template = new ControlTemplate(typeof(ComboBox))
            { VisualTree = new FrameworkElementFactory(typeof(TextBlock), "SelectedSoundText") }
        };
        selector.ApplyTemplate();
        var text = (TextBlock)selector.Template.FindName("SelectedSoundText", selector);
        Assert.IsFalse(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, selector));
        Assert.IsFalse(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, text));
        Assert.IsTrue(MainWindow.ShouldClearItemSelectionFromRootPointer(MouseButton.Left, ModifierKeys.None, new Border()));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void StartupFactory_OwnsTypedPlayer_WhileOfflineConstructorRemainsSilent(bool quiet)
    {
        var factory = typeof(MainWindow).GetMethod("CreateForStartup", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(factory, "The real startup path must use an owned typed sound player.");
        var window = (MainWindow)factory.Invoke(null, [quiet, null])!;
        try
        {
            var player = typeof(MainWindow).GetField("_focusSoundPlayer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window);
            var play = (Action<FocusSoundKind>)typeof(MainWindow).GetField("_playFocusSound", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Assert.IsInstanceOfType<FocusSoundPlayer>(player);
            Assert.AreSame(player, play.Target);
            Assert.AreEqual(quiet ? Visibility.Collapsed : Visibility.Hidden, window.ControlPanel.Visibility,
                "Normal startup keeps the panel hidden until its loaded placement is ready; quiet startup stays collapsed.");
            window.DisposeFocusCountdown();
            Assert.ThrowsExactly<ObjectDisposedException>(() => play(FocusSoundKind.SoftChime)); // Throws before audio APIs.
        }
        finally { window.DisposeFocusCountdown(); }
        var offline = new MainWindow(false);
        try
        {
            Assert.IsNull(typeof(MainWindow).GetField("_focusSoundPlayer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(offline));
            Click(offline.FocusSoundPreviewButton);
            Click(offline.BreakSoundPreviewButton);
        }
        finally { offline.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EscapeDuringSoundSelection_IsLeftForDropDown_AndKeepsDesktopSelection(bool rest)
    {
        var window = new MainWindow(false);
        try
        {
            var selected = (HashSet<string>)typeof(MainWindow).GetField("_selectedItemNames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            selected.Add("selected.txt");
            using var source = new FocusCountdownUiTests.OffscreenSource(window);
            Invoke(window, "FocusSoundSelector_DropDownOpened", rest ? window.BreakSoundSelector : window.FocusSoundSelector, EventArgs.Empty);
            var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            // 离屏生成的 Esc 事件不包含修饰键，不应读取运行测试时的真实键盘。
            window.HandleDesktopPreviewKey(key, ModifierKeys.None);
            Assert.IsFalse(key.Handled, "The dropdown must receive Escape itself.");
            Assert.IsTrue(selected.Contains("selected.txt"));
            Invoke(window, "FocusSoundSelector_DropDownClosed", rest ? window.BreakSoundSelector : window.FocusSoundSelector, EventArgs.Empty);
            key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.HandleDesktopPreviewKey(key, ModifierKeys.Control);
            Assert.IsFalse(key.Handled);
            Assert.IsTrue(selected.Contains("selected.txt"));
            key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            window.HandleDesktopPreviewKey(key, ModifierKeys.None);
            Assert.IsTrue(key.Handled, "Normal desktop Escape routing resumes after the dropdown closes.");
            Assert.AreEqual(0, selected.Count);
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EachChoice_RoutesPreviewAndNaturalCompletionToTheSelectedPhase(bool rest)
    {
        var clock = new ManualFocusTimeProvider();
        var played = new List<FocusSoundKind>();
        var window = new MainWindow(false, focusTimeProvider: clock, playSelectedFocusSound: played.Add);
        try
        {
            var selector = rest ? window.BreakSoundSelector : window.FocusSoundSelector;
            foreach (var kind in Enum.GetValues<FocusSoundKind>())
            {
                selector.SelectedValue = kind;
                Assert.AreEqual(0, played.Count, "Selection alone must remain silent.");
                Click(rest ? window.BreakSoundPreviewButton : window.FocusSoundPreviewButton);
                CollectionAssert.AreEqual(new[] { kind }, played);
                Assert.AreEqual(false, window.FocusSoundToggle.IsChecked);
                played.Clear();
                window.FocusSoundToggle.IsChecked = true;
                Click(rest ? window.FocusBreakButton : window.Focus25Button);
                clock.Advance(TimeSpan.FromMinutes(rest ? 5 : 25));
                window.RefreshFocusCountdown();
                window.RefreshFocusCountdown();
                CollectionAssert.AreEqual(new[] { kind }, played);
                played.Clear();
                window.FocusSoundToggle.IsChecked = false;
                Click(window.FocusResetButton);
            }
            Assert.IsFalse(LayoutDirty(window));
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void ChangingChoices_IsSilent_AndSeparateMemoryWindowsHaveIndependentPreferences()
    {
        var clock = new ManualFocusTimeProvider();
        var played = new List<FocusSoundKind>();
        var window = new MainWindow(false, focusTimeProvider: clock, playSelectedFocusSound: played.Add);
        try
        {
            Click(window.Focus25Button);
            clock.Advance(TimeSpan.FromMinutes(2));
            window.RefreshFocusCountdown();
            window.FocusSoundSelector.SelectedIndex = 2;
            window.BreakSoundSelector.SelectedIndex = 1;
            Assert.AreEqual("23:00", window.FocusTimeText.Text);
            Assert.AreEqual(0, played.Count);
            window.FocusSoundToggle.IsChecked = true;
            clock.Advance(TimeSpan.FromMinutes(23));
            window.RefreshFocusCountdown();
            CollectionAssert.AreEqual(new[] { FocusSoundKind.WoodTap }, played);
            Click(window.FocusNextBreakButton);
            window.FocusSoundToggle.IsChecked = false;
            clock.Advance(TimeSpan.FromMinutes(5));
            window.RefreshFocusCountdown();
            window.BreakSoundSelector.SelectedIndex = 4;
            window.FocusSoundToggle.IsChecked = true;
            window.RefreshFocusCountdown();
            Assert.AreEqual(1, played.Count, "A muted completed round must never replay after selection or enabling sound.");
            Assert.IsFalse(LayoutDirty(window));
            var nextWindow = new MainWindow(false);
            try
            {
                Assert.AreEqual(0, nextWindow.FocusSoundSelector.SelectedIndex);
                Assert.AreEqual(1, nextWindow.BreakSoundSelector.SelectedIndex);
                Assert.AreEqual(false, nextWindow.FocusSoundToggle.IsChecked);
            }
            finally { nextWindow.DisposeFocusCountdown(); }
        }
        finally { window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ChoosingEitherSound_HoldsPanelOpenUntilDropDownCloses(bool rest)
    {
        var window = new MainWindow(false);
        var collapse = (DispatcherTimer)typeof(MainWindow).GetField("_controlPanelAutoCollapseTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        try
        {
            window.ControlPanel.Visibility = Visibility.Visible;
            Click(window.PanelExpanderButton);
            window.ControlPanelTabs.SelectedItem = window.FocusCommandTab;
            Assert.IsTrue(collapse.IsEnabled);
            var selector = rest ? window.BreakSoundSelector : window.FocusSoundSelector;
            // Dispatch the same handlers without opening a native popup or showing the window.
            Invoke(window, "FocusSoundSelector_DropDownOpened", selector, EventArgs.Empty);
            Assert.IsFalse(collapse.IsEnabled);
            Invoke(window, "ScheduleControlPanelAutoCollapse");
            Assert.IsFalse(collapse.IsEnabled);
            Invoke(window, "ControlPanelAutoCollapseTimer_Tick", null, EventArgs.Empty);
            Assert.AreEqual(Visibility.Visible, window.ExpandedCommands.Visibility);
            Invoke(window, "FocusSoundSelector_DropDownClosed", selector, EventArgs.Empty);
            Assert.IsTrue(collapse.IsEnabled);
            Invoke(window, "ControlPanelAutoCollapseTimer_Tick", null, EventArgs.Empty);
            Assert.AreEqual(Visibility.Collapsed, window.ExpandedCommands.Visibility);
        }
        finally { collapse.Stop(); window.DisposeFocusCountdown(); }
    }

    [STATestMethod]
    public void DisposedWindow_BothPreviewsAndLateCompletionRemainSilent()
    {
        var played = new List<FocusSoundKind>();
        var clock = new ManualFocusTimeProvider();
        var window = new MainWindow(false, focusTimeProvider: clock, playSelectedFocusSound: played.Add);
        window.FocusSoundToggle.IsChecked = true;
        Click(window.FocusBreakButton);
        window.DisposeFocusCountdown();
        Click(window.FocusSoundPreviewButton);
        Click(window.BreakSoundPreviewButton);
        clock.Advance(TimeSpan.FromMinutes(5));
        window.RefreshFocusCountdown();
        Assert.AreEqual(0, played.Count);
        window.DisposeFocusCountdown();
    }

    private static bool LayoutDirty(MainWindow window) => (bool)typeof(MainWindow)
        .GetField("_layoutDirty", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static void Invoke(MainWindow window, string name, params object?[] args) => typeof(MainWindow)
        .GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, args);
}
