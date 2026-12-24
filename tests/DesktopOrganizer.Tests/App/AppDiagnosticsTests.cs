using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class AppDiagnosticsTests
{
    [TestMethod]
    public void DefaultDiagnostics_TestProcessKeepsAllLogEntriesInIsolatedDirectory()
    {
        var diagnostics = new AppDiagnostics();
        Assert.AreEqual(PetLibraryTestEnvironment.RunDirectory, diagnostics.LogDirectory);
        string isolatedRoot = Path.GetFullPath(Path.Combine(TestProjectFiles.Root,
            "artifacts", "test-runs")) + Path.DirectorySeparatorChar;
        Assert.IsTrue(Path.GetFullPath(diagnostics.LogDirectory).StartsWith(
            isolatedRoot, StringComparison.OrdinalIgnoreCase),
            "默认诊断必须在测试入口初始化的隔离目录中，不能向用户运行日志写入测试记录。");
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            AppDiagnostics.InitializeDefaultDirectory(Path.Combine(isolatedRoot, "late-switch")),
            "初始化后不能再切换默认目录，让后续窗口串写到另一份日志。");

        string marker = "diagnostics-isolation-" + Guid.NewGuid().ToString("N");
        diagnostics.Log(marker + "-single");
        diagnostics.LogBatch([marker + "-batch-first", marker + "-batch-second"]);
        diagnostics.LogSlowOperation(marker + "-slow", TimeSpan.FromMilliseconds(750), 3);

        string[] entries = Directory.EnumerateFiles(diagnostics.LogDirectory, "desktoporganizer-*.log")
            .SelectMany(File.ReadAllLines)
            .Where(line => line.Contains(marker, StringComparison.Ordinal))
            .Select(line => line[24..]).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            marker + "-single", marker + "-batch-first", marker + "-batch-second",
            "SLOW operation=" + marker + "-slow, elapsedMs=750, items=3"
        }, entries);
        Assert.AreEqual(diagnostics.LogDirectory, new AppDiagnostics().LogDirectory,
            "同一测试进程中的后续默认实例也应使用已初始化的隔离目录。");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LogBatch_PreservesEntriesAndWriteFailureDoesNotBlockLaterLogs(bool blocked)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        AppDiagnostics diagnostics = fixture.Field<AppDiagnostics>("_diagnostics");
        string logPath = Path.Combine(fixture.Root, "diagnostics.log");
        diagnostics.Log("已有记录");
        MethodInfo? logBatch = typeof(AppDiagnostics).GetMethod("LogBatch");
        Assert.IsNotNull(logBatch, "需要保留逐条记录的批量日志入口。");

        string blockedPath = Path.Combine(fixture.Root, "blocked");
        if (blocked)
        {
            File.WriteAllText(blockedPath, "保留原文件");
            SetPaths(blockedPath, Path.Combine(blockedPath, "diagnostics.log"));
        }
        logBatch.Invoke(diagnostics, [new[] { "第一条：旧名→新名", "第二条：路径含 空格" }]);
        if (blocked)
        {
            Assert.AreEqual("保留原文件", File.ReadAllText(blockedPath));
            SetPaths(fixture.Root, logPath);
        }
        diagnostics.Log("后续记录");

        byte[] bytes = File.ReadAllBytes(logPath);
        Assert.IsFalse(bytes.AsSpan().StartsWith(new byte[] { 0xef, 0xbb, 0xbf }), "日志保持无 BOM UTF-8。");
        string[] lines = new UTF8Encoding(false, true).GetString(bytes)
            .Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        foreach (string line in lines)
        {
            Assert.IsTrue(line.Length > 24);
            Assert.IsTrue(DateTime.TryParseExact(line[..23], "yyyy-MM-dd HH:mm:ss.fff",
                CultureInfo.CurrentCulture, DateTimeStyles.None, out _), "每条记录仍有独立时间戳。");
            Assert.AreEqual(' ', line[23]);
        }
        CollectionAssert.AreEqual(blocked ? new[] { "已有记录", "后续记录" }
            : ["已有记录", "第一条：旧名→新名", "第二条：路径含 空格", "后续记录"],
            lines.Select(line => line[24..]).ToArray());

        void SetPaths(string directory, string path)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(AppDiagnostics).GetField("_logDirectory", flags)!.SetValue(diagnostics, directory);
            typeof(AppDiagnostics).GetField("_logPath", flags)!.SetValue(diagnostics, path);
        }
    }
}
