using System.Collections.Concurrent;
using System.IO;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ShellIconCallbackTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Promotion_AfterWorkerAndBeforeDispatcherUsesOneResult(bool shared)
    {
        var source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[4], 4);
        source.Freeze();
        int reads = 0;
        using var service = new ShellIconLoadService((_, key) =>
            key.StartsWith("sentinel", StringComparison.Ordinal) ? null :
            Interlocked.Increment(ref reads) == 1 ? source : null);
        using var f = new Fixture(iconLoadService: service);
        string first = shared ? "first.txt" : "tool.exe";
        var grouped = CreateImage(f, first, new GroupInfo { IsCollapsed = true });
        // STA 完成了第一次提取，但界面尚未执行回调。此时展开分组并在桌面增加同键图标。
        DrainWorker(service, "sentinel1");
        Assert.IsNull(grouped.Source);
        var expanded = CreateImage(f, first, new GroupInfo());
        var free = CreateImage(f, shared ? "second.txt" : first, null);
        DrainWorker(service, "sentinel2");
        f.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

        Assert.AreEqual(1, reads, "等待界面回填的图标不应再次进入提取队列。");
        Assert.AreSame(source, grouped.Source);
        Assert.AreSame(source, expanded.Source);
        Assert.AreSame(source, free.Source);
        Assert.AreSame(source, CreateImage(f, first, null).Source, "后建图标仍应直接复用缓存。");
        AssertNoWaiters(f);
    }

    [STATestMethod]
    public void DuplicateEmptyResult_KeepsCurrentIconForNewVisuals()
    {
        using var loader = new ControlledIconLoader();
        using var f = new Fixture(iconLoadService: loader.Service);
        var original = CreateImage(f, "first.txt", null);
        f.WaitForIcons();
        Assert.IsNotNull(original.Source);
        var request = new IconLoadRequestKey("ext:.txt", f.Field<int>("_iconVisualGeneration"), 0);
        f.Invoke("ApplyCompletedIconLoad", new IconLoadResult(request, null, TimeSpan.Zero));
        Assert.AreSame(original.Source, CreateImage(f, "second.txt", null).Source);
        Assert.AreEqual(1, loader.LoadCount);
    }

    [STATestMethod]
    public void Promotion_BeforeWorkerStillMovesVisibleIconAheadOfGroupedItems()
    {
        using var loader = new ControlledIconLoader();
        using var f = new Fixture(iconLoadService: loader.Service);
        loader.Hold();
        try
        {
            Assert.IsTrue(loader.Service.Enqueue(new("held", 0, 0), "held", 0, _ => { }));
            Assert.IsTrue(SpinWait.SpinUntil(() => loader.LoadCount == 1, Timeout));
            _ = CreateImage(f, "peer.exe", new GroupInfo());
            _ = CreateImage(f, "priority.exe", new GroupInfo { IsCollapsed = true });
            _ = CreateImage(f, "priority.exe", null);
        }
        finally { loader.Release(); }

        f.WaitForIcons();
        CollectionAssert.AreEqual(new[] { "held", "path:" + Path.Combine(f.UserA, "priority.exe"),
            "path:" + Path.Combine(f.UserA, "peer.exe") }, loader.LoadedKeys);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RejectedRequest_ReleasesWaitingVisuals(bool stopped)
    {
        using var service = new ShellIconLoadService((_, _) => null);
        using var f = new Fixture(iconLoadService: service);
        if (stopped) service.Dispose();
        else service.AdvanceGeneration(1);
        for (int i = 0; i < 8; i++) Assert.IsNull(CreateImage(f, $"{i}.txt", null).Source);
        AssertNoWaiters(f);
        Assert.IsEmpty(f.Field<Dictionary<string, BitmapSource?>>("_iconCache"));
    }

    [TestMethod]
    public void FailedExtraction_CompletesWithNullAndKeepsQueueRunning()
    {
        var completions = new ConcurrentQueue<IconLoadResult>();
        using var service = new ShellIconLoadService((location, _) =>
            location == "broken" ? throw new IOException("单个图标提取失败") : null);
        var worker = (Thread)typeof(ShellIconLoadService).GetField("_workerThread",
            BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(service)!;
        Assert.IsTrue(service.Enqueue(new("broken", 0, 0), "broken", 0, completions.Enqueue));
        Assert.IsTrue(service.Enqueue(new("next", 0, 0), "next", 0, completions.Enqueue));
        Assert.IsTrue(SpinWait.SpinUntil(() => completions.Count == 2 || !worker.IsAlive, Timeout));
        CollectionAssert.AreEqual(new[] { "broken", "next" },
            completions.Select(result => result.RequestKey.CacheKey).ToArray());
        Assert.IsNull(completions.First().Source);
        Assert.IsTrue(worker.IsAlive);
    }

    [TestMethod]
    public void AdvanceGeneration_AfterShutdownIsHarmless()
    {
        var service = new ShellIconLoadService((_, _) => null);
        service.Dispose();
        service.AdvanceGeneration(1);
        Assert.IsFalse(service.Enqueue(new("late", 1, 0), "late", 0, _ => { }));
    }

    private static Image CreateImage(Fixture f, string name, GroupInfo? group)
    {
        string path = Path.Combine(f.UserA, name);
        if (!File.Exists(path)) File.WriteAllText(path, "icon");
        var host = (Grid)f.Invoke("CreateAsyncIconElement", path, name, group, 42d, null)!;
        return host.Children.OfType<Image>().Single();
    }

    private static void DrainWorker(ShellIconLoadService service, string key)
    {
        using var drained = new ManualResetEventSlim(false);
        Assert.IsTrue(service.Enqueue(new(key, 0, 0), key, int.MaxValue, _ => drained.Set()));
        Assert.IsTrue(drained.Wait(Timeout));
    }

    private static void AssertNoWaiters(Fixture f)
    {
        Assert.AreEqual(0, f.Field<System.Collections.IDictionary>("_queuedIconLoads").Count);
        Assert.AreEqual(0, f.Field<System.Collections.IDictionary>("_pendingIconVisuals").Count);
    }
}
