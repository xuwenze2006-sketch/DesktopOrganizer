using System.Collections;
using System.IO;

namespace DesktopOrganizer.Tests;

public sealed partial class DesktopPathRefreshTests
{
    [STATestMethod]
    [DataRow("create")]
    [DataRow("delete")]
    [DataRow("rename")]
    [DataRow("error")]
    public void WatcherLifetime_RetiredCallbackCannotPublishIntoSamePathReplacement(string change)
    {
        using var fixture = new Fixture(safeMode: false);
        Assert.IsTrue(fixture.Apply(fixture.Resolver.Refresh()));
        var old = fixture.Watchers.Single(w => w.Path == fixture.UserA);
        fixture.Invoke("StartDesktopWatchers");
        fixture.Invoke("CancelScheduledDesktopRefresh");
        var current = fixture.Watchers.Single(w => w.Path == fixture.UserA);
        Assert.AreNotSame(old, current);

        Publish(fixture, old, change);

        Assert.IsEmpty(fixture.Field<IList>("_pendingDesktopRenames"));
        Assert.IsFalse(fixture.HasPendingRefresh, "旧监听即使路径相同也不能再发起刷新。");
        Publish(fixture, current, change);
        Assert.IsTrue(fixture.HasPendingRefresh, "本轮监听必须继续接受变化。");
        Assert.AreEqual(change == "rename" ? 1 : 0, fixture.Field<IList>("_pendingDesktopRenames").Count);
    }

    [STATestMethod]
    public void WatcherLifetime_ErrorOnPreviousDesktopCannotSuppressMigrationCatchUp()
    {
        using var fixture = new Fixture(safeMode: false);
        Assert.IsTrue(fixture.Apply(fixture.Resolver.Refresh()));
        var old = fixture.Watchers.Single(w => w.Path == fixture.UserA);
        Publish(fixture, old, "error");
        fixture.Invoke("CancelScheduledDesktopRefresh");

        fixture.UserPath = fixture.UserB;
        Assert.IsTrue(fixture.Apply(fixture.Resolver.Refresh()));

        Assert.IsTrue(fixture.HasPendingRefresh, "旧位置延迟重启不能让新位置跳过绑定后补读。");
    }

    [STATestMethod]
    public void WatcherLifetime_ReboundBeforeDelayedRestartDoesNotRestartOrRescanAgain()
    {
        using var fixture = new Fixture(safeMode: false);
        Assert.IsTrue(fixture.Apply(fixture.Resolver.Refresh()));
        Publish(fixture, fixture.Watchers.First(), "error");
        fixture.Invoke("CancelScheduledDesktopRefresh");
        fixture.Invoke("StartDesktopWatchers");
        var active = fixture.Watchers.ToArray();
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;

        fixture.WaitForWatcherRecovery();

        CollectionAssert.AreEqual(active, fixture.Watchers.ToArray());
        Assert.IsEmpty(recorder.Samples, "已失效的重启不能再扫描一次桌面。");
    }

    private static void Publish(Fixture fixture, FileSystemWatcher sender, string change)
    {
        switch (change)
        {
            case "error":
                fixture.Invoke("DesktopWatcher_Error", sender, new ErrorEventArgs(new InternalBufferOverflowException()));
                break;
            case "rename":
                fixture.Invoke("DesktopWatcher_Renamed", sender,
                    new RenamedEventArgs(WatcherChangeTypes.Renamed, fixture.UserPath, "new.txt", "old.txt"));
                break;
            default:
                fixture.Invoke("DesktopWatcher_Changed", sender, new FileSystemEventArgs(
                    change == "create" ? WatcherChangeTypes.Created : WatcherChangeTypes.Deleted,
                    fixture.UserPath, "item.txt"));
                break;
        }
    }
}
