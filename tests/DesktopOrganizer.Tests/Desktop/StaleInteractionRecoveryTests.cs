using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class StaleInteractionRecoveryTests
{
    [STATestMethod]
    public void RecoverStaleInteractionState_PressedWithoutCaptureRestoresInterruptedDrag()
    {
        using var fixture = new Fixture();
        Border icon = fixture.BeginInterruptedDrag();

        fixture.Recover(null, MouseButtonState.Pressed);

        fixture.AssertRecovered(icon);
    }

    [STATestMethod]
    public void RecoverStaleInteractionState_PressedWithExpectedCapturePreservesDrag()
    {
        using var fixture = new Fixture();
        Border icon = fixture.BeginInterruptedDrag();

        fixture.Recover(icon, MouseButtonState.Pressed);

        Assert.IsTrue(fixture.IsInteractionActive);
        Assert.AreSame(icon, fixture.Field<UIElement>("_draggedElement"));
        Assert.IsTrue(fixture.Field<bool>("_dragAllowsLayoutMove"));
        Assert.AreEqual(400d, Canvas.GetLeft(icon));
        Assert.AreEqual(500d, Canvas.GetTop(icon));
        Assert.AreEqual(Fixture.InitialStatus, fixture.Window.StatusText.Text);
        fixture.AssertLayoutUnchanged();
    }

    [STATestMethod]
    public void RecoverStaleInteractionState_PressedWithoutCapturePreservesPendingIconDrag()
    {
        using var fixture = new Fixture();
        Border icon = fixture.AddFreeIcon();
        fixture.Set("_pendingIconDragElement", icon);
        fixture.Set("_pendingSingleItemSelection", true);

        fixture.Recover(null, MouseButtonState.Pressed);

        Assert.IsTrue(fixture.IsInteractionActive);
        Assert.AreSame(icon, fixture.Field<UIElement>("_pendingIconDragElement"));
        Assert.IsNull(fixture.Field<UIElement?>("_draggedElement"));
        Assert.IsTrue(fixture.Field<bool>("_pendingSingleItemSelection"));
        Assert.AreEqual(100d, Canvas.GetLeft(icon));
        Assert.AreEqual(200d, Canvas.GetTop(icon));
        Assert.AreEqual(Fixture.InitialStatus, fixture.Window.StatusText.Text);
        fixture.AssertLayoutUnchanged();
    }

    [STATestMethod]
    public void RecoverStaleInteractionState_ReleasedWithExpectedCaptureRestoresInterruptedDrag()
    {
        using var fixture = new Fixture();
        Border icon = fixture.BeginInterruptedDrag();

        fixture.Recover(icon, MouseButtonState.Released);

        fixture.AssertRecovered(icon);
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        public const string InitialStatus = "等待拖动";
        private string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        private AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public bool IsInteractionActive => (bool)Invoke("IsUserInteractionActive")!;

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            // 不调用 Show/Loaded，不捕获鼠标；只向恢复核心传入鼠标状态。
            Window = new MainWindow(false, _ => { }, new DesktopPathResolver(_ => Root),
                desktopFileClipboard: new UnusedFileClipboard(),
                writeClipboardText: _ => throw new AssertFailedException("不应写入真实剪贴板。"));
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Set("_desktopItemTypes", new DesktopItemTypeLookup(_ => false, _ => false));
            Set("_isSafeModeActive", true);
            Set("_layoutWriteProtected", true);
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!.SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
            Window.StatusText.Text = InitialStatus;
            Assert.IsNull(Mouse.Captured, "离线测试不应持有真实鼠标捕获。");
        }

        public Border AddFreeIcon()
        {
            string path = Path.Combine(Root, "Item.txt");
            Field<Dictionary<string, string>>("_desktopItems")["Item.txt"] = path;
            Layout.FreeIcons["Item.txt"] = new IconPosition { X = 100, Y = 200 };
            var icon = new Border { Tag = new IconTag { DisplayName = "Item.txt", FullPath = path } };
            Canvas.SetLeft(icon, 100);
            Canvas.SetTop(icon, 200);
            Window.IconCanvas.Children.Add(icon);
            return icon;
        }

        public Border BeginInterruptedDrag()
        {
            Border icon = AddFreeIcon();
            Set("_draggedElement", icon);
            Set("_dragOriginalPosition", new IconPosition { X = 100, Y = 200 });
            Set("_dragAllowsLayoutMove", true);
            Canvas.SetLeft(icon, 400);
            Canvas.SetTop(icon, 500);
            Panel.SetZIndex(icon, 5000);
            Assert.IsTrue(IsInteractionActive);
            return icon;
        }

        public void Recover(IInputElement? captured, MouseButtonState leftButton) =>
            Invoke("RecoverStaleInteractionStateCore", captured, leftButton);

        public void AssertRecovered(Border icon)
        {
            Assert.IsFalse(IsInteractionActive);
            Assert.IsNull(Field<UIElement?>("_draggedElement"));
            Assert.IsNull(Field<IconPosition?>("_dragOriginalPosition"));
            Assert.IsNull(Field<UIElement?>("_pendingIconDragElement"));
            Assert.IsFalse(Field<bool>("_dragAllowsLayoutMove"));
            Assert.AreEqual(100d, Canvas.GetLeft(icon));
            Assert.AreEqual(200d, Canvas.GetTop(icon));
            Assert.AreEqual(200, Panel.GetZIndex(icon));
            Assert.AreEqual("已恢复异常中断的拖动状态", Window.StatusText.Text);
            AssertLayoutUnchanged();
        }

        public void AssertLayoutUnchanged()
        {
            Assert.AreEqual(100d, Layout.FreeIcons["Item.txt"].X);
            Assert.AreEqual(200d, Layout.FreeIcons["Item.txt"].Y);
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        public void Set(string name, object? value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        private object? Invoke(string name, params object?[] args) =>
            typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);

        public void Dispose()
        {
            Set("_isClosing", true);
            Window.DisposeFocusCountdown();
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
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

            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }

    private sealed class UnusedFileClipboard : IDesktopFileClipboard
    {
        public bool ContainsFiles => false;
        public uint Sequence => throw new AssertFailedException("不应读取真实剪贴板序列。");
        public string[] ReadFiles() => throw new AssertFailedException("不应读取真实剪贴板文件。");
        public void CopyFiles(string[] paths) => throw new AssertFailedException("不应复制真实文件。");
        public void Paste(string targetFolder, IntPtr owner, uint expectedSequence) =>
            throw new AssertFailedException("不应粘贴真实文件。");
    }
}
