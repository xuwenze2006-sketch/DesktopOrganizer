using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopFileClipboardTests
{
    [STATestMethod]
    public void CopyData_UsesExplorerFileDropFormat_AndExplicitCopyEffect()
    {
        string[] paths = [@"D:\桌面\报告.txt", @"D:\桌面\文件夹", @"C:\Users\Public\Desktop\应用.lnk"];
        var data = DesktopFileClipboard.CreateCopyData(paths);
        CollectionAssert.AreEqual(paths, data.GetFileDropList().Cast<string>().ToArray());
        Assert.IsFalse(data.ContainsText(), "复制的是文件，而非路径文本。");
        using var effect = data.GetData("Preferred DropEffect") as MemoryStream;
        Assert.IsNotNull(effect);
        Assert.AreEqual(1, BitConverter.ToInt32(effect.ToArray()));
    }

    [STATestMethod]
    public void FreeAndGroupedMenus_CopyAllSelectedFiles_AndRightClickReplacesUnselectedTarget()
    {
        using var f = new Fixture();
        f.Synchronize();
        f.Selected.UnionWith(["source.txt", "folder"]);
        foreach (GroupInfo? group in new GroupInfo?[] { null, new() { Name = "资料" } })
        {
            var menu = f.Window.CreateIconContextMenu(f.Source, "source.txt", group);
            menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
            var copy = menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "copy-files"));
            Assert.IsTrue(copy.IsEnabled);
            Assert.AreEqual("Ctrl+C", copy.InputGestureText);
            copy.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            CollectionAssert.AreEquivalent(new[] { f.Source, f.Folder }, f.Clipboard.Copied!);
        }
        f.Selected.Clear(); f.Selected.Add("folder");
        var target = f.Window.CreateIconContextMenu(f.Source, "source.txt", null);
        target.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        target.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "copy-files"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        CollectionAssert.AreEqual(new[] { f.Source }, f.Clipboard.Copied!);
        var folderMenu = f.Window.CreateIconContextMenu(f.Folder, "folder", null);
        Assert.AreEqual("粘贴到此文件夹", folderMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "paste-files")).Header);
    }

    [STATestMethod]
    [DataRow("file", false, false)]
    [DataRow("file", true, true)]
    [DataRow("folder", false, true)]
    [DataRow("shell", false, false)]
    public void IconVisual_MenuIsDeferredUntilOpeningThenReusedWithCurrentState(
        string kind, bool grouped, bool keyboard)
    {
        using var f = new Fixture();
        string name = kind == "shell" ? "系统项目" : kind == "folder" ? "B" : "A";
        string path = kind == "shell"
            ? ShellItemLocation.Encode("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true)
            : kind == "folder" ? f.Folder : f.Source;
        GroupInfo? group = grouped ? new GroupInfo { Id = "menu-group", Name = "资料" } : null;
        f.Items["A"] = f.Source;
        f.Items["B"] = f.Folder;
        f.Items[name] = path;
        f.Selected.Add("另一个项目");
        f.Set("_groupRangeSelectionAnchor", new GroupRangeSelectionAnchor("previous", "另一个项目"));
        var icon = (FrameworkElement)typeof(MainWindow).GetMethod("CreateIconVisual",
            BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(f.Window, [path, name, group])!;
        FrameworkElement openingSource = keyboard ? icon : (FrameworkElement)((Border)icon).Child;
        ContextMenuEventArgs Opening() => (ContextMenuEventArgs)Activator.CreateInstance(
            typeof(ContextMenuEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, args: [openingSource, true, keyboard ? -1d : 5d, keyboard ? -1d : 5d], culture: null)!;
        ContextMenuEventArgs firstOpening = Opening();
        ContextMenu placeholder = icon.ContextMenu;
        Assert.IsNotNull(placeholder);
        Assert.IsTrue(placeholder.HasItems, "首次打开前须有非空占位菜单，交由 WPF 正常定位和打开。");
        Assert.IsTrue(placeholder.Items.Count <= 1, "创建图标时不应提前构造完整菜单。");

        AppLayoutData layout = f.Field<AppLayoutData>("_appLayout");
        layout.ItemTags[name] = ["首开"];
        f.Clipboard.HasFiles = false;
        openingSource.RaiseEvent(firstOpening);
        Assert.IsFalse(firstOpening.Handled, "首次菜单沿用 WPF 的普通打开流程。");
        Assert.AreSame(icon, typeof(ContextMenuEventArgs).GetProperty("TargetElement",
            BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(firstOpening));
        ContextMenu menu = icon.ContextMenu;
        Assert.AreNotSame(placeholder, menu);
        MenuItem Paste() => menu.Items.OfType<MenuItem>().Single(item => Equals(item.Tag, "paste-files"));
        MenuItem Summary() => menu.Items.OfType<MenuItem>().Single(item =>
            item.Header is string header && header.StartsWith("本地标签 · ", StringComparison.Ordinal));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.IsTrue(f.Selected.SetEquals([name]));
        Assert.AreEqual(group?.Id, f.Field<GroupRangeSelectionAnchor?>("_groupRangeSelectionAnchor")?.GroupId);
        StringAssert.Contains((string)Summary().Header, "首开");
        Assert.IsFalse(Paste().IsEnabled);
        Assert.AreEqual(kind == "folder" ? "粘贴到此文件夹" : "粘贴到桌面", Paste().Header);
        Assert.AreEqual(kind != "shell", menu.Items.OfType<MenuItem>().Any(item => Equals(item.Tag, "copy-files")));
        Assert.AreEqual(group?.Id, f.Field<string?>("_groupPeekChildMenuGroupId"));
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(f.Field<string?>("_groupPeekChildMenuGroupId"));

        MenuItem originalSummary = Summary();
        layout.ItemTags[name] = ["更新"];
        f.Clipboard.HasFiles = true;
        string other = name == "A" ? "B" : "A";
        f.Selected.Add(other);
        f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Items[other]);
        openingSource.RaiseEvent(Opening());
        Assert.AreSame(menu, icon.ContextMenu, "重复打开复用已经创建的菜单。");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.OpenedEvent));
        Assert.AreSame(originalSummary, Summary());
        StringAssert.Contains((string)Summary().Header, "更新");
        Assert.IsTrue(f.Selected.SetEquals([name, other]));
        Assert.IsTrue(Paste().IsEnabled);
        Assert.AreEqual(Visibility.Collapsed, originalSummary.Visibility);
        var tagMenu = menu.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "本地标签"));
        Assert.AreEqual(Visibility.Visible, tagMenu.Visibility);
        Assert.AreEqual("更新", tagMenu.Items.OfType<MenuItem>().First().ToolTip);
        MenuItem batchTags = tagMenu.Items.OfType<MenuItem>().Single(item =>
            Equals(item.Header, "为所选 2 项添加本地标签…"));
        Assert.AreEqual(Visibility.Visible, batchTags.Visibility);
        Assert.IsFalse(batchTags.IsEnabled, "缓存菜单每次打开仍须更新忙碌状态。");
        menu.RaiseEvent(new RoutedEventArgs(ContextMenu.ClosedEvent));
        Assert.IsNull(f.Field<string?>("_groupPeekChildMenuGroupId"));
    }

    [STATestMethod]
    public void MissingOrBusySource_DoesNotReplaceClipboard()
    {
        using var f = new Fixture();
        f.Synchronize();
        f.Selected.Add("source.txt");
        f.Field<HashSet<string>>("_pendingFileOperationPaths").Add(f.Source);
        Assert.IsFalse(f.Window.CopySelectedDesktopFiles());
        Assert.IsNull(f.Clipboard.Copied);
        f.Field<HashSet<string>>("_pendingFileOperationPaths").Clear();
        File.Delete(f.Source);
        f.Window.CopySelectedDesktopFiles();
        Assert.IsNull(f.Clipboard.Copied);
        StringAssert.Contains(f.Window.StatusText.Text, "复制失败");
    }

    [STATestMethod]
    public void Paste_UsesCurrentUserDesktop_AndRunsShellOffUiOnSta()
    {
        using var f = new Fixture();
        f.Paste();
        Assert.AreEqual(f.Target, f.Clipboard.PastedTo);
        Assert.AreEqual(77u, f.Clipboard.ExpectedSequence);
        Assert.AreEqual(ApartmentState.STA, f.Clipboard.Apartment);
        Assert.AreNotEqual(Environment.CurrentManagedThreadId, f.Clipboard.ThreadId);
        Assert.AreEqual(0, f.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
        f.Paste(f.Folder);
        Assert.AreEqual(f.Folder, f.Clipboard.PastedTo);
    }

    [STATestMethod]
    public void Paste_FailureReleasesReservation_AndUnavailableDesktopNeverFallsBackToCommon()
    {
        using var f = new Fixture();
        f.Clipboard.Fail = true;
        f.Paste();
        Assert.AreEqual(0, f.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
        StringAssert.Contains(f.Window.StatusText.Text, "粘贴未完成");
        f.Clipboard.PastedTo = null;
        f.Set("_desktopPaths", new DesktopPathSnapshot(
            new(null, f.Target, false, "missing"), new(f.Folder, f.Folder, true, null), 2));
        f.Paste();
        Assert.IsNull(f.Clipboard.PastedTo);
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(true, false)]
    [DataRow(false, true)]
    [DataRow(true, true)]
    public void PasteCompletion_RestoresBusySourceAndTargetWithoutFileChanges(bool fail, bool groupedSource)
    {
        using var f = new Fixture();
        f.Clipboard.Fail = fail;
        f.Synchronize();
        f.Clipboard.Sources = [f.Source];
        if (groupedSource)
            f.Field<AppLayoutData>("_appLayout").Groups.Add(new GroupInfo { Name = "资料", ItemNames = ["source.txt"] });
        bool sawBusySource = false, sawBusyTarget = false;
        f.Clipboard.DuringPaste = () => f.Window.Dispatcher.Invoke(() =>
        {
            f.Rebuild();
            var visuals = f.Field<Dictionary<string, FrameworkElement>>("_allIconVisuals");
            sawBusySource = !visuals["source.txt"].IsHitTestVisible && visuals["source.txt"].Opacity == 0.52;
            sawBusyTarget = !visuals["folder"].IsHitTestVisible && visuals["folder"].Opacity == 0.52;
        });

        f.Paste(f.Folder);

        Assert.IsTrue(sawBusySource, "粘贴期间重建的源图标应暂时标为忙碌。" + f.Window.StatusText.Text);
        Assert.IsTrue(sawBusyTarget, "目标文件夹也应暂时标为忙碌。");
        Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.AreEqual(0, f.Field<int>("_fileOperationCount"));
        f.Measure();
        foreach (string name in new[] { "source.txt", "folder" })
        {
            FrameworkElement visual = f.Field<Dictionary<string, FrameworkElement>>("_allIconVisuals")[name];
            Assert.IsTrue(visual.IsHitTestVisible, $"粘贴结束后“{name}”必须恢复交互。");
            Assert.AreEqual(1d, visual.Opacity);
            Assert.AreSame(Cursors.Hand, visual.Cursor);
        }
        Assert.AreEqual(f.Source, f.Items["source.txt"]);
        Assert.AreEqual(f.Folder, f.Items["folder"]);
        StringAssert.Contains(f.Window.StatusText.Text, fail ? "粘贴未完成：模拟 Shell 失败" : "已交由 Windows 处理粘贴");
    }

    [STATestMethod]
    public void Paste_DuplicatePendingCommandIsIgnored_AndTextEditorsKeepTheirShortcuts()
    {
        using var f = new Fixture();
        f.Set("_fileOperationCount", 1);
        f.Paste();
        Assert.IsNull(f.Clipboard.PastedTo);
        Assert.AreEqual(1, f.Field<int>("_fileOperationCount"));
        Assert.IsTrue(MainWindow.IsTextClipboardTarget(new TextBox()));
        Assert.IsTrue(MainWindow.IsTextClipboardTarget(new PasswordBox()));
        Assert.IsTrue(MainWindow.IsTextClipboardTarget(new ComboBox()));
        Assert.IsFalse(MainWindow.IsTextClipboardTarget(new Border()));
    }

    internal sealed class FakeClipboard : IDesktopFileClipboard
    {
        public bool HasFiles = true;
        public bool ContainsFiles => HasFiles;
        public uint Sequence { get; set; } = 77;
        public string[] Sources = [];
        public string[]? Copied;
        public int CopyThreadId;
        public int CopyCalls;
        public string? PastedTo;
        public bool Fail;
        public Action? DuringPaste;
        public uint ExpectedSequence;
        public int ThreadId;
        public ApartmentState Apartment;
        public Action? DuringRead;
        public string[] ReadFiles()
        {
            DuringRead?.Invoke();
            return Sources;
        }
        public void CopyFiles(string[] paths)
        {
            CopyThreadId = Environment.CurrentManagedThreadId;
            CopyCalls++;
            Copied = paths;
            Sources = paths;
            HasFiles = true;
            Sequence++;
        }
        public void Paste(string targetFolder, IntPtr owner, uint expectedSequence)
        {
            PastedTo = targetFolder; ExpectedSequence = expectedSequence;
            ThreadId = Environment.CurrentManagedThreadId; Apartment = Thread.CurrentThread.GetApartmentState();
            DuringPaste?.Invoke();
            if (Fail) throw new IOException("模拟 Shell 失败");
        }
    }

    internal sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopClipboardTests", Guid.NewGuid().ToString("N"));
        public string Source { get; }
        public string Folder { get; }
        public string Target { get; }
        public MainWindow Window { get; }
        public FakeClipboard Clipboard { get; } = new();
        public Dictionary<string, string> Items => Field<Dictionary<string, string>>("_desktopItems");
        public HashSet<string> Selected => Field<HashSet<string>>("_selectedItemNames");
        public Fixture()
        {
            Directory.CreateDirectory(_root);
            Target = Directory.CreateDirectory(Path.Combine(_root, "redirected-desktop")).FullName;
            Source = Path.Combine(Target, "source.txt"); File.WriteAllText(Source, "clipboard test");
            Folder = Directory.CreateDirectory(Path.Combine(Target, "folder")).FullName;
            string common = Directory.CreateDirectory(Path.Combine(_root, "common")).FullName;
            Clipboard.Sources = [Source, Folder];
            var resolver = new DesktopPathResolver(folder =>
                folder == Environment.SpecialFolder.DesktopDirectory ? Target : common);
            Window = new MainWindow(false, backgroundLayoutWriter: _ => { }, desktopPathResolver: resolver,
                desktopFileClipboard: Clipboard);
            string journalPath = Path.Combine(_root, "operation-journal.json");
            Set("_fileOperationJournalPath", journalPath);
            Set("_fileOperationJournalStore", new FileOperationJournalStore(journalPath));
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Set("_isSafeModeActive", true);
            Set("_desktopSnapshotInitialized", true);
            Set("_desktopPaths", resolver.Refresh());
            Field<AppLayoutData>("_appLayout").RecycleBinWidget.IsVisible = false;
            Dictionary<string, BitmapSource?> cache = Field<Dictionary<string, BitmapSource?>>("_iconCache");
            cache["ext:.txt"] = null;
            cache["folder:" + Folder] = null;
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(diagnostics, _root);
            typeof(AppDiagnostics).GetField("_logPath", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(diagnostics, Path.Combine(_root, "diagnostics.log"));
        }
        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Window)!;
        public void Set(string name, object value) => typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(Window, value);
        public void Rebuild()
        {
            typeof(MainWindow).GetMethod("RebuildDesktopIcons", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Window, [null, false]);
            Measure();
        }
        public void Measure()
        {
            Window.IconCanvas.Measure(new Size(1200, 800));
            Window.IconCanvas.Arrange(new Rect(0, 0, 1200, 800));
        }
        public void Paste(string? path = null) => RunFileCommand(() => Window.PasteDesktopFilesAsync(path));

        public void RunFileCommand(Func<Task> command)
        {
            var previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            try
            {
                Task task = command();
                PumpUntil(() => task.IsCompleted);
                task.GetAwaiter().GetResult();
                PumpUntil(() => Field<int>("_refreshWorkerRunning") == 0 && Field<int>("_refreshRequested") == 0);
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
        }
        public void Synchronize()
        {
            Task task = (Task)typeof(MainWindow).GetMethod("RefreshDesktopSnapshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(Window, [false, null])!;
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        private static void PumpUntil(Func<bool> completed)
        {
            if (completed()) return;
            var frame = new DispatcherFrame();
            var timeout = DateTime.UtcNow.AddSeconds(5);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (completed() || DateTime.UtcNow > timeout) frame.Continue = false; };
            timer.Start(); try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
            Assert.IsTrue(completed(), "测试后台任务未在预期时间内结束。");
        }
        public void Dispose()
        {
            Set("_isClosing", true);
            typeof(MainWindow).GetMethod("StopDesktopWatchers", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Window, null);
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            // 仅删除当前测试创建的 GUID 临时目录。
            Directory.Delete(_root, true);
        }
    }
}
