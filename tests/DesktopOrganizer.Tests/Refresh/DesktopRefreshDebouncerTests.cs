namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopRefreshDebouncerTests
{
    [TestMethod]
    public void Replacement_AlreadyQueuedCallbackCannotPublishOrConsumeNewTimer()
    {
        var clock = new ManualClock();
        int requests = 0;
        var debouncer = new DesktopRefreshDebouncer(_ => true, () => requests++, clock);

        debouncer.Schedule();
        ManualTimer first = clock.Timers.Single();
        debouncer.Schedule();
        ManualTimer last = clock.Timers.Last();

        Assert.IsTrue(first.Disposed);
        Assert.AreEqual(TimeSpan.FromMilliseconds(850), last.DueTime);
        Assert.AreEqual(Timeout.InfiniteTimeSpan, last.Period);
        first.FireQueuedCallback();
        Assert.AreEqual(0, requests);
        Assert.IsTrue(debouncer.IsPending);
        Assert.IsFalse(last.Disposed);

        last.FireQueuedCallback();
        last.FireQueuedCallback();
        Assert.AreEqual(1, requests);
        Assert.IsFalse(debouncer.IsPending);
        Assert.IsTrue(last.Disposed);
    }

    [TestMethod]
    public void Cancel_DropsQueuedCallbackAndAllowsLaterSchedule()
    {
        var clock = new ManualClock();
        int requests = 0;
        var debouncer = new DesktopRefreshDebouncer(_ => true, () => requests++, clock);

        debouncer.Schedule();
        ManualTimer first = clock.Timers.Single();
        debouncer.Cancel();
        debouncer.Cancel();

        Assert.IsTrue(first.Disposed);
        Assert.IsFalse(debouncer.IsPending);
        first.FireQueuedCallback();
        Assert.AreEqual(0, requests);

        debouncer.Schedule();
        clock.Timers.Last().FireQueuedCallback();
        Assert.AreEqual(1, requests);
    }

    [TestMethod]
    public void Retry_KeepsFirstDeadlineAndChecksCancellationAfterDispatch()
    {
        var clock = new ManualClock();
        int requests = 0;
        var callbacks = new Queue<Action>();
        var retry = new DesktopRefreshDebouncer(_ => true, () => requests++, clock, callbacks.Enqueue);
        retry.ScheduleRetry(TimeSpan.FromMilliseconds(900));
        retry.ScheduleRetry(TimeSpan.FromMilliseconds(1300));
        var first = clock.Timers.Single();
        Assert.AreEqual(TimeSpan.FromMilliseconds(900), first.DueTime);
        first.FireQueuedCallback();
        Assert.IsTrue(retry.IsPending);
        retry.Cancel();
        retry.ScheduleRetry(TimeSpan.FromSeconds(5));
        callbacks.Dequeue()();
        Assert.AreEqual(0, requests);
        Assert.IsTrue(retry.IsPending);
        clock.Timers.Last().FireQueuedCallback();
        callbacks.Dequeue()();
        Assert.AreEqual(1, requests);
        Assert.IsFalse(retry.IsPending);
    }

    [TestMethod]
    public void SafeMode_RechecksAtExpiryAndKeepsExplicitlyAllowedRequest()
    {
        var clock = new ManualClock();
        bool safeMode = false;
        int requests = 0;
        var debouncer = new DesktopRefreshDebouncer(
            allow => !safeMode || allow, () => requests++, clock);

        debouncer.Schedule();
        safeMode = true;
        clock.Timers.Single().FireQueuedCallback();
        Assert.AreEqual(0, requests);
        Assert.IsFalse(debouncer.IsPending);

        debouncer.Schedule(allowInSafeMode: true);
        ManualTimer allowed = clock.Timers.Last();
        debouncer.Schedule();
        Assert.IsFalse(allowed.Disposed);
        allowed.FireQueuedCallback();
        Assert.AreEqual(1, requests);
        Assert.IsFalse(debouncer.IsPending);
    }

    private sealed class ManualClock : TimeProvider
    {
        public List<ManualTimer> Timers { get; } = [];

        public override ITimer CreateTimer(TimerCallback callback, object? state,
            TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(() => callback(state), dueTime, period);
            Timers.Add(timer);
            return timer;
        }
    }

    private sealed class ManualTimer(Action callback, TimeSpan dueTime, TimeSpan period) : ITimer
    {
        public bool Disposed { get; private set; }
        public TimeSpan DueTime { get; } = dueTime;
        public TimeSpan Period { get; } = period;

        // 模拟在 Dispose 前已排入线程池、之后才获得执行机会的回调。
        public void FireQueuedCallback() => callback();
        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
        public void Dispose() => Disposed = true;
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
