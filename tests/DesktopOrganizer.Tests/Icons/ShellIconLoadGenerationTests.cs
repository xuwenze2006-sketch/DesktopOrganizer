using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ShellIconLoadGenerationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void AdvanceGeneration_ReleasesAllObsoleteQueuedReceiversWhileWorkerIsBlocked()
    {
        using var completed = new ManualResetEventSlim(false);
        using var loader = new HeldIconLoader();
        loader.HoldWorker();
        var obsoleteReceivers = new List<WeakReference<CompletionReceiver>>();

        for (int generation = 1; generation <= 8; generation++)
        {
            loader.Service.AdvanceGeneration(generation);
            for (int index = 0; index < 32; index++)
            {
                string name = $"obsolete-{generation}-{index}";
                obsoleteReceivers.Add(EnqueueReceiver(
                    loader.Service, Key(name, generation), name, 0, loader.Completions));
            }
        }

        WeakReference<CompletionReceiver> current = EnqueueReceiver(
            loader.Service, Key("current", 9), "current", 0, loader.Completions);
        WeakReference<CompletionReceiver> future = EnqueueReceiver(
            loader.Service, Key("future", 11), "future", 0, loader.Completions, completed);
        loader.Service.AdvanceGeneration(9);

        CollectReceivers();
        int aliveCount = obsoleteReceivers.Count(IsAlive);
        TestContext.WriteLine($"Obsolete queued receivers alive after GC: {aliveCount}/{obsoleteReceivers.Count}");
        Assert.IsTrue(loader.IsBlocked, "GC 检查时实际图标线程必须仍阻塞，不能依赖出队释放回调。");
        Assert.IsTrue(IsAlive(current), "当前代次的排队回调必须继续被保留。");
        Assert.IsTrue(IsAlive(future), "未来代次的排队回调必须继续被保留。");
        Assert.AreEqual(0, aliveCount, "推进代次后不应由队列继续引用任一过期回调。");
        GC.KeepAlive(loader);

        loader.ReleaseWorker();
        Assert.IsTrue(completed.Wait(Timeout), "当前和未来代次的工作应在释放线程后正常完成。");
        loader.StopAndJoin();
        CollectionAssert.AreEqual(new[] { "held", "current", "future" }, loader.Loads.ToArray());
        CollectionAssert.AreEqual(new[] { "held", "current", "future" }, loader.Completions.ToArray());
    }

    [TestMethod]
    public void AdvanceGeneration_ReleasesSupersededFutureReceiverWhenNoGenerationIsRemoved()
    {
        using var completed = new ManualResetEventSlim(false);
        using var loader = new HeldIconLoader();
        loader.HoldWorker();
        IconLoadRequestKey futureKey = Key("future-promoted", 5);
        WeakReference<CompletionReceiver> superseded = EnqueueReceiver(
            loader.Service, futureKey, "superseded", 9, loader.Completions);
        WeakReference<CompletionReceiver> latest = EnqueueReceiver(
            loader.Service, futureKey, "latest", 1, loader.Completions, completed);

        // 唯一 pending key 的 generation 为 5；这里没有任何旧代次可从字典删除。
        loader.Service.AdvanceGeneration(1);
        CollectReceivers();
        int aliveCount = IsAlive(superseded) ? 1 : 0;
        TestContext.WriteLine($"Superseded future receiver alive after GC: {aliveCount}/1");
        Assert.IsTrue(loader.IsBlocked, "旧回调必须在实际线程仍阻塞时释放。");
        Assert.IsTrue(IsAlive(latest), "提升优先级后的有效回调必须被保留。");
        Assert.AreEqual(0, aliveCount, "即使没有旧代次 pending，压缩队列也应释放被替代的回调。");
        GC.KeepAlive(loader);

        loader.ReleaseWorker();
        Assert.IsTrue(completed.Wait(Timeout), "保留的未来代次工作应正常完成。");
        loader.StopAndJoin();
        CollectionAssert.AreEqual(new[] { "held", "latest" }, loader.Loads.ToArray());
        CollectionAssert.AreEqual(new[] { "held", "latest" }, loader.Completions.ToArray());
    }

    [TestMethod]
    public void AdvanceGeneration_PreservesPrioritySequencePromotionAndInFlightCompletion()
    {
        using var completed = new ManualResetEventSlim(false);
        using var loader = new HeldIconLoader();
        loader.HoldWorker();
        EnqueueReceiver(loader.Service, Key("held", 0), "held-duplicate", 0, loader.Completions);
        EnqueueReceiver(loader.Service, Key("stale", 1), "stale", 0, loader.Completions);
        EnqueueReceiver(loader.Service, Key("future", 4), "future", 8, loader.Completions);
        IconLoadRequestKey promotedKey = Key("promoted", 2);
        EnqueueReceiver(loader.Service, promotedKey, "promoted-old", 9, loader.Completions);
        EnqueueReceiver(loader.Service, Key("A", 2), "A", 2, loader.Completions);
        EnqueueReceiver(loader.Service, Key("B", 2), "B", 2, loader.Completions);
        EnqueueReceiver(loader.Service, promotedKey, "promoted-latest", 2, loader.Completions);
        EnqueueReceiver(loader.Service, Key("urgent", 2), "urgent", 0, loader.Completions);
        EnqueueReceiver(loader.Service, Key("sentinel", 2), "sentinel", int.MaxValue,
            loader.Completions, completed);

        loader.Service.AdvanceGeneration(2);
        loader.Service.AdvanceGeneration(1);
        loader.Service.AdvanceGeneration(2);
        Assert.IsFalse(loader.Service.Enqueue(Key("rejected-old", 1), "rejected-old", 0,
            _ => loader.Completions.Enqueue("rejected-old")), "重复或较低代次不能使接收下限回退。");
        EnqueueReceiver(loader.Service, Key("accepted-current", 2), "accepted-current", 3,
            loader.Completions);

        loader.ReleaseWorker();
        Assert.IsTrue(completed.Wait(Timeout), "所有有效排队项应按优先级在 sentinel 之前完成。");
        loader.StopAndJoin();
        string[] expected =
        [
            "held", "urgent", "A", "B", "promoted-latest", "accepted-current", "future", "sentinel"
        ];
        CollectionAssert.AreEqual(expected, loader.Loads.ToArray(),
            "清理队列后须保留优先级、同优先级原始顺序以及最新提升记录，in-flight 重复请求不得再加载。");
        CollectionAssert.AreEqual(expected, loader.Completions.ToArray(),
            "已进入 loader 的旧代次仍只完成原始回调，过期排队项及被替代回调不得通知完成。");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<CompletionReceiver> EnqueueReceiver(
        ShellIconLoadService service,
        IconLoadRequestKey key,
        string name,
        int priority,
        ConcurrentQueue<string> completions,
        ManualResetEventSlim? completed = null)
    {
        var receiver = new CompletionReceiver(completions, name, completed);
        Assert.IsTrue(service.Enqueue(key, name, priority, receiver.OnCompleted));
        return new WeakReference<CompletionReceiver>(receiver);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive(WeakReference<CompletionReceiver> reference) =>
        reference.TryGetTarget(out _);

    private static void CollectReceivers()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
    }

    private static IconLoadRequestKey Key(string name, int generation) =>
        new(name, generation, cacheVersion: 0);

    private sealed class CompletionReceiver(
        ConcurrentQueue<string> completions,
        string name,
        ManualResetEventSlim? completed)
    {
        public void OnCompleted(IconLoadResult _)
        {
            completions.Enqueue(name);
            completed?.Set();
        }
    }

    private sealed class HeldIconLoader : IDisposable
    {
        private readonly ManualResetEventSlim _entered = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _worker;
        private int _heldLoadExited;

        public HeldIconLoader()
        {
            Service = new ShellIconLoadService(Load);
            _worker = (Thread)typeof(ShellIconLoadService)
                .GetField("_workerThread", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(Service)!;
        }

        public ShellIconLoadService Service { get; }
        public ConcurrentQueue<string> Loads { get; } = new();
        public ConcurrentQueue<string> Completions { get; } = new();
        public bool IsBlocked => _entered.IsSet && !_release.IsSet &&
            Volatile.Read(ref _heldLoadExited) == 0 && _worker.IsAlive;

        public void HoldWorker()
        {
            Assert.IsTrue(Service.Enqueue(Key("held", 0), "held", 0,
                _ => Completions.Enqueue("held")));
            Assert.IsTrue(_entered.Wait(Timeout), "实际图标线程应进入受控 loader。");
        }

        public void ReleaseWorker() => _release.Set();

        public void StopAndJoin()
        {
            _release.Set();
            Service.Dispose();
            Assert.IsTrue(_worker.Join(Timeout), "测试必须等待实际图标线程退出。");
        }

        public void Dispose()
        {
            StopAndJoin();
            _entered.Dispose();
            _release.Dispose();
        }

        private System.Windows.Media.Imaging.BitmapSource? Load(string itemLocation, string _)
        {
            Loads.Enqueue(itemLocation);
            if (itemLocation == "held")
            {
                _entered.Set();
                try
                {
                    if (!_release.Wait(Timeout))
                        throw new TimeoutException("测试未能释放受控图标提取。");
                }
                finally
                {
                    Volatile.Write(ref _heldLoadExited, 1);
                }
            }
            return null;
        }
    }
}
