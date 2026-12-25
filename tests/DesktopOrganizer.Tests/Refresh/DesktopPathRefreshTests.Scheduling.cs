using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

public sealed partial class DesktopPathRefreshTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scheduling_ImmediateRefreshAbsorbsOlderNotifications(bool clear)
    {
        using var f = new Fixture(safeMode: false);
        var recorder = WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.Invoke("ScheduleDesktopRefresh", false);
        f.Invoke("RequestDesktopRefresh", clear, "立即刷新完成");

        Assert.IsFalse(f.HasPendingRefresh);
        f.WaitForWatcherRecovery();
        Assert.AreEqual(1, ScanCount(recorder));
        Assert.AreEqual(generation + (clear ? 1 : 0), f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual("立即刷新完成", f.Window.StatusText.Text);
    }

    [STATestMethod]
    public void Scheduling_NotificationAfterEnumerationStillNeedsAnotherRead()
    {
        using var f = new Fixture(safeMode: false);
        WarmUp(f);
        var recorder = RequestScanBeforeUiCallback(f);
        f.Invoke("ScheduleDesktopRefresh", false);
        f.WaitForWatcherRecovery();
        Assert.AreEqual(2, ScanCount(recorder));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scheduling_MenuOpensDuringScanDefersCacheClearAndFeedback(bool safeMode)
    {
        using var f = new Fixture(safeMode);
        var recorder = WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.Invoke("RequestDesktopRefresh", true, "手动刷新完成");
        Assert.IsTrue(SpinWait.SpinUntil(() => ScanCount(recorder) == 1, TimeSpan.FromSeconds(5)));
        f.Set("_desktopShellMenuActive", 1);
        f.WaitForRefreshIdle();
        Assert.AreEqual(generation, f.Field<int>("_iconVisualGeneration"));
        Assert.AreNotEqual("手动刷新完成", f.Window.StatusText.Text);
        Assert.AreEqual(!safeMode, f.HasPendingRefresh);

        f.Set("_desktopShellMenuActive", 0);
        if (safeMode) f.Synchronize();
        else f.WaitForWatcherRecovery();
        Assert.AreEqual(generation + 1, f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual("手动刷新完成", f.Window.StatusText.Text);
        Assert.AreEqual(2, ScanCount(recorder));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scheduling_OpenMenuHoldsBurstWithoutReadingOrLosingNewerStatus(bool cancel)
    {
        using var f = new Fixture(safeMode: false);
        var recorder = WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.Set("_desktopShellMenuActive", 1);
        f.Invoke("RequestDesktopRefresh", true, "手动刷新完成");
        f.Invoke("RequestDesktopRefresh", false, "新提示");
        f.Invoke("RequestDesktopRefresh", false, null);
        f.WaitForRefreshIdle();
        Assert.AreEqual(0, ScanCount(recorder));
        Assert.IsTrue(f.HasPendingRefresh);
        if (cancel)
        {
            f.Invoke("CancelScheduledDesktopRefresh");
            f.Invoke("CancelActiveDesktopRefresh");
        }
        f.Set("_desktopShellMenuActive", 0);
        f.Invoke("RequestDesktopRefresh", false, null);
        f.WaitForWatcherRecovery();
        Assert.AreEqual(1, ScanCount(recorder));
        Assert.AreEqual(generation + (cancel ? 0 : 1), f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual(!cancel, f.Window.StatusText.Text == "新提示");
    }

    [STATestMethod]
    public void Scheduling_RecoveryCancelsRetryWithoutLosingRebindRead()
    {
        using var f = new Fixture(safeMode: false);
        WarmUp(f);
        f.CommonPath = string.Empty;
        f.Refresh();
        Assert.IsTrue(f.Window.HasPendingScanRetry);
        f.CommonPath = f.Common;
        f.Refresh();
        Assert.IsFalse(f.Window.HasPendingScanRetry);
        Assert.IsTrue(f.HasPendingRefresh);
    }

    [STATestMethod]
    public void Scheduling_FirstReadBlockedByAppMenuResumesAfterClose()
    {
        using var f = new Fixture(safeMode: false);
        var menu = new ContextMenu();
        f.Invoke("TrackGroupContextMenu", menu);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        f.Refresh();
        Assert.IsFalse(f.Field<bool>("_desktopSnapshotInitialized"));
        Assert.IsTrue(f.HasPendingRefresh);
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        f.WaitForWatcherRecovery();
        Assert.IsTrue(f.Field<bool>("_desktopSnapshotInitialized"));
        Assert.HasCount(2, f.Watchers);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scheduling_InFlightBurstRunsOnceMoreAndOnlyReportsLatestFeedback(bool newerFeedback)
    {
        using var f = new Fixture();
        var recorder = WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.Invoke("RequestDesktopRefresh", false, "先前请求");
        Assert.IsTrue(SpinWait.SpinUntil(() => ScanCount(recorder) == 1, TimeSpan.FromSeconds(5)));
        f.Invoke("RequestDesktopRefresh", true, null);
        f.Invoke("RequestDesktopRefresh", false, "最近请求");
        f.Invoke("RequestDesktopRefresh", false, null);
        if (newerFeedback) f.Window.StatusText.Text = "其他操作更新";
        f.WaitForRefreshIdle();
        Assert.AreEqual(2, ScanCount(recorder));
        Assert.AreEqual(generation + 1, f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual(newerFeedback ? "其他操作更新" : "最近请求", f.Window.StatusText.Text);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Scheduling_FailedManualReloadKeepsCacheClearOnlyUntilRecoveryOrCancel(bool cancel)
    {
        using var f = new Fixture(safeMode: false);
        WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.CommonPath = string.Empty;
        f.Refresh(clearIconCache: true);
        Assert.AreEqual(generation, f.Field<int>("_iconVisualGeneration"));
        if (cancel) f.Invoke("CancelActiveDesktopRefresh");
        f.CommonPath = f.Common;
        f.Refresh();
        f.Refresh();
        Assert.AreEqual(generation + (cancel ? 0 : 1), f.Field<int>("_iconVisualGeneration"));
        Assert.IsFalse(f.Window.HasPendingScanRetry);
    }

    [STATestMethod]
    public void Scheduling_SupersededPathKeepsManualRefreshForCurrentDesktop()
    {
        using var f = new Fixture();
        var recorder = WarmUp(f);
        int generation = f.Field<int>("_iconVisualGeneration");
        f.Invoke("RequestDesktopRefresh", true, "位置变更后刷新完成");
        Assert.IsTrue(SpinWait.SpinUntil(() => ScanCount(recorder) == 1, TimeSpan.FromSeconds(5)));
        f.UserPath = f.UserB;
        f.Resolver.Refresh();
        f.WaitForRefreshIdle();
        Assert.AreEqual(2, ScanCount(recorder));
        Assert.AreEqual(generation + 1, f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual("位置变更后刷新完成", f.Window.StatusText.Text);
    }

    private static DesktopRefreshPerformanceRecorder WarmUp(Fixture fixture)
    {
        fixture.Refresh();
        fixture.Invoke("CancelScheduledDesktopRefresh");
        return fixture.Window.RefreshPerformanceRecorder = new DesktopRefreshPerformanceRecorder();
    }

    private static int ScanCount(DesktopRefreshPerformanceRecorder recorder) =>
        recorder.Samples.Count(sample => sample.Stage == "scan");
}
