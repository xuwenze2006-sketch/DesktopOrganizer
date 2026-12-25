namespace DesktopOrganizer;

/// <summary>合并延迟请求。监听与失败重试各用独立实例，在实际消费时核对版本。</summary>
internal sealed class DesktopRefreshDebouncer(
    Func<bool, bool> canRefresh,
    Action requestRefresh,
    TimeProvider? timeProvider = null,
    Action<Action>? dispatch = null)
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(850);
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly object _gate = new();
    private ITimer? _pending;
    private long _version;

    public bool IsPending
    {
        get { lock (_gate) return _pending != null; }
    }

    public void Schedule(bool allowInSafeMode = false) =>
        Schedule(Delay, allowInSafeMode, replace: true);

    public void ScheduleRetry(TimeSpan delay) => Schedule(delay, allowInSafeMode: false, replace: false);

    private void Schedule(TimeSpan delay, bool allowInSafeMode, bool replace)
    {
        lock (_gate)
        {
            if (!canRefresh(allowInSafeMode) || (!replace && _pending != null)) return;

            _pending?.Dispose();
            long version = ++_version;
            _pending = _clock.CreateTimer(
                _ =>
                {
                    if (dispatch == null) OnElapsed(version, allowInSafeMode);
                    else dispatch(() => OnElapsed(version, allowInSafeMode));
                }, null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _pending?.Dispose();
            _pending = null;
        }
    }

    private void OnElapsed(long version, bool allowInSafeMode)
    {
        lock (_gate)
        {
            // Dispose 无法撤回已经排进线程池的回调，旧回调也不能清空新一轮。
            if (_pending == null || version != _version) return;

            _pending.Dispose();
            _pending = null;
        }
        // 主窗口在 Dispatcher 上消费和取消。放开锁后再检查交互状态，避免与监听锁嵌套。
        if (canRefresh(allowInSafeMode)) requestRefresh();
    }
}
