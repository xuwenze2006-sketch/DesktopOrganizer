using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    private sealed class CompletionFixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        public const string SourceName = "source.txt";
        public const string NeighborName = "neighbor.txt";
        public string Root { get; } = Path.Combine(TestProjectFiles.Root, "artifacts", "physical-folder-drop", Guid.NewGuid().ToString("N"));
        public string DesktopPath => Path.Combine(Root, "desktop");
        public string SourcePath => Path.Combine(DesktopPath, SourceName);
        public string TargetPath => Path.Combine(DesktopPath, "target");
        public string JournalPath => Path.Combine(Root, "operation-journal.json");
        public string LayoutPath => Path.Combine(Root, "layout.json");
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public string LayoutJson => JsonSerializer.Serialize(Layout);
        public int HistoryCount => Field<FileMoveUndoHistory>("_fileMoveHistory").Candidates.Count;
        public int BackgroundWrites;
        private readonly OffscreenSource _source;
        private readonly SynchronizationContext? _previousSynchronizationContext;
        private FrameworkElement _dragged = null!;
        private FrameworkElement _neighbor = null!;
        private GroupInfo? _group;

        public CompletionFixture(Action? beforePathRead = null)
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(TargetPath);
            File.WriteAllText(SourcePath, "source content");
            Window = new MainWindow(false, _ => Interlocked.Increment(ref BackgroundWrites), new DesktopPathResolver(_ =>
            {
                beforePathRead?.Invoke();
                return DesktopPath;
            }));
            // 拖放断言不依赖原生位图；保留真实 STA 队列，隔离 Shell 提取及其迟到诊断。
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            _previousSynchronizationContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            Set("_desktopSnapshotInitialized", true);
            Set("_isSafeModeActive", true);
            Set("_desktopGeometry", new DesktopGeometry([new DesktopMonitorRegion { DeviceName = "test", Bounds = new Rect(0, 0, 1200, 800), WorkArea = new Rect(0, 0, 1200, 800), IsPrimary = true }]));
            Set("_layoutFilePath", LayoutPath);
            Set("_layoutExitRecoveryPath", Path.Combine(Root, "layout-recovery.json"));
            Set("_sessionMarkerPath", Path.Combine(Root, "session.json"));
            Set("_fileOperationJournalPath", JournalPath);
            Set("_fileOperationJournalStore", new FileOperationJournalStore(JournalPath));
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!.SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
            Layout.Groups.Clear();
            Layout.FolderPortals.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Layout.SnapToGrid = false;
            Layout.IsEditMode = true;
            Layout.FreeIcons["target"] = new IconPosition { X = 600, Y = 480 };
            Field<Dictionary<string, string>>("_desktopItems")[SourceName] = SourcePath;
            Field<Dictionary<string, string>>("_desktopItems")["target"] = TargetPath;
            foreach (var (name, path) in Field<Dictionary<string, string>>("_desktopItems"))
            {
                Assert.IsTrue(FileOperationIdentityGuard.TryCapture(path, out string fileId));
                Layout.ItemIdentities[name] = new DesktopItemIdentityInfo
                {
                    LastKnownPath = path, FileId = fileId, IsDirectory = Directory.Exists(path)
                };
            }
            Field<Dictionary<string, System.Windows.Media.Imaging.BitmapSource?>>("_iconCache")["ext:.txt"] = null;
            Window.RootGrid = new Grid();
            Window.IconCanvas = new Canvas { Width = 1200, Height = 800 };
            Window.RootGrid.Children.Add(Window.IconCanvas);
            _source = new OffscreenSource(Window.RootGrid);
        }

        public void SeedCollision(bool collision)
        {
            if (collision) File.WriteAllText(Path.Combine(TargetPath, SourceName), "existing content");
        }

        public void PrepareFreeDragWithNeighborPreview()
        {
            string neighborPath = Path.Combine(DesktopPath, NeighborName);
            File.WriteAllText(neighborPath, "neighbor content");
            Field<Dictionary<string, string>>("_desktopItems")[NeighborName] = neighborPath;
            Layout.FreeIcons[SourceName] = new IconPosition { X = 40, Y = 50 };
            Layout.FreeIcons[NeighborName] = new IconPosition { X = 140, Y = 50 };
            Layout.AutoClassificationOriginalPositions[SourceName] = new IconPosition { X = 40, Y = 50 };
            _dragged = new Border { Tag = new IconTag { DisplayName = SourceName, FullPath = SourcePath } };
            _neighbor = new Border { Tag = new IconTag { DisplayName = NeighborName, FullPath = neighborPath } };
            Window.IconCanvas.Children.Add(_dragged);
            Window.IconCanvas.Children.Add(_neighbor);
            Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[SourceName] = _dragged;
            Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[NeighborName] = _neighbor;
            Set("_pushPreviewOriginalPositions", Layout.FreeIcons.ToDictionary(pair => pair.Key, pair => new IconPosition { X = pair.Value.X, Y = pair.Value.Y }));
            Set("_pushPreviewPositions", new Dictionary<string, IconPosition> { [SourceName] = new() { X = 440, Y = 450 }, [NeighborName] = new() { X = 240, Y = 50 } });
            Set("_pushPreviewDraggedName", SourceName);
            Canvas.SetLeft(_neighbor, 240);
            Canvas.SetTop(_neighbor, 50);
            SetDrag();
        }

        public void PrepareGroupedDrag()
        {
            _group = new GroupInfo { Id = "nonempty", Name = "非空测试分类", X = 30, Y = 30, Width = 360, Height = 240, IsSizeLocked = true, ItemNames = ["before.txt", SourceName, "after.txt"] };
            Layout.Groups.Add(_group);
            foreach (string name in _group.ItemNames.Where(name => name != SourceName))
            {
                string path = Path.Combine(DesktopPath, name);
                File.WriteAllText(path, name);
                Field<Dictionary<string, string>>("_desktopItems")[name] = path;
            }
            Layout.AutoClassificationOriginalPositions[SourceName] = new IconPosition { X = 40, Y = 50 };
            Rebuild();
            DetachGroupedSource();
        }

        public void DetachGroupedSource()
        {
            VirtualizingGroupPanel panel = GroupPanel;
            panel.Measure(new Size(panel.Width, 160));
            panel.Arrange(new Rect(0, 0, panel.Width, 160));
            _dragged = panel.Children.OfType<FrameworkElement>().Single(element => element.Tag is IconTag tag && tag.DisplayName == SourceName);
            Assert.IsTrue(panel.DetachForDrag(_dragged));
            Window.IconCanvas.Children.Add(_dragged);
            Set("_groupedIconDragSourceGroup", _group!);
            SetDrag();
        }

        private VirtualizingGroupPanel GroupPanel => Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels")[_group!.Id];
        private void SetDrag()
        {
            Canvas.SetLeft(_dragged, 440);
            Canvas.SetTop(_dragged, 450);
            Set("_draggedElement", _dragged);
            Set("_dragOriginalPosition", new IconPosition { X = 40, Y = 50 });
            Set("_dragAllowsLayoutMove", true);
            Set("_activePhysicalFolderDropPath", TargetPath);
        }

        public object CaptureUndo()
        {
            object snapshot = Invoke("CaptureGroupLayoutSnapshot")!;
            Set("_lastSmartLayoutSnapshot", snapshot);
            Window.UndoSmartLayoutButton.IsEnabled = true;
            return snapshot;
        }

        public void AssertUndo(object snapshot)
        {
            Assert.AreSame(snapshot, Field<object>("_lastSmartLayoutSnapshot"));
            Assert.IsTrue(Window.UndoSmartLayoutButton.IsEnabled);
        }

        public void AssertPrompt(string message, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult, bool collision)
        {
            StringAssert.Contains(message, Path.GetFullPath(TargetPath));
            StringAssert.Contains(message, SourceName);
            Assert.AreEqual(MessageBoxButton.OKCancel, buttons);
            Assert.AreEqual(MessageBoxImage.Question, image);
            Assert.AreEqual(MessageBoxResult.Cancel, defaultResult);
            Assert.AreEqual(collision, message.Contains("自动生成", StringComparison.Ordinal));
        }

        public void AssertInteractionRestored()
        {
            Assert.IsNull(Field<object?>("_draggedElement"));
            Assert.IsNull(Field<object?>("_groupedIconDragSourceGroup"));
            Assert.IsNull(Field<object?>("_dragOriginalPosition"));
            Assert.IsNull(Field<object?>("_pushPreviewPositions"));
            Assert.IsNull(Field<object?>("_pushPreviewOriginalPositions"));
            Assert.IsNull(Field<object?>("_activePhysicalFolderDropPath"));
            Assert.IsFalse(Field<bool>("_dragAllowsLayoutMove"));
        }

        public void AssertFreeVisualsRestored()
        {
            Assert.AreEqual(40, Canvas.GetLeft(_dragged));
            Assert.AreEqual(50, Canvas.GetTop(_dragged));
            Assert.AreEqual(140, Canvas.GetLeft(_neighbor));
            Assert.AreEqual(50, Canvas.GetTop(_neighbor));
        }

        public void AssertGroupedVisualRestored()
        {
            // 离屏重建没有 HWND 布局循环；仅完成测量，不再次重建或恢复模型。
            Assert.IsTrue(GroupPanel.IsStable, "取消后不能保留源槽位的拖动抑制。");
            GroupPanel.Measure(new Size(GroupPanel.Width, 160));
            GroupPanel.Arrange(new Rect(0, 0, GroupPanel.Width, 160));
            CollectionAssert.AreEqual(new[] { "before.txt", SourceName, "after.txt" }, GroupPanel.GetItemNamesSnapshot().ToArray());
            Assert.AreEqual(3, GroupPanel.Children.OfType<FrameworkElement>().Count(element => element.Tag is IconTag));
            FrameworkElement restored = GroupPanel.Children.OfType<FrameworkElement>().Single(element => element.Tag is IconTag tag && tag.DisplayName == SourceName);
            Assert.AreSame(GroupPanel, VisualTreeHelper.GetParent(restored));
        }

        public void AssertNoOperationOrSave()
        {
            Assert.AreEqual(0, Field<int>("_fileOperationCount"));
            Assert.AreEqual(0, Field<HashSet<string>>("_pendingFileOperationPaths").Count);
            Assert.AreEqual(0, Field<FileOperationJournalData>("_fileOperationJournal").Entries.Count);
            Assert.IsFalse(File.Exists(JournalPath));
            Assert.IsFalse(Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
            Assert.IsFalse(Field<bool>("_layoutDirty"));
            Assert.AreEqual(0, BackgroundWrites);
        }

        public void AssertSourceAndCollisionUnchanged(bool collision)
        {
            Assert.AreEqual("source content", File.ReadAllText(SourcePath));
            string destination = Path.Combine(TargetPath, SourceName);
            if (collision) Assert.AreEqual("existing content", File.ReadAllText(destination));
            else Assert.IsFalse(File.Exists(destination));
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        private void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public object? Invoke(string name, params object[] args) => typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);
        public void PersistLayout()
        {
            Set("_layoutDirty", true);
            Invoke("SaveLayoutNow");
            Assert.IsFalse(Field<bool>("_layoutDirty"), "临时布局应已同步保存。");
        }

        public void ReloadSavedLayout() => Invoke("ApplyLayoutJson", File.ReadAllText(LayoutPath));

        public void Rebuild()
        {
            Invoke("RebuildDesktopIconsCore", new HashSet<string>(), false);
            Window.RootGrid.Measure(new Size(1200, 800));
            Window.RootGrid.Arrange(new Rect(0, 0, 1200, 800));
        }

        public void Complete(Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> confirm)
        {
            var targets = Field<Dictionary<string, FrameworkElement>>("_physicalFolderDropTargets");
            if (!targets.ContainsKey(TargetPath))
            {
                var target = new Border { Width = 100, Height = 100, Tag = new IconTag { DisplayName = "target", FullPath = TargetPath } };
                Canvas.SetLeft(target, 600);
                Canvas.SetTop(target, 480);
                Window.IconCanvas.Children.Add(target);
                targets[TargetPath] = target;
            }
            Window.RootGrid.Measure(new Size(1200, 800));
            Window.RootGrid.Arrange(new Rect(0, 0, 1200, 800));
            MethodInfo? method = typeof(MainWindow).GetMethod("CompleteIconDrop", PrivateInstance);
            Assert.IsNotNull(method, "MouseUp 和测试应共同执行最终命中、确认与布局保存的完整完成路径。");
            method.Invoke(Window, [new Point(610, 490), confirm]);
        }

        public void WaitForOperationsAndRefresh() => PumpUntil(() => Field<int>("_fileOperationCount") == 0 &&
            Field<int>("_refreshWorkerRunning") == 0 && Field<int>("_refreshRequested") == 0);

        public void Synchronize()
        {
            Task task = (Task)Invoke("RefreshDesktopSnapshotAsync", false, null!)!;
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        public void PumpForegroundUntil(Func<bool> completed)
        {
            var frame = new DispatcherFrame();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool pumping = true;
            void Check()
            {
                if (!pumping) return;
                if (completed() || elapsed.Elapsed > TimeSpan.FromSeconds(10))
                {
                    frame.Continue = false;
                    return;
                }
                Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)Check);
            }
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)Check);
            try { Dispatcher.PushFrame(frame); }
            finally { pumping = false; }
            Assert.IsTrue(completed(), "文件操作回调应完成，后台优先级的扫描应用仍保持排队。");
        }

        public void PumpUntil(Func<bool> completed)
        {
            var frame = new DispatcherFrame();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (completed() || elapsed.Elapsed > TimeSpan.FromSeconds(10)) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.IsTrue(completed(), "临时文件操作应在期限内完成。");
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance).Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Invoke("CancelScheduledDesktopRefresh");
            Invoke("StopDesktopWatchers");
            Field<RefreshCancellationEpoch>("_refreshCancellationEpoch").Dispose();
            Invoke("StopAsyncIconLoading");
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();
            _source.Dispose();
            SynchronizationContext.SetSynchronizationContext(_previousSynchronizationContext);
            string parent = Path.GetFullPath(Path.Combine(TestProjectFiles.Root, "artifacts", "physical-folder-drop")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }
    private sealed class PreviewFixture : IDisposable
    {
        public const string FolderPath = @"C:\Test\folder";
        private readonly MainWindow _window = new(startQuietly: false);
        private readonly OffscreenSource _source;
        public GroupInfo Group { get; } = new() { Id = "group", Name = "测试" };
        public Border Source { get; } = new() { Tag = new IconTag { FullPath = @"C:\Test\source.txt" } };
        public VirtualizingGroupPanel Panel { get; }

        public PreviewFixture()
        {
            // 仅离屏测量测试控件，不显示窗口、不访问或移动真实文件。
            _window.IconCanvas = new Canvas();
            _source = new OffscreenSource(_window.IconCanvas);
            Panel = new VirtualizingGroupPanel(
                [new("folder", FolderPath), new("file.txt", @"C:\Test\file.txt")],
                item =>
                {
                    var visual = new Border
                    {
                        Tag = new IconTag { FullPath = item.FullPath, DisplayName = item.DisplayName, Group = Group }
                    };
                    if (item.FullPath == FolderPath)
                    {
                        ((Dictionary<string, FrameworkElement>)Field("_physicalFolderDropTargets")!)[FolderPath] = visual;
                    }
                    return visual;
                }, _ => { }, 3, 100, 80, 0)
            { Width = 300, Height = 160, VerticalAlignment = VerticalAlignment.Top };
            var target = new Border { Width = 300, Height = 200, Child = Panel };
            _window.IconCanvas.Children.Add(target);
            ((AppLayoutData)Field("_appLayout")!).Groups.Add(Group);
            ((Dictionary<string, FrameworkElement>)Field("_groupDropTargets")!)[Group.Id] = target;
            ((Dictionary<string, VirtualizingGroupPanel>)Field("_groupItemPanels")!)[Group.Id] = Panel;
            Layout();
            Assert.IsTrue(target.IsVisible,
                $"离屏目标可见性：canvas={_window.IconCanvas.IsVisible}，target={target.IsVisible}，尺寸={target.RenderSize}，面板={Panel.RenderSize}");
            object[] boundsArguments = [target, Rect.Empty];
            bool hasBounds = (bool)typeof(MainWindow)
                .GetMethod("TryGetElementBoundsOnCanvas", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, boundsArguments)!;
            Assert.IsTrue(hasBounds && ((Rect)boundsArguments[1]).Contains(new Point(50, 30)),
                $"目标边界：{boundsArguments[1]}，尺寸={target.RenderSize}，位置={target.TranslatePoint(new Point(), _window.IconCanvas)}");
        }

        public void Layout()
        {
            _window.IconCanvas.Measure(new Size(400, 300));
            _window.IconCanvas.Arrange(new Rect(0, 0, 400, 300));
        }

        public object? Field(string name) => typeof(MainWindow)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window);

        public void Preview(Point point)
        {
            foreach (string method in new[] { "UpdateGroupDropPreview", "UpdatePhysicalFolderDropPreview" })
            {
                typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(_window, [point, Source]);
            }
        }

        public void AssertFolderSelected()
        {
            Assert.AreEqual(FolderPath, Field("_activePhysicalFolderDropPath"));
            Assert.IsNull(Field("_activeGroupDropTarget"));
            Assert.IsFalse(Panel.Children.OfType<Border>().Any(child => !child.IsHitTestVisible));
            StringAssert.Contains(_window.StatusText.Text, "松开可移入真实文件夹");
        }

        public void AssertInsertionSelected()
        {
            Assert.IsNull(Field("_activePhysicalFolderDropPath"));
            Assert.AreSame(Group, Field("_activeGroupDropTarget"));
            Assert.IsTrue(Panel.Children.OfType<Border>().Any(child => !child.IsHitTestVisible));
        }

        public void Dispose()
        {
            ((DispatcherTimer)Field("_layoutSaveTimer")!).Stop();
            _source.Dispose();
        }
    }

    private sealed class OffscreenSource : PresentationSource, IDisposable
    {
        private readonly Visual _root;
        private bool _disposed;
        public OffscreenSource(Visual root)
        {
            _root = root;
            AddSource();
            RootChanged(null, root);
        }

        public override Visual RootVisual { get => _root; set => throw new NotSupportedException(); }
        public override bool IsDisposed => _disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
        public void Dispose()
        {
            RootChanged(_root, null);
            RemoveSource();
            _disposed = true;
        }
    }
}
