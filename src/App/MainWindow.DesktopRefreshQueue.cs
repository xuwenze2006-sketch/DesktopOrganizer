namespace DesktopOrganizer;

public partial class MainWindow
{
    // 监听线程只登记定时器。待处理请求、交互检查、取消和应用结果统一在 UI 线程排序。
    private readonly DesktopRefreshDebouncer _refreshDebouncer;
    private readonly DesktopRefreshDebouncer _incompleteScanRetry;
    private DesktopRefreshRequest? _pendingRefresh;
    private DesktopRefreshRequest? _readingRefresh;
    private bool _clearIconsOnRecovery;
    private Task? _refreshWorker;
    private long _acceptedDesktopRefreshVersion;
    internal bool IsDesktopRefreshRunning => _refreshWorker != null;
    internal bool HasPendingScanRetry => _incompleteScanRetry.IsPending;

    private sealed record DesktopRefreshStatus(string WhenRequested, string OnCompletion)
    {
        public string Resolve(string current) => current == WhenRequested ? OnCompletion : current;
    }

    private sealed record DesktopRefreshRequest(bool ClearIconCache, DesktopRefreshStatus? Status)
    {
        // 旧请求被推迟时也按原先的先后顺序合并，保留最新一次明确的提示。
        public DesktopRefreshRequest Merge(DesktopRefreshRequest? newer) => newer == null ? this :
            new(ClearIconCache || newer.ClearIconCache, newer.Status ?? Status);
    }

    private DesktopRefreshDebouncer CreateRefreshTimer() => new(
        allowInSafeMode => !_isClosing && !_lifetimeCts.IsCancellationRequested &&
            (!_isSafeModeActive || allowInSafeMode),
        () => RequestDesktopRefresh(clearIconCache: false, statusMessage: null),
        dispatch: callback => Dispatcher.BeginInvoke(DispatcherPriority.Background, callback));

    private void ScheduleDesktopRefresh(bool allowInSafeMode = false) =>
        _refreshDebouncer.Schedule(allowInSafeMode);

    private void CancelScheduledDesktopRefresh() => _refreshDebouncer.Cancel();

    private void CancelActiveDesktopRefresh()
    {
        _pendingRefresh = null;
        _readingRefresh = null;
        _clearIconsOnRecovery = false;
        _incompleteScanRetry.Cancel();
        _refreshCancellationEpoch.Advance();
    }

    // 文件任务完成后，已枚举但尚未交给界面的旧列表不能再应用。
    // 保留原请求的清缓存意图和已排队的后续请求，旧状态提示由本次结果替代。
    private void RequestRefreshAfterFileChange(string? statusMessage, bool clearIconCache = false)
    {
        if (_readingRefresh is { } reading)
        {
            clearIconCache |= reading.ClearIconCache;
            _readingRefresh = null;
            _refreshCancellationEpoch.Advance();
        }
        RequestDesktopRefresh(clearIconCache, statusMessage);
    }

    private void RequestDesktopRefresh(bool clearIconCache, string? statusMessage)
    {
        _ = RefreshDesktopSnapshotAsync(clearIconCache, string.IsNullOrWhiteSpace(statusMessage)
            ? null : new DesktopRefreshStatus(StatusText.Text, statusMessage));
    }

    private Task RefreshDesktopSnapshotAsync(bool clearIconCache, DesktopRefreshStatus? statusMessage)
    {
        Dispatcher.VerifyAccess();
        if (_isClosing || _lifetimeCts.IsCancellationRequested) return Task.CompletedTask;
        var request = new DesktopRefreshRequest(clearIconCache, statusMessage);
        _pendingRefresh = _pendingRefresh?.Merge(request) ?? request;
        return StartPendingDesktopRefresh();
    }

    // 手动刷新需要一次点击后才开始的有效扫描。已在读取的结果可能早于文件替换。
    internal async Task<bool> RefreshForSearchAsync()
    {
        if (_refreshWorker is { } earlier) await earlier;
        if (_isClosing) return false;
        long version = _acceptedDesktopRefreshVersion;
        // 前一轮结束时若已启动合并的后续请求，可直接等待，避免重复扫描。
        await (_refreshWorker ?? RefreshDesktopSnapshotAsync(false, null));
        return !_isClosing && !_desktopScanUnavailable && version != _acceptedDesktopRefreshVersion &&
            IsCurrentDesktop(_desktopPaths);
    }

    private bool ShouldDeferDesktopRefresh() =>
        Volatile.Read(ref _desktopShellMenuActive) != 0 || _openGroupContextMenu != null || IsUserInteractionActive();

    private string? ResolveRefreshStatus(DesktopRefreshStatus? status) =>
        _pendingRefresh?.Status != null ? StatusText.Text : status?.Resolve(StatusText.Text);

    private Task StartPendingDesktopRefresh()
    {
        if (_refreshWorker != null) return _refreshWorker;
        if (_pendingRefresh == null || _isClosing || _lifetimeCts.IsCancellationRequested)
            return Task.CompletedTask;

        if (ShouldDeferDesktopRefresh())
        {
            // 只复查交互，不反复枚举目录。安全模式交给下一次低频同步。
            if (!_isSafeModeActive) ScheduleDesktopRefresh();
            return Task.CompletedTask;
        }

        // 只在启动扫描前吸收旧通知。枚举开始后到达的通知仍需下一轮处理。
        CancelScheduledDesktopRefresh();
        _incompleteScanRetry.Cancel();
        DesktopRefreshRequest request = _pendingRefresh;
        _pendingRefresh = null;
        _readingRefresh = request;
        return _refreshWorker = RunDesktopRefreshAsync(request);
    }

    private async Task RunDesktopRefreshAsync(DesktopRefreshRequest request)
    {
        try
        {
            await ScanAndApplyDesktopAsync(request).ConfigureAwait(false);
        }
        finally
        {
            // 启动、手动刷新和监听共用收尾。已排队的请求在上一份快照处理完后再开始。
            await Dispatcher.InvokeAsync(() =>
            {
                _readingRefresh = null;
                _refreshWorker = null;
                _ = StartPendingDesktopRefresh();
            }, DispatcherPriority.Background);
        }
    }
}
