using System.IO;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FilePasteBatchTests
{
    [STATestMethod]
    [DataRow("missing")]
    [DataRow("relative")]
    [DataRow("clipboard")]
    [DataRow("canceled")]
    [DataRow("success")]
    public void PasteBatch_ReservesBeforeYieldAndKeepsInputLiveDuringPreflight(string change)
    {
        using var f = PrepareBatch();
        if (change == "missing") f.Clipboard.Sources[^1] += ".missing";
        if (change == "relative") f.Clipboard.Sources[^1] = "relative.txt";
        int reader = -1;
        f.Clipboard.DuringRead = () => reader = Environment.CurrentManagedThreadId;
        int ui = Environment.CurrentManagedThreadId;
        bool busy = false;
        bool sawProgress = false;
        int calls = 0;
        f.Clipboard.DuringPaste = () => Interlocked.Increment(ref calls);

        f.RunFileCommand(async () =>
        {
            var input = f.Window.Dispatcher.InvokeAsync(() =>
            {
                busy = f.Field<int>("_fileOperationCount") == 1 &&
                    f.Field<HashSet<string>>("_pendingFileOperationPaths").IsSupersetOf([f.Source, f.Folder]);
                sawProgress = f.Window.StatusText.Text.Contains("核对", StringComparison.Ordinal);
                if (change == "clipboard") f.Clipboard.Sequence++;
                if (change == "canceled") f.Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            }, DispatcherPriority.Send);
            Task job = f.Window.PasteDesktopFilesAsync(f.Folder);
            await input;
            await job;
        });

        Assert.AreEqual(ui, reader, "剪贴板列表仍须由 STA 界面线程读取。");
        Assert.IsTrue(busy, "首次让出界面前应已预留源和目标。");
        Assert.IsTrue(sawProgress, "预检不能先占住界面线程读完每个文件。");
        Assert.AreEqual(change == "success" ? 1 : 0, calls);
        AssertReleased(f);
        StringAssert.Contains(f.Window.StatusText.Text, change switch
        {
            "success" => "已交由 Windows",
            "canceled" => "已取消",
            "clipboard" => "剪贴板已变化",
            _ => "源项目"
        });
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PasteBatch_SlowIdentityCheckRunsOffDispatcherAndRechecksBeforeShell(bool replace)
    {
        using var f = PrepareBatch(500);
        var request = FilePasteRequest.Capture(f.Clipboard, f.Folder, f.Clipboard.Sequence, null, null);
        int ui = Environment.CurrentManagedThreadId, reads = 0;
        bool readOnUi = false;
        using var resume = new ManualResetEventSlim();
        string? ReadIdentity(string path)
        {
            readOnUi |= ui == Environment.CurrentManagedThreadId;
            if (++reads == 1 && !readOnUi && !resume.Wait(TimeSpan.FromSeconds(4))) throw new TimeoutException();
            return NativeMethods.TryGetFileIdentity(path, out string? id, openReparsePoint: true) ? id : null;
        }

        f.RunFileCommand(async () =>
        {
            var work = request.PrepareAsync(CancellationToken.None, ReadIdentity);
            await f.Window.Dispatcher.InvokeAsync(resume.Set, DispatcherPriority.Input);
            await work;
        });
        Assert.IsFalse(readOnUi);
        Assert.AreEqual(501, reads, "相同路径不应重复取身份。");
        if (replace)
        {
            string path = f.Clipboard.Sources[^2];
            File.Move(path, path + ".old");
            File.WriteAllText(path, "replacement");
        }
        string? reason = request.CheckBeforePaste(f.Clipboard, CancellationToken.None);
        if (replace) StringAssert.Contains(reason!, "源项目已变化");
        else Assert.IsNull(reason);
    }

    private static Fixture PrepareBatch(int count = 64)
    {
        var f = new Fixture();
        f.Set("_isAttachedToDesktop", true);
        f.Synchronize();
        var root = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(f.Target)!, "external")).FullName;
        string[] files = Enumerable.Range(0, count).Select(i => Path.Combine(root, $"{i}.txt")).ToArray();
        foreach (string path in files) File.WriteAllText(path, "batch");
        f.Clipboard.Sources = [f.Source, .. files, f.Source];
        return f;
    }

    private static void AssertReleased(Fixture f)
    {
        Assert.AreEqual(0, f.Field<int>("_fileOperationCount"));
        Assert.IsEmpty(f.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.IsFalse(File.Exists(f.Field<string>("_fileOperationJournalPath")));
    }
}
