namespace DesktopOrganizer;

public partial class MainWindow
{
    private readonly DesktopWatcherSet _desktopWatchers;

    private void StartDesktopWatchers()
    {
        if (_isSafeModeActive || _isClosing) StopDesktopWatchers();
        else _desktopWatchers.Bind(GetDesktopWatcherPaths());
    }

    private void StopDesktopWatchers() => _desktopWatchers.Stop();

    private void DesktopWatcher_Changed(object sender, FileSystemEventArgs e) =>
        _desktopWatchers.Publish(sender, () => ScheduleDesktopRefresh());

    private void DesktopWatcher_Renamed(object sender, RenamedEventArgs e) =>
        _desktopWatchers.Publish(sender, () =>
        {
            if (_isSafeModeActive || _isClosing) return;
            QueueDesktopRename(e.OldFullPath, e.FullPath);
            ScheduleDesktopRefresh();
        });

    private void DesktopWatcher_Error(object sender, ErrorEventArgs e)
    {
        if (_isSafeModeActive || _isClosing) return;
        _desktopWatchers.Publish(sender, () => ScheduleDesktopRefresh());
        if (_desktopWatchers.BeginRestart(sender, _lifetimeCts.Token) is { } restart)
            _ = RestartDesktopWatchersAfterErrorAsync(restart);
    }

    private async Task RestartDesktopWatchersAfterErrorAsync(CancellationTokenSource restart)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), restart.Token).ConfigureAwait(false);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_isClosing || _isSafeModeActive || !_desktopWatchers.EndRestart(restart)) return;
                StartDesktopWatchers();
                // 补上旧扫描完成后、监听重新启用前没有收到事件的文件变化。
                RequestDesktopRefresh(clearIconCache: false, statusMessage: null);
            }, DispatcherPriority.Background, restart.Token);
        }
        catch (OperationCanceledException) when (restart.IsCancellationRequested)
        {
            // 退出、暂停监听或重新绑定使本次重启失效。
        }
        catch (Exception exception)
        {
            Debug.WriteLine($"Desktop watcher restart failed: {exception}");
        }
        finally
        {
            _desktopWatchers.EndRestart(restart);
            restart.Dispose();
        }
    }
}
