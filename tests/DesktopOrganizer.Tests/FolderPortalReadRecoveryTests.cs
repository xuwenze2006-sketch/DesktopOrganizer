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

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        private int _readCount;
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public FolderPortalInfo Portal { get; }
        public FolderPortalWatcherCoordinator Coordinator { get; }
        public int ReadCount => Volatile.Read(ref _readCount);
        private object State => Field<IDictionary>("_folderPortalRuntimeStates")[Portal.Id]!;
        public PortalReadResult Result => (PortalReadResult)State.GetType().GetProperty("LastSuccessfulResult")!.GetValue(State)!;
        public bool IsStale => (bool)State.GetType().GetProperty("IsStale")!.GetValue(State)!;
        public ListBox List => (ListBox)State.GetType().GetProperty("CurrentList")!.GetValue(State)!;
        public FileSystemWatcher Watcher
        {
            get
            {
                object registration = ((IDictionary)typeof(FolderPortalWatcherCoordinator)
                    .GetField("_registrations", PrivateInstance)!.GetValue(Coordinator)!)[Portal.Id]!;
                return (FileSystemWatcher)registration.GetType().GetProperty("Watcher")!.GetValue(registration)!;
            }
        }

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(Path.Combine(Root, "before.txt"), "before");
            Window = new MainWindow(false, backgroundLayoutWriter: _ => { });
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            // 不发布防抖通知，精确覆盖通知尚留在旧注册中的窗口。
            Coordinator = new FolderPortalWatcherCoordinator((_, _) => { }, TimeSpan.FromHours(1));
            Set("_folderPortalWatcherCoordinator", Coordinator);
            Portal = new FolderPortalInfo { Id = "test-portal", RootPath = Root, RootIdentity = "test-root" };
            Field<AppLayoutData>("_appLayout").FolderPortals.Add(Portal);
            Set("_folderPortalService", new FolderPortalService(
                ReadIdentity, Directory.Exists, Enumerate, File.GetAttributes, File.GetLastWriteTimeUtc));
        }

        private IEnumerable<string> Enumerate(string directory)
        {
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

        public void Read(string relativePath = "") => CompleteRead(() =>
            typeof(MainWindow).GetMethod("QueueFolderPortalRead", PrivateInstance)!
                .Invoke(Window, [Portal, relativePath, null]));

        public void Navigate(string methodName) => CompleteRead(() =>
            typeof(MainWindow).GetMethod(methodName, PrivateInstance)!.Invoke(Window, [Portal]));

        private void CompleteRead(Action startRead)
        {
            SynchronizationContext? previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            try
            {
                startRead();
                PumpUntil(() => Field<IDictionary>("_folderPortalReadCts").Count == 0 &&
                    !(bool)State.GetType().GetProperty("IsLoading")!.GetValue(State)!);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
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
            PumpUntil(() => Field<IDictionary>("_folderPortalReadCts").Count == 0);
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            Assert.IsTrue(Path.GetFullPath(Root).StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(Root, recursive: true);
        }
    }
}
