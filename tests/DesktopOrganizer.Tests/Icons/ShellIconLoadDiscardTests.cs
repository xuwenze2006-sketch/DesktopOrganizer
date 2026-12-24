using System.Collections.Concurrent;
using System.Reflection;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ShellIconLoadDiscardTests
{
    [TestMethod]
    public void DiscardPending_UsesExactKeysAndPreservesOrderInFlightAndReenqueue()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        using var drained = new ManualResetEventSlim(false);
        var loads = new ConcurrentQueue<string>();
        var completions = new ConcurrentQueue<string>();
        using var service = new ShellIconLoadService((location, _) =>
        {
            loads.Enqueue(location);
            if (location == "held")
            {
                entered.Set();
                if (!release.Wait(TimeSpan.FromSeconds(20)))
                    throw new TimeoutException("受控工作线程未释放。");
            }
            return null;
        });
        var worker = (Thread)typeof(ShellIconLoadService).GetField("_workerThread",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(service)!;
        void Enqueue(IconLoadRequestKey key, string location, int priority) =>
            Assert.IsTrue(service.Enqueue(key, location, priority, _ =>
            {
                completions.Enqueue(location);
                if (location == "sentinel") drained.Set();
            }));
        var held = new IconLoadRequestKey("held", 0, 0);
        var discarded = new IconLoadRequestKey("Path:Target", 2, 1);
        try
        {
            Enqueue(held, "held", 0);
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(20)), "真实STA工作线程未开始。");
            Enqueue(discarded, "discarded-before-promotion", 8);
            Enqueue(discarded, "discarded-promoted", 0);
            Enqueue(new("Path:Target", 2, 2), "other-version", 2);
            Enqueue(new("Path:Target", 3, 1), "other-generation", 2);
            Enqueue(new("other", 2, 1), "other-key", 2);
            Enqueue(new("promotion", 2, 1), "superseded", 9);
            Enqueue(new("promotion", 2, 1), "promoted", 1);
            Enqueue(new("urgent", 2, 1), "urgent", 0);

            // 缓存键大小写不敏感；指定在途项、未知项、重复项均不能影响剩余任务。
            service.DiscardPending([new("PATH:target", 2, 1), held, discarded, new("unknown", 2, 1)]);
            service.DiscardPending([]);
            service.DiscardPending([discarded]);
            Enqueue(discarded, "reenqueued", 2);
            Enqueue(held, "held-duplicate", 0);
            Enqueue(new("sentinel", 2, 1), "sentinel", int.MaxValue);
            release.Set();
            Assert.IsTrue(drained.Wait(TimeSpan.FromSeconds(20)), "队列未完成至最后一个请求。");
            string[] expected = ["held", "urgent", "promoted", "other-version", "other-generation",
                "other-key", "reenqueued", "sentinel"];
            CollectionAssert.AreEqual(expected, loads.ToArray());
            CollectionAssert.AreEqual(expected, completions.ToArray(),
                "仅取消精确的排队请求；保留在途完成、其他键/版本/代次、提升优先级和同级原始顺序。");
        }
        finally
        {
            release.Set();
            service.Dispose();
            Assert.IsTrue(worker.Join(TimeSpan.FromSeconds(20)), "必须等待真实工作线程退出。");
        }
        service.DiscardPending([discarded]); // 关闭后清理也不访问已释放的唤醒事件。
    }
}
