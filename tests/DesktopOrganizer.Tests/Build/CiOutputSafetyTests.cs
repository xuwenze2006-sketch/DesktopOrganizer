using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class CiOutputSafetyTests
{
    [TestMethod]
    public void SkipPublish_CollectsCoverageInFreshDirectoryWithoutClearingHistory()
    {
        using var fixture = new Fixture();
        string art = fixture.Create("artifacts/scene-concept/source.kra", "original art");
        string backup = fixture.Create("artifacts/previous-release.exe", "backup");
        string publish = fixture.Create("artifacts/publish/win-x64/old.exe", "previous build");
        string stale = fixture.Create("artifacts/test-results/old.trx", "old tests");

        Assert.AreEqual(0, fixture.Run("-SkipPublish"), fixture.Output);
        Assert.AreEqual("original art", File.ReadAllText(art));
        Assert.AreEqual("backup", File.ReadAllText(backup));
        Assert.AreEqual("previous build", File.ReadAllText(publish));
        Assert.AreEqual("old tests", File.ReadAllText(stale));
        string report = Directory.GetDirectories(fixture.Reports).Single();
        Assert.IsTrue(Guid.TryParseExact(Path.GetFileName(report), "N", out _));
        Assert.AreEqual("current", File.ReadAllText(Path.Combine(report, "DesktopOrganizer.Tests.trx")));
        StringAssert.Contains(fixture.Output, "--collect XPlat Code Coverage");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void LocalTests_RunsFullSuiteWithoutReportsOrPublish(bool failTests)
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("artifacts/publish/win-x64/old.exe", "previous");
        if (failTests) fixture.Create("artifacts/test-results/old.trx", "old tests");

        Assert.AreEqual(!failTests, fixture.Run("-LocalTests", failTests) == 0, fixture.Output);
        foreach (string expected in new[] { "dotnet restore", "dotnet build", "-warnaserror", "dotnet test",
            "--no-build", "--logger console;verbosity=normal" })
            StringAssert.Contains(fixture.Output, expected);
        foreach (string forbidden in new[] { "--filter", "--collect", "--results-directory", "trx;", "dotnet publish" })
            Assert.IsFalse(fixture.Output.Contains(forbidden), fixture.Output);
        Assert.AreEqual("previous", File.ReadAllText(previous));
        if (failTests)
            Assert.AreEqual("old tests", File.ReadAllText(Directory.GetFileSystemEntries(fixture.Reports).Single()));
        else
            Assert.IsFalse(Directory.Exists(fixture.Reports));
    }

    [TestMethod]
    public void FailedTests_PreserveBothReportsAndPreviousPublish()
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("artifacts/publish/win-x64/old.exe", "previous");
        string history = fixture.Create("artifacts/test-results/123-1/DesktopOrganizer.Tests.trx", "history");
        Assert.AreNotEqual(0, fixture.Run("-ReportId 123-2", failTests: true), fixture.Output);

        Assert.AreEqual("current", File.ReadAllText(Path.Combine(fixture.Reports, "123-2/DesktopOrganizer.Tests.trx")));
        Assert.AreEqual("history", File.ReadAllText(history));
        Assert.AreEqual("previous", File.ReadAllText(previous));
    }

    [TestMethod]
    [DataRow("-RuntimeIdentifier '../scene-concept'")]
    [DataRow("-ReportId '../scene-concept'")]
    [DataRow("-ReportId 123-2")]
    public void UnsafePathOrReusedReportId_IsRejectedBeforeWritingResults(string arguments)
    {
        using var fixture = new Fixture();
        string sentinel = fixture.Create("artifacts/test-results/123-2/DesktopOrganizer.Tests.trx", "keep");
        Assert.AreNotEqual(0, fixture.Run(arguments + " -SkipPublish"), fixture.Output);
        Assert.IsFalse(fixture.Output.Contains("dotnet test"), fixture.Output);
        Assert.AreEqual("keep", File.ReadAllText(sentinel));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public string Reports => Path.Combine(_root, "artifacts/test-results");
        public string Output { get; private set; } = "";

        public Fixture()
        {
            string project = TestProjectFiles.Root;
            Create("scripts/ci.ps1", File.ReadAllText(Path.Combine(project, "scripts", "ci.ps1")));
            Create("DesktopOrganizer.slnx", "");
            Create("DesktopOrganizer.csproj", "");
            Create("tests/DesktopOrganizer.Tests/DesktopOrganizer.Tests.csproj", "");
        }

        public string Create(string relativePath, string content)
        {
            string path = Path.Combine(_root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public int Run(string arguments, bool failTests = false)
        {
            string script = Path.Combine(_root, "scripts", "ci.ps1").Replace("'", "''");
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-ExecutionPolicy");
            start.ArgumentList.Add("Bypass");
            start.ArgumentList.Add("-Command");
            // Simulate dotnet only. Exercise real report directory creation and refusal to overwrite.
            start.Environment["SIMULATE_TEST_FAILURE"] = failTests.ToString();
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                function global:dotnet {
                    $global:LASTEXITCODE = 0
                    if ($args[0] -eq '--version') { '10.0.302' }
                    if ($args[0] -eq 'test') {
                        $index = [Array]::IndexOf($args, '--results-directory')
                        if ($index -ge 0) {
                            $path = Join-Path $args[$index + 1] 'DesktopOrganizer.Tests.trx'
                            [IO.File]::WriteAllText($path, 'current')
                        }
                        if ($env:SIMULATE_TEST_FAILURE -eq 'True') { $global:LASTEXITCODE = 1 }
                    }
                }
                """ + "\n& '" + script + "' " + arguments);
            using var process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("CI path test timed out.");
            }
            Output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            return process.ExitCode;
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
