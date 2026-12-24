using System.Reflection;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ShellIconLoadShutdownTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public void Dispose_DropsInFlightCompletionAndQueuedLoadsAfterReturning()
    {
        using var entered = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        int loadCount = 0;
        int completionCount = 0;
        var service = new ShellIconLoadService((_, _) =>
        {
            Interlocked.Increment(ref loadCount);
            entered.Set();
            if (!release.Wait(Timeout))
                throw new TimeoutException("测试未能释放受控图标提取。");
            return null;
        });
        Thread worker = GetWorker(service);

        try
        {
            Assert.IsTrue(service.Enqueue(Key("first"), "first", 0,
                _ => Interlocked.Increment(ref completionCount)));
            Assert.IsTrue(entered.Wait(Timeout), "第一个提取应已进入受控阻塞。");
            Assert.IsTrue(service.Enqueue(Key("queued"), "queued", 0,
                _ => Interlocked.Increment(ref completionCount)));

            service.Dispose();
            Assert.IsTrue(worker.IsAlive, "Dispose 返回时提取仍被 gate 阻塞，不能等待原生提取无限结束。");
            Assert.IsFalse(service.Enqueue(Key("after-dispose"), "after-dispose", 0,
                _ => Interlocked.Increment(ref completionCount)));

            release.Set();
            Assert.IsTrue(worker.Join(Timeout), "释放提取后应等待真实图标线程结束。");
            Assert.AreEqual(1, loadCount, "关闭前已排队的第二项不能继续提取。");
            Assert.AreEqual(0, completionCount, "Dispose 返回后才结束的提取不应继续通知完成。");
        }
        finally
        {
            release.Set();
            StopAndJoin(service, worker);
        }
    }

    [TestMethod]
    public void NullIconResult_StillNotifiesCompletionWhileRunning()
    {
        using var completed = new ManualResetEventSlim(false);
        IconLoadResult? received = null;
        var service = new ShellIconLoadService((_, _) => null);
        Thread worker = GetWorker(service);
        IconLoadRequestKey requestKey = Key("null-result");

        try
        {
            Assert.IsTrue(service.Enqueue(requestKey, "null-result", 0, result =>
            {
                received = result;
                completed.Set();
            }));
            Assert.IsTrue(completed.Wait(Timeout), "正常空图标结果仍需完成，便于清理界面排队状态。");
            StopAndJoin(service, worker);

            Assert.IsTrue(received.HasValue);
            IconLoadResult actual = received.GetValueOrDefault();
            Assert.AreEqual(requestKey, actual.RequestKey);
            Assert.IsNull(actual.Source);
        }
        finally
        {
            StopAndJoin(service, worker);
        }
    }

    [TestMethod]
    public void CompletionException_DoesNotPreventNextQueuedCompletion()
    {
        using var nextCompleted = new ManualResetEventSlim(false);
        int failedCompletionCount = 0;
        int nextCompletionCount = 0;
        var service = new ShellIconLoadService((_, _) => null);
        Thread worker = GetWorker(service);

        try
        {
            Assert.IsTrue(service.Enqueue(Key("throwing"), "throwing", 0, _ =>
            {
                Interlocked.Increment(ref failedCompletionCount);
                throw new InvalidOperationException("预期的完成回调异常。");
            }));
            Assert.IsTrue(service.Enqueue(Key("next"), "next", 0, _ =>
            {
                Interlocked.Increment(ref nextCompletionCount);
                nextCompleted.Set();
            }));
            Assert.IsTrue(nextCompleted.Wait(Timeout), "单次完成回调异常不能终止长期图标线程。");
            StopAndJoin(service, worker);

            Assert.AreEqual(1, failedCompletionCount);
            Assert.AreEqual(1, nextCompletionCount);
        }
        finally
        {
            StopAndJoin(service, worker);
        }
    }

    private static IconLoadRequestKey Key(string name) => new(name, generation: 0, cacheVersion: 0);

    private static Thread GetWorker(ShellIconLoadService service) =>
        (Thread)typeof(ShellIconLoadService)
            .GetField("_workerThread", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(service)!;

    private static void StopAndJoin(ShellIconLoadService service, Thread worker)
    {
        service.Dispose();
        Assert.IsTrue(worker.Join(Timeout), "测试收尾必须等待实际图标线程退出，不能遗留后台工作。");
    }
}
