using System.Collections;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalReadRecoveryTests
{
    [STATestMethod]
    [DataRow("instance")]
    [DataRow("path")]
    [DataRow("identity")]
    public void PendingNotification_DoesNotReadReplacementBeforeVisualRebuild(string change)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Watcher.EnableRaisingEvents = false; // 只派发本用例中控制版本的通知。
        fixture.Read();
        int attempts = fixture.Attempts;
        var oldWatcher = fixture.Watcher;

        // 通知已到达调度器，但同 ID 的新入口还没有创建卡片或发起读取。
        fixture.QueueChange();
        switch (change)
        {
            case "instance": fixture.Layout.FolderPortals = [FolderPortalLayoutPolicy.Clone(fixture.Portal)]; break;
            case "path": fixture.Portal.RootPath = Path.Combine(fixture.Root, "missing"); break;
            case "identity": fixture.Portal.RootIdentity = "replacement"; break;
        }
        fixture.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

        Assert.AreSame(oldWatcher, fixture.Watcher, "过期通知不应接管新入口或改变其监听。");
        Assert.AreEqual(attempts, fixture.Attempts);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ReadCompletion_RebindingSameDirectoryCatchesChangesAfterEnumeration(bool watcherError)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        FileSystemWatcher previousWatcher = fixture.Watcher;
        if (watcherError)
            typeof(FileSystemWatcher).GetMethod("OnError", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(previousWatcher, [new ErrorEventArgs(new InternalBufferOverflowException("test overflow"))]);

        fixture.Read();

        PortalReadResult result = fixture.Result;
        Assert.IsTrue(result.Success);
        Assert.IsFalse(fixture.IsStale);
        if (watcherError)
        {
            Assert.AreNotSame(previousWatcher, fixture.Watcher);
            CollectionAssert.AreEquivalent(new[] { "before.txt", "after.txt" }, result.Entries.Select(entry => entry.Name).ToArray(),
                "同目录监听重建后必须补读，不能丢掉旧监听尚未发布的变化。");
        }
        else
        {
            Assert.AreSame(previousWatcher, fixture.Watcher);
            CollectionAssert.AreEqual(new[] { "before.txt" }, result.Entries.Select(entry => entry.Name).ToArray());
        }
        Assert.AreEqual(watcherError ? 2 : 1, fixture.ReadCount,
            "真正重建后只补读一次，健康的同目录监听不能造成重复读取。");
        Assert.IsTrue(File.Exists(Path.Combine(fixture.Root, "after.txt")));
    }

    [STATestMethod]
    [DataRow("changes", 2)]
    [DataRow("failed", 1)]
    [DataRow("stop", 1)]
    [DataRow("resume", 2)]
    public void PendingChanges_CoalesceAndRespectFailureAndSafeMode(string scenario, int expectedAttempts)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        fixture.List.SelectedIndex = 0;
        string selected = SelectedPath(fixture);
        var previous = fixture.Result;
        int attempts = fixture.Attempts;
        fixture.FailRead = scenario == "failed";

        fixture.Read(afterQueued: () =>
        {
            fixture.PublishChange();
            fixture.PublishChange();
            if (scenario is "stop" or "resume") fixture.SetSafeMode(true);
            if (scenario == "resume") fixture.SetSafeMode(false);
        });

        Assert.AreEqual(expectedAttempts, fixture.Attempts - attempts);
        Assert.AreEqual(scenario == "failed", fixture.IsStale);
        if (fixture.IsStale) Assert.AreSame(previous, fixture.Result);
        Assert.AreEqual(selected, SelectedPath(fixture));
        Assert.AreEqual(scenario != "stop", fixture.Coordinator.IsBound(fixture.Portal.Id));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EnsureVisuals_EditModeChangePreservesSelectedEntry(bool initiallyEditing)
    {
        using var fixture = new Fixture();
        fixture.Layout.IsEditMode = initiallyEditing;
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        ListBox previousList = fixture.List;
        previousList.SelectedIndex = 0;
        string selectedPath = Path.Combine(fixture.Root, "before.txt");
        Assert.AreEqual(selectedPath, ((PortalDirectoryEntry)((FrameworkElement)previousList.SelectedItem).Tag).FullPath);

        fixture.Layout.IsEditMode = !initiallyEditing;
        fixture.EnsureVisuals();

        ListBox replacementList = fixture.List;
        Assert.AreNotSame(previousList, replacementList, "编辑模式变化应更新入口控件。");
        Assert.IsNotNull(replacementList.SelectedItem, "目录内容不变时应保留条目选择。");
        Assert.AreEqual(selectedPath, ((PortalDirectoryEntry)((FrameworkElement)replacementList.SelectedItem).Tag).FullPath);
        fixture.EnsureVisuals();
        Assert.AreSame(replacementList, fixture.List, "后续无变化刷新应继续复用入口。");
        Assert.AreEqual(1, fixture.ReadCount, "仅更改编辑模式不应重读文件夹。");
    }

    [STATestMethod]
    public void Navigation_PreservesLeadingSpacesAcrossReadsAndReturnSelection()
    {
        using var fixture = new Fixture();
        string child = Path.Combine(fixture.Root, " Child");
        string nested = Path.Combine(child, " Nested");
        string other = Path.Combine(fixture.Root, "Child", "Nested");
        Directory.CreateDirectory(nested);
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(nested, "expected.txt"), "expected");
        File.WriteAllText(Path.Combine(other, "wrong.txt"), "wrong");
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();

        fixture.Read(Path.Combine(" Child", " Nested"));

        Assert.AreEqual(nested, fixture.Result.CurrentPath, "必须进入所选目录，不能进入去掉空格后的同名目录。");
        CollectionAssert.AreEqual(new[] { "expected.txt" }, fixture.Result.Entries.Select(entry => entry.Name).ToArray());
        Assert.AreEqual(Path.Combine(" Child", " Nested"), fixture.Portal.CurrentRelativePath);
        fixture.List.SelectedIndex = 0;
        fixture.Read(fixture.Portal.CurrentRelativePath);
        Assert.AreEqual(Path.Combine(nested, "expected.txt"),
            ((PortalDirectoryEntry)((FrameworkElement)fixture.List.SelectedItem).Tag).FullPath);

        fixture.Navigate("NavigateFolderPortalUp");

        Assert.AreEqual(child, fixture.Result.CurrentPath);
        Assert.AreEqual(nested, ((PortalDirectoryEntry)((FrameworkElement)fixture.List.SelectedItem).Tag).FullPath);

        fixture.Navigate("NavigateFolderPortalRoot");

        Assert.AreEqual(fixture.Root, fixture.Result.CurrentPath);
        Assert.AreEqual(child, ((PortalDirectoryEntry)((FrameworkElement)fixture.List.SelectedItem).Tag).FullPath);
    }

    [STATestMethod]
    public void CollapseExpand_RestoresOrdinarySelectionWithoutReadingAgain()
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        fixture.Read();
        fixture.List.SelectedIndex = 1;
        string selectedPath = SelectedPath(fixture);
        int readCount = fixture.ReadCount;

        fixture.ToggleCollapsed();
        Assert.IsFalse(fixture.HasList);
        fixture.EnsureVisuals();
        fixture.ToggleCollapsed();

        Assert.AreEqual(selectedPath, SelectedPath(fixture));
        Assert.AreEqual(readCount, fixture.ReadCount, "收起展开不应额外枚举目录。");
        Assert.IsNull(fixture.PendingSelectionPath, "恢复完成后应消费待恢复选择。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CollapsedRefresh_FollowsFullPathAndClearsRemovedSelection(bool removeSelected)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        fixture.List.SelectedIndex = 0;
        string selectedPath = SelectedPath(fixture);
        fixture.ToggleCollapsed();
        File.WriteAllText(Path.Combine(fixture.Root, "000.txt"), "reordered");
        if (removeSelected) File.Delete(selectedPath);

        fixture.Read();
        fixture.ToggleCollapsed();

        if (removeSelected) Assert.IsNull(fixture.List.SelectedItem, "原条目消失后不能选中占用原位置的项目。");
        else
        {
            Assert.AreEqual(selectedPath, SelectedPath(fixture));
            Assert.IsGreaterThan(0, fixture.List.SelectedIndex, "刷新增加了排在前面的条目。");
        }
        Assert.IsNull(fixture.PendingSelectionPath);
    }

    [STATestMethod]
    [DataRow("NavigateFolderPortalUp", false)]
    [DataRow("NavigateFolderPortalRoot", false)]
    [DataRow("NavigateFolderPortalUp", true)]
    [DataRow("NavigateFolderPortalRoot", true)]
    public void CollapsedNavigation_PrefersDirectoryLeftOverOrdinarySelection(string navigation, bool expandBeforeCompletion)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        string child = Path.Combine(fixture.Root, "Child");
        string nested = Path.Combine(child, "Nested");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "selected.txt"), "selected");
        fixture.Read(Path.Combine("Child", "Nested"));
        fixture.List.SelectedIndex = 0;
        fixture.ToggleCollapsed();

        fixture.Navigate(navigation, () =>
        {
            if (!expandBeforeCompletion) return;
            fixture.ToggleCollapsed();
            Assert.IsNotNull(fixture.PendingSelectionPath, "跨目录导航应等待读取结果再恢复选择。");
            Assert.IsNull(fixture.List.SelectedItem);
            fixture.List.SelectedIndex = 0;
        });
        if (!expandBeforeCompletion) fixture.ToggleCollapsed();

        Assert.AreEqual(navigation == "NavigateFolderPortalUp" ? nested : child, SelectedPath(fixture));
        Assert.IsNull(fixture.PendingSelectionPath);
    }

    [STATestMethod]
    [DataRow("Refresh")]
    [DataRow("Failure")]
    [DataRow("EnterChild")]
    public void CollapseDuringRead_PreservesSelectionOnlyInItsOriginalDirectory(string scenario)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        fixture.List.SelectedIndex = 0;
        string selectedPath = SelectedPath(fixture);
        string child = Path.Combine(fixture.Root, "Child");
        Directory.CreateDirectory(child);
        File.WriteAllText(Path.Combine(child, "before.txt"), "same name in another directory");
        fixture.FailRead = scenario == "Failure";

        fixture.Read(scenario == "EnterChild" ? "Child" : "", fixture.ToggleCollapsed);
        Assert.IsFalse(fixture.HasList);
        fixture.ToggleCollapsed();

        if (scenario == "EnterChild")
            Assert.IsNull(fixture.List.SelectedItem, "新目录里的同名文件不能继承旧选择。");
        else
            Assert.AreEqual(selectedPath, SelectedPath(fixture));
        Assert.AreEqual(scenario == "Failure", fixture.IsStale);
        Assert.IsNull(fixture.PendingSelectionPath);
    }

    [STATestMethod]
    public void ExpandDuringRefresh_RestoresImmediatelyAndHonorsLaterSelection()
    {
        using var fixture = new Fixture();
        Assert.IsTrue(fixture.Coordinator.TryBind(fixture.Portal.Id, fixture.Root));
        fixture.Read();
        fixture.Read();
        fixture.List.SelectedIndex = 0;
        string firstPath = SelectedPath(fixture);
        string? newSelection = null;

        fixture.Read(afterQueued: () =>
        {
            fixture.ToggleCollapsed();
            fixture.ToggleCollapsed();
            Assert.AreEqual(firstPath, SelectedPath(fixture), "当前目录的缓存内容可立即恢复选择。");
            Assert.IsNull(fixture.PendingSelectionPath);
            fixture.List.SelectedIndex = 1;
            newSelection = SelectedPath(fixture);
        });

        Assert.AreNotEqual(firstPath, newSelection);
        Assert.AreEqual(newSelection, SelectedPath(fixture), "读取完成后不得覆盖用户刚改选的条目。");
    }

    private static string SelectedPath(Fixture fixture)
    {
        Assert.IsNotNull(fixture.List.SelectedItem, "应保留用户明确选择的条目。");
        return ((PortalDirectoryEntry)((FrameworkElement)fixture.List.SelectedItem).Tag).FullPath;
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private int _readCount;
        private int _attempts;
        public int Attempts => Volatile.Read(ref _attempts);
        private ManualResetEventSlim? _readGate;
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public FolderPortalInfo Portal { get; }
        public FolderPortalWatcherCoordinator Coordinator { get; }
        public int ReadCount => Volatile.Read(ref _readCount);
        private FolderPortalRuntimeState? State => Field<FolderPortalRefreshCoordinator>("_folderPortalRefresh").Find(Portal);
        private bool IsLoading => State?.IsLoading == true;
        public PortalReadResult Result => State!.LastSuccessfulResult!;
        public bool IsStale => State!.IsStale;
        public ListBox List => State!.CurrentList!;
        public bool HasList => State?.CurrentList != null;
        public string? PendingSelectionPath => State?.PendingSelectionPath;
        public bool FailRead { get; set; }
        private object Registration => ((IDictionary)typeof(FolderPortalWatcherCoordinator)
            .GetField("_registrations", PrivateInstance)!.GetValue(Coordinator)!)[Portal.Id]!;
        public FileSystemWatcher Watcher => (FileSystemWatcher)Registration.GetType()
            .GetProperty("Watcher")!.GetValue(Registration)!;

        public void QueueChange()
        {
            Assert.IsTrue(Coordinator.NotifyChanged(Portal.Id));
            long version = (long)Registration.GetType().GetProperty("NotificationVersion")!.GetValue(Registration)!;
            typeof(MainWindow).GetMethod("FolderPortalWatcherRefreshRequested", PrivateInstance)!
                .Invoke(Window, [Portal.Id, version]);
        }

        public void PublishChange()
        {
            QueueChange();
            // 让 Dispatcher 先消费通知，后台枚举仍在等待读取门。
            Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }

        public void SetSafeMode(bool active)
        {
            Set("_isSafeModeActive", active);
            typeof(MainWindow).GetMethod(active ? "StopFolderPortalWatchers" : "ResumeFolderPortalWatchers",
                PrivateInstance)!.Invoke(Window, null);
        }

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "before.txt"), "before");
            Window = new MainWindow(false, backgroundLayoutWriter: _ => { });
            Set("_layoutWriteProtected", true);
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            // 不发布防抖通知，精确覆盖通知尚留在旧注册中的窗口。
            Coordinator = new FolderPortalWatcherCoordinator((_, _) => { }, TimeSpan.FromHours(1));
            Set("_folderPortalWatcherCoordinator", Coordinator);
            Set("_folderPortalRefresh", new FolderPortalRefreshCoordinator(Coordinator));
            Portal = new FolderPortalInfo { Id = "test-portal", RootPath = Root, RootIdentity = "test-root" };
            Field<AppLayoutData>("_appLayout").FolderPortals.Add(Portal);
            Set("_folderPortalService", new FolderPortalService(
                ReadIdentity, Directory.Exists, Enumerate, File.GetAttributes, File.GetLastWriteTimeUtc));
        }

        private IEnumerable<string> Enumerate(string directory)
        {
            Interlocked.Increment(ref _attempts);
            if (_readGate is { } gate && !gate.Wait(TimeSpan.FromSeconds(5)))
                throw new TimeoutException("测试未释放读取门。");
            if (FailRead) throw new IOException("isolated read failure");
            string[] snapshot = Directory.GetFileSystemEntries(directory);
            if (Interlocked.Increment(ref _readCount) == 1)
            {
                File.WriteAllText(Path.Combine(Root, "after.txt"), "after");
                Assert.IsTrue(Coordinator.NotifyChanged(Portal.Id));
            }
            return snapshot;
        }

        private static bool ReadIdentity(string path, out string identity) { identity = "test-root"; return true; }
        private T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        private void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public void EnsureVisuals() => typeof(MainWindow).GetMethod("EnsureFolderPortalVisuals", PrivateInstance)!.Invoke(Window, null);

        public void ToggleCollapsed() => typeof(MainWindow).GetMethod("ToggleFolderPortalCollapsed", PrivateInstance)!.Invoke(Window, [Portal]);

        public void Read(string relativePath = "", Action? afterQueued = null) => CompleteRead(() =>
            typeof(MainWindow).GetMethod("QueueFolderPortalRead", PrivateInstance)!
                .Invoke(Window, [Portal, relativePath, null]), afterQueued);

        public void Navigate(string methodName, Action? afterQueued = null) => CompleteRead(() =>
            typeof(MainWindow).GetMethod(methodName, PrivateInstance)!.Invoke(Window, [Portal]), afterQueued);

        private void CompleteRead(Action startRead, Action? afterQueued = null)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            _readGate = afterQueued == null ? null : new ManualResetEventSlim(false);
            try
            {
                startRead();
                try
                {
                    afterQueued?.Invoke();
                }
                finally
                {
                    _readGate?.Set();
                    PumpUntil(() => !IsLoading);
                }
            }
            finally
            {
                _readGate?.Dispose();
                _readGate = null;
                SynchronizationContext.SetSynchronizationContext(previous);
            }
        }

        private static void PumpUntil(Func<bool> completed)
        {
            if (completed()) return;
            var frame = new DispatcherFrame();
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (completed() || DateTime.UtcNow > deadline) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.IsTrue(completed(), "入口读取未在预期时间内结束。");
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Coordinator.Dispose();
            PumpUntil(() => !IsLoading);
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            Assert.IsTrue(Path.GetFullPath(Root).StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(Root, recursive: true);
        }
    }
}
