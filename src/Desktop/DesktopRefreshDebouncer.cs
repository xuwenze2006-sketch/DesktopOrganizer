namespace DesktopOrganizer;

/// <summary>合并桌面监听事件。只负责延迟入队，扫描与失败重试各自管理生命周期。</summary>
internal sealed class DesktopRefreshDebouncer(
    Func<bool, bool> canRefresh,
    Action requestRefresh,
    TimeProvider? timeProvider = null)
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

    public void Schedule(bool allowInSafeMode = false)
    {
        lock (_gate)
        {
            if (!canRefresh(allowInSafeMode)) return;

            _pending?.Dispose();
            long version = ++_version;
            _pending = _clock.CreateTimer(
                _ => OnElapsed(version, allowInSafeMode), null, Delay, Timeout.InfiniteTimeSpan);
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
            // 校验和入队之间不允许取消或替换。回调只投递后台刷新，不等待 UI。
            if (canRefresh(allowInSafeMode)) requestRefresh();
        }
    }
}
