namespace DesktopOrganizer
{
    /// <summary>
    /// 轻量运行诊断。只在异常或慢操作时写日志，不持续高频采样。
    /// </summary>
    internal sealed class AppDiagnostics
    {
        private static readonly object DefaultDirectoryGate = new();
        private static string? _defaultLogDirectory;
        private readonly object _sync = new();
        private readonly string _logDirectory;
        private readonly string _logPath;

        public AppDiagnostics()
        {
            lock (DefaultDirectoryGate)
            {
                _logDirectory = _defaultLogDirectory ??= Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "DesktopOrganizer",
                    "Logs");
            }
            _logPath = Path.Combine(_logDirectory, $"desktoporganizer-{DateTime.Now:yyyyMMdd}.log");
        }

        // 宿主可在首次创建诊断实例前指定目录；之后拒绝切换，避免同进程串写日志。
        internal static void InitializeDefaultDirectory(string directory)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(directory);
            string fullPath = Path.GetFullPath(directory);
            lock (DefaultDirectoryGate)
            {
                if (_defaultLogDirectory is not null)
                    throw new InvalidOperationException("诊断日志目录已初始化。");
                _defaultLogDirectory = fullPath;
            }
        }

        public string LogDirectory => _logDirectory;

        public void Log(string message)
        {
            try
            {
                lock (_sync)
                {
                    Directory.CreateDirectory(_logDirectory);
                    File.AppendAllText(
                        _logPath,
                        $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}",
                        new UTF8Encoding(false));
                }
            }
            catch
            {
                // 诊断日志不得影响主程序。
            }
        }

        public void LogBatch(IEnumerable<string> messages)
        {
            try
            {
                lock (_sync)
                {
                    Directory.CreateDirectory(_logDirectory);
                    File.AppendAllLines(
                        _logPath,
                        messages.Select(message => $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}"),
                        new UTF8Encoding(false));
                }
            }
            catch
            {
                // 批量诊断同样不得影响布局迁移等主程序操作。
            }
        }

        public void LogSlowOperation(string name, TimeSpan elapsed, int itemCount = -1)
        {
            if (elapsed < TimeSpan.FromMilliseconds(750))
            {
                return;
            }

            string countText = itemCount >= 0 ? $", items={itemCount}" : string.Empty;
            Log($"SLOW operation={name}, elapsedMs={elapsed.TotalMilliseconds:F0}{countText}");
        }

        public ProcessHealthSnapshot CaptureHealth(TimeSpan dispatcherDelay)
        {
            try
            {
                using Process process = Process.GetCurrentProcess();
                return new ProcessHealthSnapshot(
                    dispatcherDelay,
                    process.WorkingSet64,
                    process.PrivateMemorySize64,
                    process.HandleCount,
                    GC.GetTotalMemory(forceFullCollection: false));
            }
            catch
            {
                return new ProcessHealthSnapshot(dispatcherDelay, 0, 0, 0, 0);
            }
        }
    }

    internal readonly record struct ProcessHealthSnapshot(
        TimeSpan DispatcherDelay,
        long WorkingSetBytes,
        long PrivateBytes,
        int HandleCount,
        long ManagedBytes)
    {
        public bool IsCritical =>
            // 界面延迟需要连续样本确认；资源临界仍立即保护。
            WorkingSetBytes >= 1_200L * 1024 * 1024 ||
            HandleCount >= 12_000;

        public override string ToString() =>
            $"dispatcherDelayMs={DispatcherDelay.TotalMilliseconds:F0}, " +
            $"workingSetMB={WorkingSetBytes / 1024d / 1024d:F1}, " +
            $"privateMB={PrivateBytes / 1024d / 1024d:F1}, " +
            $"managedMB={ManagedBytes / 1024d / 1024d:F1}, handles={HandleCount}";
    }
}
