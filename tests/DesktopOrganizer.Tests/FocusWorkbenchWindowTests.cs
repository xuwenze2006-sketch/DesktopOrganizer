using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusWorkbenchWindowTests
{
    [STATestMethod]
    public void RealTaskButtons_ValidateDraftsSelectWithoutStartingAndCompleteReopenDelete()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.NewTaskBox.Text = "   ";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("   ", window.NewTaskBox.Text);
        Assert.AreEqual(Visibility.Visible, window.ErrorPanel.Visibility);
        window.NewTaskBox.Text = new string('长', 121);
        test.Click(window.AddTaskButton);
        Assert.AreEqual(0, test.Controller.State.Tasks.Length);
        window.NewTaskBox.Text = "  阅读一章  ";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("", window.NewTaskBox.Text);
        Assert.AreEqual("阅读一章", test.Controller.State.Tasks.Single().Title);
        test.Click(window.SelectTaskButton);
        Assert.AreEqual(test.Controller.State.Tasks.Single().Id, test.Controller.State.SelectedTaskId);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
        window.TaskNameBox.Text = "阅读两章";
        test.Click(window.RenameTaskButton);
        Assert.AreEqual("阅读两章", test.Controller.State.Tasks.Single().Title);
        test.Click(window.CompleteTaskButton);
        Assert.IsTrue(test.Controller.State.Tasks.Single().IsCompleted);
        Assert.IsNull(test.Controller.State.SelectedTaskId);
        test.Click(window.CompleteTaskButton);
        Assert.IsFalse(test.Controller.State.Tasks.Single().IsCompleted);
        window.HideCompletedCheck.IsChecked = true;
        test.Click(window.CompleteTaskButton);
        Assert.AreEqual(0, window.TaskList.Items.Count);
        window.HideCompletedCheck.IsChecked = false;
        window.TaskList.SelectedIndex = 0;
        test.Confirm = false;
        test.Click(window.DeleteTaskButton);
        Assert.AreEqual(1, test.Controller.State.Tasks.Length);
        test.Confirm = true;
        test.Click(window.DeleteTaskButton);
        Assert.AreEqual(0, test.Controller.State.Tasks.Length);
        Assert.AreEqual(Visibility.Visible, window.EmptyTasksText.Visibility);
    }

    [STATestMethod]
    public void FailedSaves_KeepAddRenamePresetDraftsAndSelectionForRetry()
    {
        var store = new TrackingStore();
        using var test = new WorkbenchTest(store);
        var window = test.Window;
        store.FailState = true;
        window.NewTaskBox.Text = "不能丢失的新任务";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("不能丢失的新任务", window.NewTaskBox.Text);
        store.FailState = false;
        test.Click(window.AddTaskButton);
        object selected = window.TaskList.SelectedItem!;
        window.TaskNameBox.Text = "重命名草稿";
        store.FailState = true;
        test.Click(window.RenameTaskButton);
        Assert.AreSame(selected, window.TaskList.SelectedItem);
        Assert.AreEqual("重命名草稿", window.TaskNameBox.Text);
        Assert.AreEqual("不能丢失的新任务", test.Controller.State.Tasks.Single().Title);
        window.WorkbenchTabs.SelectedIndex = 2;
        window.PresetNameBox.Text = "方案草稿";
        window.PresetFocusBox.Text = "45";
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("方案草稿", window.PresetNameBox.Text);
        Assert.AreEqual("45", window.PresetFocusBox.Text);
        store.FailState = false;
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("方案草稿", test.Controller.State.Presets.Last().Name);
        test.Click(window.RetryButton);
        Assert.AreEqual(Visibility.Collapsed, window.ErrorPanel.Visibility);
    }

    [STATestMethod]
    public void RunningAndPausedFocus_LockCurrentTaskButBreakAllowsNextTarget()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.NewTaskBox.Text = "本轮";
        test.Click(window.AddTaskButton);
        test.Click(window.SelectTaskButton);
        test.Controller.Start(25, false);
        Assert.IsFalse(window.RenameTaskButton.IsEnabled);
        Assert.IsFalse(window.DeleteTaskButton.IsEnabled);
        Assert.IsFalse(window.SelectTaskButton.IsEnabled);
        Assert.IsFalse(window.FreeFocusButton.IsEnabled);
        test.Controller.PauseOrResume();
        Assert.IsFalse(window.CompleteTaskButton.IsEnabled);
        window.NewTaskBox.Text = "下轮";
        test.Click(window.AddTaskButton);
        Assert.IsTrue(window.RenameTaskButton.IsEnabled);
        Assert.IsFalse(window.SelectTaskButton.IsEnabled);
        test.Controller.Reset();
        test.Controller.Start(5, true);
        Assert.IsTrue(window.SelectTaskButton.IsEnabled);
        test.Click(window.SelectTaskButton);
        Assert.AreEqual("下轮", test.Controller.State.Tasks.Single(task => task.Id == test.Controller.State.SelectedTaskId).Title);
        Assert.IsNull(test.Controller.Active);
    }

    [STATestMethod]
    public void RealPresetButtons_KeepBuiltInsReadOnlyValidateSaveApplyAndDeleteWithoutStarting()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.WorkbenchTabs.SelectedIndex = 2;
        Assert.AreEqual(2, window.PresetList.Items.Count);
        Assert.AreEqual(Enum.GetValues<FocusSoundKind>().Length, window.PresetFocusSoundSelector.Items.Count);
        Assert.IsFalse(window.SavePresetButton.IsEnabled);
        Assert.IsFalse(window.DeletePresetButton.IsEnabled);
        window.PresetNameBox.Text = new string('名', 61);
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual(2, window.PresetList.Items.Count);
        window.PresetNameBox.Text = "深度阅读";
        window.PresetFocusBox.Text = "0";
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("0", window.PresetFocusBox.Text);
        window.PresetFocusBox.Text = "180";
        window.PresetRestBox.Text = "1";
        window.PresetFocusSoundSelector.SelectedValue = FocusSoundKind.WoodTap;
        window.PresetRestSoundSelector.SelectedValue = FocusSoundKind.Arpeggio;
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual(3, window.PresetList.Items.Count);
        Assert.IsTrue(window.SavePresetButton.IsEnabled);
        window.PresetNameBox.Text = "深度阅读修改";
        test.Click(window.SavePresetButton);
        test.Click(window.ApplyPresetButton);
        Assert.AreEqual(180, test.Controller.State.FocusMinutes);
        Assert.AreEqual(1, test.Controller.State.RestMinutes);
        Assert.AreEqual(FocusSoundKind.WoodTap, test.Controller.State.FocusSound);
        Assert.AreEqual(FocusSoundKind.Arpeggio, test.Controller.State.RestSound);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
        test.Controller.Start(1, false);
        Assert.IsFalse(window.ApplyPresetButton.IsEnabled);
        Assert.IsFalse(window.SaveAsPresetButton.IsEnabled);
        Assert.IsFalse(window.DeletePresetButton.IsEnabled);
        test.Controller.Reset();
        test.Click(window.DeletePresetButton);
        Assert.AreEqual(2, test.Controller.State.Presets.Length);
    }

    [STATestMethod]
    public void History_ReadsAllPagesForTotalsKeepsSnapshotsAndDoesNotReadOnTimerUpdates()
    {
        var store = new TrackingStore();
        DateTimeOffset started = new(2026, 10, 24, 23, 59, 45, TimeSpan.Zero);
        store.Inner.AppendHistory(Enumerable.Range(0, 103).Select(index => new FocusSessionRecord(
            index.ToString(), "deleted", "已删除任务原始快照", started, new DateOnly(2026, 10, 24), TimeSpan.Zero,
            started.AddSeconds(30), 1, TimeSpan.FromSeconds(1).Ticks, (FocusSessionOutcome)(index % 3))).ToArray());
        using var test = new WorkbenchTest(store);
        var window = test.Window;
        window.HistoryRangeSelector.SelectedIndex = 2;
        window.WorkbenchTabs.SelectedIndex = 1;
        Wait(window.PendingHistory);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        StringAssert.Contains(window.HistorySummaryText.Text, "00:01:43");
        StringAssert.Contains(window.HistorySummaryText.Text, "完成 35 轮");
        StringAssert.Contains(window.TaskHistorySummaryText.Text, "已删除任务原始快照");
        StringAssert.Contains((string)window.HistoryList.Items[0], "跨日，归开始日");
        Assert.IsTrue(store.Reads >= 3);
        test.Click(window.NextHistoryButton);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        test.Click(window.NextHistoryButton);
        Assert.AreEqual(3, window.HistoryList.Items.Count);
        Assert.IsFalse(window.NextHistoryButton.IsEnabled);
        test.Click(window.PreviousHistoryButton);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        int reads = store.Reads;
        for (int i = 0; i < 10; i++) test.Controller.Refresh();
        Drain();
        Assert.AreEqual(reads, store.Reads, "普通计时通知不能反复读取全部历史。");
        store.FailHistory = true;
        test.Click(window.RefreshHistoryButton);
        Wait(window.PendingHistory);
        Assert.AreEqual(50, window.HistoryList.Items.Count, "失败应保留已显示记录和页码。");
        Assert.AreEqual(Visibility.Visible, window.ErrorPanel.Visibility);
        store.FailHistory = false;
        test.Click(window.RefreshHistoryButton);
        Wait(window.PendingHistory);
        Assert.AreEqual(Visibility.Collapsed, window.ErrorPanel.Visibility);
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void OffscreenLayout_EmptyAndLongContentKeepPrimaryActionsReachable(double scale)
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        foreach (Size size in new[] { new Size(600, 420), new Size(780, 560) })
        {
            Layout(window, size, scale, root =>
            {
                Assert.AreEqual(Visibility.Visible, window.EmptyTasksText.Visibility);
                Inside(window.AddTaskButton, root);
                Inside(window.SelectTaskButton, root);
                Inside(window.DeleteTaskButton, root);
            });
        }
        window.NewTaskBox.Text = new string('长', 120);
        test.Click(window.AddTaskButton);
        test.Click(window.SelectTaskButton);
        foreach (Size size in new[] { new Size(600, 420), new Size(780, 560) })
        {
            Layout(window, size, scale, root =>
            {
                Inside(window.CurrentTargetText, root);
                Inside(window.TaskList, root);
                Inside(window.TaskNameBox, root);
                Inside(window.CompleteTaskButton, root);
                Assert.IsTrue(window.TaskList.ActualHeight >= 25);
            });
            window.WorkbenchTabs.SelectedIndex = 1;
            Wait(window.PendingHistory);
            Layout(window, size, scale, root =>
            {
                Inside(window.RefreshHistoryButton, root);
                Inside(window.EmptyHistoryText, root);
                Inside(window.NextHistoryButton, root);
            });
            window.WorkbenchTabs.SelectedIndex = 2;
            window.PresetNameBox.Text = new string('方', 60);
            Layout(window, size, scale, root =>
            {
                Inside(window.PresetList, root);
                Inside(window.ApplyPresetButton, root);
                Inside(window.SaveAsPresetButton, root);
                Inside(window.DeletePresetButton, root);
            });
            window.WorkbenchTabs.SelectedIndex = 0;
        }
    }

    private static void Layout(Window window, Size size, double scale, Action<FrameworkElement> verify)
    {
        var root = (FrameworkElement)window.Content;
        root.Margin = new Thickness(0);
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        var available = new Size(size.Width - 32, size.Height - 64);
        root.Measure(available);
        root.Arrange(new Rect(new Point(), available));
        root.UpdateLayout();
        Drain();
        verify(root);
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_FOCUS_QA_DIR");
        if (directory is not null && scale == 1)
        {
            Directory.CreateDirectory(directory);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth,
                (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(directory,
                $"workbench-{((FocusWorkbenchWindow)window).WorkbenchTabs.SelectedIndex}-{size.Width}.png"));
            encoder.Save(output);
        }
    }
    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -0.1 && bounds.Top >= -0.1 &&
            bounds.Right <= root.ActualWidth + 0.1 && bounds.Bottom <= root.ActualHeight + 0.1,
            $"{element.Name}: {bounds}; available {root.RenderSize}");
    }
    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    private static void Wait(Task task)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(10)) { Drain(); Thread.Sleep(1); }
        Assert.IsTrue(task.IsCompleted, "离线UI操作须在10秒内完成。");
        task.GetAwaiter().GetResult();
        Drain();
    }

    private sealed class WorkbenchTest : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        public bool Confirm { get; set; } = true;
        public FocusWorkspaceController Controller { get; }
        public FocusWorkbenchWindow Window { get; }
        public WorkbenchTest(IFocusWorkspaceStore? store = null)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var clock = new ManualFocusTimeProvider();
            Controller = new(new FocusCountdown(clock), store ?? new MemoryFocusWorkspaceStore(), clock);
            Window = new(Controller, _ => Confirm);
            Wait(Window.PendingAction);
        }
        public void Click(Button button)
        {
            Assert.IsTrue(button.IsEnabled, $"操作须可用：{button.Name}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(Window.PendingAction);
            Wait(Window.PendingHistory);
        }
        public void Dispose()
        {
            Window.Close();
            Controller.Shutdown();
            Wait(Controller.FlushAsync());
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }
    private sealed class TrackingStore : IFocusWorkspaceStore
    {
        public MemoryFocusWorkspaceStore Inner { get; } = new();
        public bool FailState { get; set; }
        public bool FailHistory { get; set; }
        public int Reads { get; private set; }
        public FocusWorkspaceLoadResult Load() => Inner.Load();
        public void SaveState(FocusWorkspaceState next) { if (FailState) throw new IOException("模拟状态保存失败"); Inner.SaveState(next); }
        public void SaveCheckpoint(FocusCheckpoint next) => Inner.SaveCheckpoint(next);
        public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records) => Inner.AppendHistory(records);
        public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50)
        {
            Reads++;
            if (FailHistory) throw new IOException("模拟历史读取失败");
            return Inner.ReadHistory(fromDate, toDate, skip, take);
        }
    }
}
