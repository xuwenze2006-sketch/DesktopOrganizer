namespace DesktopOrganizer;

/// <summary>每个入口独立的读取会话。请求替换、取消和结果接收均在调用方的 UI 线程进行。</summary>
internal sealed class FolderPortalReadSession
{
    private CancellationTokenSource? _active;
    private bool _refreshPending;

    public bool IsLoading => _active != null;

    public bool DeferRefresh()
    {
        if (!IsLoading) return false;
        _refreshPending = true;
        return true;
    }

    public void ClearRefresh() => _refreshPending = false;

    public void Cancel()
    {
        var previous = _active;
        _active = null;
        _refreshPending = false;
        // 旧请求可能仍在文件系统调用里。由它自己在返回时释放取消源。
        previous?.Cancel();
    }

    public async Task ReadAsync(
        FolderPortalService service,
        FolderPortalInfo portal,
        string requestedPath,
        CancellationToken lifetime,
        Action started,
        Action<PortalReadResult, bool> completed)
    {
        Cancel();
        if (lifetime.IsCancellationRequested) return;

        var snapshot = FolderPortalLayoutPolicy.Clone(portal);
        snapshot.CurrentRelativePath = requestedPath;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        CancellationToken token = source.Token;
        _active = source;
        PortalReadResult result;
        bool refresh = false;
        bool current;
        try
        {
            started();
            try
            {
                result = await Task.Run(() => service.Read(snapshot, token), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                result = new PortalReadResult(false, snapshot.RootPath, string.Empty,
                    requestedPath, Array.Empty<PortalDirectoryEntry>(), false, error.Message);
            }
        }
        finally
        {
            current = ReferenceEquals(_active, source);
            if (current)
            {
                _active = null;
                refresh = _refreshPending;
                _refreshPending = false;
            }
        }

        // 后台已完成、UI 尚未处理时也可能发生取消或根配置替换。
        if (current && !token.IsCancellationRequested &&
            portal.Id == snapshot.Id &&
            portal.RootPath == snapshot.RootPath &&
            portal.RootIdentity == snapshot.RootIdentity)
            completed(result, refresh);
    }
}
