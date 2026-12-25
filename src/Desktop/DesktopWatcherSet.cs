namespace DesktopOrganizer;

/// <summary>界面线程负责绑定与解绑。线程池事件只在来源仍属于本轮绑定时提交。</summary>
internal sealed class DesktopWatcherSet(
    FileSystemEventHandler changed, RenamedEventHandler renamed, ErrorEventHandler error)
{
    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _active = [];
    private CancellationTokenSource? _restart;

    public IReadOnlyList<FileSystemWatcher> Snapshot
    {
        get { lock (_gate) return _active.ToArray(); }
    }

    public bool RestartPending
    {
        get { lock (_gate) return _restart != null; }
    }

    public bool Matches(string[] paths)
    {
        lock (_gate)
            return paths.Length == _active.Count && _active.All(watcher =>
                watcher.EnableRaisingEvents && paths.Contains(watcher.Path, StringComparer.OrdinalIgnoreCase));
    }

    public void Bind(string[] paths)
    {
        Stop();
        foreach (string path in paths)
        {
            FileSystemWatcher? watcher = null;
            try
            {
                watcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName
                };
                watcher.Created += changed;
                watcher.Deleted += changed;
                watcher.Renamed += renamed;
                watcher.Error += error;
                lock (_gate)
                {
                    watcher.EnableRaisingEvents = true;
                    _active.Add(watcher);
                }
            }
            catch (Exception exception) when (
                exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // 探测后目录可能消失。保留其他路径的监听，下一轮巡检补建。
                watcher?.Dispose();
            }
        }
    }

    public void Stop()
    {
        FileSystemWatcher[] previous;
        lock (_gate)
        {
            previous = _active.ToArray();
            _active.Clear();
            _restart?.Cancel();
            _restart = null;
        }
        foreach (var watcher in previous)
        {
            watcher.Created -= changed;
            watcher.Deleted -= changed;
            watcher.Renamed -= renamed;
            watcher.Error -= error;
            watcher.Dispose();
        }
    }

    // 身份检查与提交必须同步完成。回调只登记改名和防抖请求，不等待界面。
    public void Publish(object sender, Action enqueue)
    {
        lock (_gate)
        {
            if (sender is FileSystemWatcher watcher && _active.Contains(watcher)) enqueue();
        }
    }

    public CancellationTokenSource? BeginRestart(object sender, CancellationToken lifetime)
    {
        lock (_gate)
        {
            if (_restart != null || sender is not FileSystemWatcher watcher || !_active.Contains(watcher))
                return null;

            return _restart = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        }
    }

    public bool EndRestart(CancellationTokenSource restart)
    {
        lock (_gate)
        {
            // 旧请求取消后的 finally 不得清空新绑定的重启请求。
            if (!ReferenceEquals(_restart, restart)) return false;
            _restart = null;
            return true;
        }
    }
}
