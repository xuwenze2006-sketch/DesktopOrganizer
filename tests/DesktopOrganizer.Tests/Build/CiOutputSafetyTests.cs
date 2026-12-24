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

    [TestMethod]
    [DataRow("restore")]
    [DataRow("publish")]
    [DataRow("missing")]
    [DataRow("empty")]
    [DataRow("archive")]
    [DataRow("checksums")]
    [DataRow("locked")]
    [DataRow("busy")]
    public void PublishFailure_PreservesPreviousPackageAndBothReports(string failure)
    {
        using var fixture = new Fixture();
        string application = fixture.Create("artifacts/publish/win-x64/DesktopOrganizer.exe", "old executable");
        string settings = fixture.Create("artifacts/publish/win-x64/sub/settings.ini", "custom");
        string archive = fixture.Create("artifacts/DesktopOrganizer-win-x64.zip", "old archive");
        string checksum = fixture.Create("artifacts/DesktopOrganizer-win-x64.sha256", "old checksums");
        string history = fixture.Create("artifacts/test-results/123-1/history.trx", "history");
        // A locked checksum fails only after the active directory and archive were exchanged.
        using (var block = failure switch
        {
            "locked" => File.Open(checksum, FileMode.Open, FileAccess.Read, FileShare.Read),
            "busy" => File.Open(fixture.PathFor("artifacts/ci-win-x64.lock"), FileMode.Create, FileAccess.Write, FileShare.None),
            _ => null
        })
        {
            Assert.AreNotEqual(0, fixture.Run("-ReportId 123-2", scenario: failure), fixture.Output);
        }

        Assert.AreEqual("old executable", File.ReadAllText(application));
        Assert.AreEqual("custom", File.ReadAllText(settings));
        Assert.AreEqual("old archive", File.ReadAllText(archive));
        Assert.AreEqual("old checksums", File.ReadAllText(checksum));
        Assert.AreEqual("history", File.ReadAllText(history));
        Assert.AreEqual("current", File.ReadAllText(Path.Combine(fixture.Reports, "123-2/DesktopOrganizer.Tests.trx")));
        if (failure == "restore") Assert.IsEmpty(fixture.Stages);
        else
        {
            if (failure == "busy") Assert.IsEmpty(fixture.Backups);
            string stage = fixture.Stages.Single();
            Assert.IsTrue(File.Exists(Path.Combine(stage, "win-x64/nested/data.txt")));
            if (failure == "locked")
            {
                StringAssert.Contains(fixture.Output, "previous outputs restored");
                Assert.IsTrue(File.Exists(Path.Combine(stage, "DesktopOrganizer-win-x64.zip")));
            }
        }
    }

    [TestMethod]
    [DataRow("powershell.exe")]
    [DataRow("pwsh.exe")]
    public void LockedManifest_RollsBackAllThreeInstalledDeliverables(string shell)
    {
        if (shell == "pwsh.exe" && CommandWrapperExitCodeTests.FindPwshDirectory() == null)
            Assert.Inconclusive("PowerShell 7 is not available on PATH.");
        using var fixture = new Fixture();
        Assert.AreEqual(0, fixture.Run("-ReportId 123-1", scenario: "previous", shell: shell), fixture.Output);
        string[] paths = ["publish/win-x64/DesktopOrganizer.exe", "DesktopOrganizer-win-x64.zip",
            "DesktopOrganizer-win-x64.sha256", "DesktopOrganizer-win-x64.ci-files"];
        var originals = paths.Select(path => File.ReadAllBytes(fixture.PathFor("artifacts/" + path))).ToArray();
        using (File.Open(fixture.PathFor("artifacts/" + paths[^1]), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.AreNotEqual(0, fixture.Run("-ReportId 123-2", shell: shell), fixture.Output);
        }

        StringAssert.Contains(fixture.Output, "previous outputs restored");
        string staging = fixture.Stages.Single();
        Assert.AreEqual("new", File.ReadAllText(Path.Combine(staging, "win-x64/DesktopOrganizer.exe")));
        for (int i = 0; i < paths.Length; i++)
            CollectionAssert.AreEqual(originals[i], File.ReadAllBytes(fixture.PathFor("artifacts/" + paths[i])), paths[i]);
    }

    [TestMethod]
    [DataRow("first")]
    [DataRow("clean")]
    [DataRow("extra-file")]
    [DataRow("empty-directory")]
    [DataRow("modified")]
    [DataRow("legacy")]
    public void SuccessfulPublish_UpdatesFixedPathsAndRetainsUnownedFiles(string prior)
    {
        using var fixture = new Fixture();
        const string exeRelative = "artifacts/publish/win-x64/DesktopOrganizer.exe";
        const string zipRelative = "artifacts/DesktopOrganizer-win-x64.zip";
        const string shaRelative = "artifacts/DesktopOrganizer-win-x64.sha256";
        if (prior == "legacy")
        {
            fixture.Create(exeRelative, "previous");
            fixture.Create(zipRelative, "previous zip");
            fixture.Create(shaRelative, "previous hash");
        }
        else if (prior != "first")
        {
            Assert.AreEqual(0, fixture.Run("-ReportId 123-1", scenario: "previous"), fixture.Output);
            if (prior == "extra-file") fixture.Create("artifacts/publish/win-x64/sub/keep.txt", "keep");
            if (prior == "empty-directory") Directory.CreateDirectory(fixture.PathFor("artifacts/publish/win-x64/empty"));
            if (prior == "modified") fixture.Create(exeRelative, "edited");
        }

        Assert.AreEqual(0, fixture.Run("-ReportId 123-2"), fixture.Output);
        Assert.IsEmpty(fixture.Stages);
        Assert.AreEqual("new", File.ReadAllText(fixture.PathFor(exeRelative)));
        using (var archive = System.IO.Compression.ZipFile.OpenRead(fixture.PathFor(zipRelative)))
        {
            using var reader = new StreamReader(archive.GetEntry("DesktopOrganizer.exe")!.Open());
            Assert.AreEqual("new", reader.ReadToEnd());
            Assert.IsTrue(archive.Entries.Any(e => e.FullName.Replace('\\', '/') == "nested/data.txt"));
        }
        string Hash(string path) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(fixture.PathFor(path))));
        CollectionAssert.AreEqual(new[] { $"{Hash(exeRelative)}  {exeRelative}", $"{Hash(zipRelative)}  {zipRelative}" },
            File.ReadAllLines(fixture.PathFor(shaRelative)));

        if (prior is "first" or "clean") Assert.IsEmpty(fixture.Backups);
        else
        {
            string backup = fixture.Backups.Single();
            Assert.AreEqual(prior == "modified" ? "edited" : "previous",
                File.ReadAllText(Path.Combine(backup, "win-x64/DesktopOrganizer.exe")));
            Assert.IsTrue(File.Exists(Path.Combine(backup, "DesktopOrganizer-win-x64.zip")));
            Assert.IsTrue(File.Exists(Path.Combine(backup, "DesktopOrganizer-win-x64.sha256")));
            if (prior == "extra-file")
                Assert.AreEqual("keep", File.ReadAllText(Path.Combine(backup, "win-x64/sub/keep.txt")));
            if (prior == "empty-directory") Assert.IsTrue(Directory.Exists(Path.Combine(backup, "win-x64/empty")));
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public string PathFor(string relativePath) => Path.Combine(_root, relativePath);
        public string[] Stages => Directory.GetDirectories(PathFor("artifacts"), "ci-staging-*");
        public string[] Backups => Directory.GetDirectories(PathFor("artifacts"), "ci-previous-*");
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

        public int Run(string arguments, bool failTests = false, string scenario = "new", string shell = "powershell.exe")
        {
            string script = Path.Combine(_root, "scripts", "ci.ps1").Replace("'", "''");
            var start = new ProcessStartInfo(shell)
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
            start.Environment["CI_SCENARIO"] = scenario;
            start.Environment["SIMULATE_TEST_FAILURE"] = failTests.ToString();
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                function global:dotnet {
                    $global:LASTEXITCODE = 0
                    if ($args[0] -eq '--version') { '10.0.302' }
                    if ($args[0] -eq 'restore' -and $args -contains '--runtime' -and $env:CI_SCENARIO -eq 'restore') {
                        $global:LASTEXITCODE = 18
                    }
                    if ($args[0] -eq 'publish') {
                        $package = $args[[Array]::IndexOf($args, '--output') + 1]
                        [IO.Directory]::CreateDirectory((Join-Path $package 'nested')) | Out-Null
                        [IO.File]::WriteAllText((Join-Path $package 'nested/data.txt'), 'data')
                        if ($env:CI_SCENARIO -eq 'publish') { $global:LASTEXITCODE = 19; return }
                        if ($env:CI_SCENARIO -eq 'missing') { return }
                        $text = if ($env:CI_SCENARIO -eq 'empty') { '' } else { $env:CI_SCENARIO }
                        [IO.File]::WriteAllText((Join-Path $package 'DesktopOrganizer.exe'), $text)
                        if ($env:CI_SCENARIO -in 'archive', 'checksums') {
                            $extension = if ($env:CI_SCENARIO -eq 'archive') { 'zip' } else { 'sha256' }
                            $file = Join-Path (Split-Path -Parent $package) "DesktopOrganizer-win-x64.$extension"
                            [IO.File]::WriteAllText($file, 'conflict')
                        }
                    }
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
