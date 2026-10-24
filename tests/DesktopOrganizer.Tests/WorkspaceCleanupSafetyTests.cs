using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class WorkspaceCleanupSafetyTests
{
    [TestMethod]
    [DataRow("")]
    [DataRow("-PermanentlyDelete")]
    [DataRow("-Apply -PermanentlyDelete -WhatIf")]
    public void Preview_PreservesBuildCaches(string arguments)
    {
        using var fixture = new Fixture();
        string cache = fixture.Create("bin/nested/cache.dll", "rebuildable");

        Assert.AreEqual(0, fixture.Run(arguments), fixture.Output);
        Assert.AreEqual("rebuildable", File.ReadAllText(cache));
    }

    [TestMethod]
    public void PermanentCleanup_RemovesOnlyExplicitBuildCaches()
    {
        using var fixture = new Fixture();
        string[] caches = ["bin", "obj", "tests/DesktopOrganizer.Tests/bin",
            "tests/DesktopOrganizer.Tests/obj", "artifacts/build/bin", "artifacts/build/obj"];
        string[] protectedPaths = ["release/win-x64/DesktopOrganizer.exe", "Assets/source.png",
            "artifacts/artwork/bin/source.kra", "artifacts/test-results/old.trx",
            "artifacts/backups/layout.json", "artifacts/build/keep.txt", "layout.json"];
        foreach (string path in caches) fixture.Create(path + "/nested/generated.dll", "cache");
        foreach (string path in protectedPaths) fixture.Create(path, "keep");

        Assert.AreEqual(0, fixture.Run("-Apply -PermanentlyDelete"), fixture.Output);
        foreach (string path in caches) Assert.IsFalse(Directory.Exists(fixture.PathFor(path)), path);
        foreach (string path in protectedPaths) Assert.AreEqual("keep", File.ReadAllText(fixture.PathFor(path)), path);
    }

    [TestMethod]
    [DataRow("Tracked", "containing tracked files")]
    [DataRow("NotIgnored", "not ignored")]
    [DataRow("RunningOutput", "process is running")]
    [DataRow("RelativeBuild", "build or test process")]
    [DataRow("WrongBranch", "only supported on main")]
    public void UnsafeTarget_RejectsBeforeDeletingAnyCache(string scenario, string expectedMessage)
    {
        using var fixture = new Fixture();
        string first = fixture.Create("bin/cache.dll", "keep first");
        string second = fixture.Create("obj/cache.tmp", "keep second");

        Assert.AreNotEqual(0, fixture.Run("-Apply -PermanentlyDelete", scenario), fixture.Output);
        StringAssert.Contains(fixture.Output, expectedMessage);
        Assert.AreEqual("keep first", File.ReadAllText(first));
        Assert.AreEqual("keep second", File.ReadAllText(second));
    }

    [TestMethod]
    public void NestedJunction_RejectsBeforeDeletingAnyCache()
    {
        using var fixture = new Fixture();
        string first = fixture.Create("bin/cache.dll", "keep first");
        string protectedFile = fixture.Create("artifacts/artwork/source.kra", "keep art");
        Directory.CreateDirectory(fixture.PathFor("obj"));

        Assert.AreNotEqual(0, fixture.Run("-Apply -PermanentlyDelete", "Junction"), fixture.Output);
        StringAssert.Contains(fixture.Output, "link or junction");
        Assert.AreEqual("keep first", File.ReadAllText(first));
        Assert.AreEqual("keep art", File.ReadAllText(protectedFile));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public string Output { get; private set; } = "";

        public Fixture()
        {
            Create("scripts/clean-workspace.ps1", File.ReadAllText(Path.Combine(TestProjectFiles.Root, "scripts", "clean-workspace.ps1")));
            Directory.CreateDirectory(PathFor(".git"));
        }

        public string PathFor(string relativePath) => Path.Combine(_root, relativePath);

        public string Create(string relativePath, string content)
        {
            string path = PathFor(relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public int Run(string arguments, string scenario = "Safe")
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string option in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command" })
                start.ArgumentList.Add(option);
            // Only Git metadata and the process inventory are simulated. The real script
            // validates paths, traverses directories and deletes isolated fixture files.
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                function global:git {
                    if ($args[0] -ne '-C' -or $args[1] -ne $env:CLEANUP_TEST_ROOT) { throw 'Unexpected Git root.' }
                    $global:LASTEXITCODE = 0
                    switch ($args[2]) {
                        'rev-parse' { $env:CLEANUP_TEST_ROOT }
                        'branch' { if ($env:CLEANUP_TEST_SCENARIO -eq 'WrongBranch') { 'other' } else { 'main' } }
                        'ls-files' { if ($env:CLEANUP_TEST_SCENARIO -eq 'Tracked' -and $args[-1] -eq 'obj') { 'obj/owned.txt' } }
                        'check-ignore' { if ($env:CLEANUP_TEST_SCENARIO -eq 'NotIgnored' -and $args[-1] -eq 'obj/') { $global:LASTEXITCODE = 1 } }
                        default { throw 'Unexpected Git command.' }
                    }
                }
                function global:Get-CimInstance {
                    param($ClassName)
                    if ($ClassName -ne 'Win32_Process') { throw 'Unexpected process query.' }
                    if ($env:CLEANUP_TEST_SCENARIO -eq 'RunningOutput') {
                        [pscustomobject]@{ Name = 'DesktopOrganizer.exe'; ExecutablePath = (Join-Path $env:CLEANUP_TEST_ROOT 'bin/app.exe'); CommandLine = '' }
                    }
                    if ($env:CLEANUP_TEST_SCENARIO -eq 'RelativeBuild') {
                        [pscustomobject]@{ Name = 'dotnet.exe'; ExecutablePath = ''; CommandLine = 'dotnet build DesktopOrganizer.slnx -c Release' }
                    }
                }
                if ($env:CLEANUP_TEST_SCENARIO -eq 'Junction') {
                    New-Item -ItemType Junction -Path (Join-Path $env:CLEANUP_TEST_ROOT 'obj/link') -Target (Join-Path $env:CLEANUP_TEST_ROOT 'artifacts/artwork') | Out-Null
                }
                """ + "\n& '" + PathFor("scripts/clean-workspace.ps1").Replace("'", "''") + "' " + arguments);
            start.Environment["CLEANUP_TEST_ROOT"] = _root;
            start.Environment["CLEANUP_TEST_SCENARIO"] = scenario;
            using var process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Workspace cleanup test timed out.");
            }
            Output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            return process.ExitCode;
        }

        public void Dispose()
        {
            string junction = PathFor("obj/link");
            if (Directory.Exists(junction)) Directory.Delete(junction);
            Directory.Delete(_root, recursive: true);
        }
    }
}
