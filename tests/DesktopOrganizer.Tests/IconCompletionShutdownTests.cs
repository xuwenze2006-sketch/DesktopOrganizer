using System.IO;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class IconCompletionShutdownTests
{
    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ClosingWindow_LateSlowResultDoesNotCreateOrAppendLog(bool existingLog)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        string path = Path.Combine(fixture.Root, "diagnostics.log");
        byte[]? original = null;
        if (existingLog)
        {
            fixture.Field<AppDiagnostics>("_diagnostics").Log("existing shutdown receipt");
            original = File.ReadAllBytes(path);
        }
        fixture.Set("_isClosing", true);
        fixture.Invoke("IconLoadCompletedOnWorkerThread", Result());
        if (existingLog) CollectionAssert.AreEqual(original!, File.ReadAllBytes(path));
        else Assert.IsFalse(File.Exists(path), "A result arriving after closing must not create a diagnostic file.");
        Assert.AreEqual(0, fixture.Field<System.Collections.IDictionary>("_iconCache").Count);
    }

    [STATestMethod]
    public void ActiveWindow_SlowResultStillLogsAndCompletesNullIcon()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        fixture.Invoke("IconLoadCompletedOnWorkerThread", Result());
        fixture.Window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        string log = File.ReadAllText(Path.Combine(fixture.Root, "diagnostics.log"));
        StringAssert.Contains(log, "SLOW operation=shell-icon-load, elapsedMs=750");
        var cache = fixture.Field<System.Collections.IDictionary>("_iconCache");
        Assert.IsTrue(cache.Contains("ext:.late-shutdown-test"));
        Assert.IsNull(cache["ext:.late-shutdown-test"]);
    }

    private static IconLoadResult Result() => new(
        new IconLoadRequestKey("ext:.late-shutdown-test", 0, 0), null, TimeSpan.FromMilliseconds(750));
}
