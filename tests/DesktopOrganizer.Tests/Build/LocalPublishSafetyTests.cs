using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class LocalPublishSafetyTests
{
    [TestMethod]
    [DataRow("NU1900", false, true)]
    [DataRow("NU1901", false, false)]
    [DataRow("NU1902", false, false)]
    [DataRow("NU1903", false, false)]
    [DataRow("NU1904", false, false)]
    [DataRow("CS0168", false, false)]
    [DataRow("NU1301", true, false)]
    public void PublishDiagnostics_OnlyAuditDataWarningMayActivatePackage(string code, bool isError, bool succeeds)
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        string nested = fixture.Create("release/win-x64/nested/settings.txt", "previous settings");
        string diagnosticTask = isError ? "Error" : "Warning";
        // Exercise the real SDK's warning policy with an offline Publish target, never an application.
        fixture.Create("DesktopOrganizer.csproj", $$"""
            <Project>
              <Target Name="Restore" />
              <Target Name="Publish">
                <{{diagnosticTask}} Code="{{code}}" Text="Isolated publish diagnostic" />
                <MakeDir Directories="$(PublishDir)" />
                <WriteLinesToFile File="$(PublishDir)/DesktopOrganizer.exe" Lines="new executable" Overwrite="true" />
              </Target>
            </Project>
            """);

        int exitCode = fixture.RunActualCore();

        Assert.AreEqual(succeeds, exitCode == 0, fixture.Output);
        StringAssert.Contains(fixture.Output, (succeeds ? "warning " : "error ") + code);
        if (succeeds)
        {
            Assert.AreEqual("new executable", File.ReadAllText(previous).Trim());
            Assert.HasCount(1, fixture.Backups);
            Assert.AreEqual("previous executable", File.ReadAllText(Path.Combine(fixture.Backups[0], "DesktopOrganizer.exe")));
            Assert.AreEqual("previous settings", File.ReadAllText(Path.Combine(fixture.Backups[0], "nested/settings.txt")));
            Assert.HasCount(0, fixture.StagingDirectories);
        }
        else
        {
            Assert.AreEqual("previous executable", File.ReadAllText(previous));
            Assert.AreEqual("previous settings", File.ReadAllText(nested));
            Assert.HasCount(0, fixture.Backups);
            Assert.HasCount(1, fixture.StagingDirectories);
        }
    }

    [TestMethod]
    public void InvalidProject_PreservesPreviousRelease()
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        string nested = fixture.Create("release/win-x64/nested/settings.txt", "previous settings");
        fixture.Create("DesktopOrganizer.csproj", "<Project>");

        Assert.AreNotEqual(0, fixture.RunBatch(), fixture.Output);
        Assert.IsTrue(File.Exists(previous), "发布失败不得删除旧程序。\n" + fixture.Output);
        Assert.AreEqual("previous executable", File.ReadAllText(previous));
        Assert.AreEqual("previous settings", File.ReadAllText(nested));
    }

    [TestMethod]
    [DataRow("PartialFailure")]
    [DataRow("MissingExecutable")]
    public void IncompletePublish_PreservesPreviousRelease(string scenario)
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        string nested = fixture.Create("release/win-x64/nested/settings.txt", "previous settings");

        Assert.AreNotEqual(0, fixture.RunCore(scenario), fixture.Output);
        Assert.AreEqual("previous executable", File.ReadAllText(previous));
        Assert.AreEqual("previous settings", File.ReadAllText(nested));
        Assert.HasCount(0, fixture.Backups);
        Assert.HasCount(1, fixture.StagingDirectories);
        Assert.AreEqual("partial output", File.ReadAllText(Path.Combine(fixture.StagingDirectories[0], "partial.txt")));
    }

    [TestMethod]
    public void SuccessfulPublish_ActivatesNewPackageAndRetainsCompletePreviousPackage()
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        fixture.Create("release/win-x64/nested/settings.txt", "previous settings");
        string unrelated = fixture.Create("release/other-version/keep.txt", "unrelated package");

        Assert.AreEqual(0, fixture.RunCore("Success"), fixture.Output);
        Assert.AreEqual("new executable", File.ReadAllText(previous));
        Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(previous)!, "nested/settings.txt")));
        Assert.HasCount(1, fixture.Backups);
        Assert.AreEqual("previous executable", File.ReadAllText(Path.Combine(fixture.Backups[0], "DesktopOrganizer.exe")));
        Assert.AreEqual("previous settings", File.ReadAllText(Path.Combine(fixture.Backups[0], "nested/settings.txt")));
        Assert.HasCount(0, fixture.StagingDirectories);
        Assert.AreEqual("unrelated package", File.ReadAllText(unrelated));
    }

    [TestMethod]
    public void FirstPublish_ActivatesWithoutCreatingAnEmptyBackup()
    {
        using var fixture = new Fixture();
        Assert.AreEqual(0, fixture.RunCore("Success"), fixture.Output);
        Assert.AreEqual("new executable", File.ReadAllText(Path.Combine(fixture.ReleaseRoot, "win-x64/DesktopOrganizer.exe")));
        Assert.HasCount(0, fixture.Backups);
        Assert.HasCount(0, fixture.StagingDirectories);
    }

    [TestMethod]
    public void LockedPreviousDirectory_PreservesOldOutputAndKeepsNewPackageInStaging()
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        using SafeFileHandle directoryLock = OpenDirectoryWithoutDeleteSharing(Path.GetDirectoryName(previous)!);
        Assert.IsFalse(directoryLock.IsInvalid, "Failed to acquire isolated directory lock.");

        Assert.AreNotEqual(0, fixture.RunCore("Success"), fixture.Output);
        Assert.AreEqual("previous executable", File.ReadAllText(previous));
        Assert.HasCount(0, fixture.Backups);
        Assert.HasCount(1, fixture.StagingDirectories);
        Assert.AreEqual("new executable", File.ReadAllText(Path.Combine(fixture.StagingDirectories[0], "DesktopOrganizer.exe")));
    }

    [TestMethod]
    public void LockedStagingDirectory_RollsPreviousPackageBackToOriginalLocation()
    {
        using var fixture = new Fixture();
        string previous = fixture.Create("release/win-x64/DesktopOrganizer.exe", "previous executable");
        string nested = fixture.Create("release/win-x64/nested/settings.txt", "previous settings");

        Assert.AreNotEqual(0, fixture.RunCore("LockedStaging"), fixture.Output);
        StringAssert.Contains(fixture.Output, "previous output restored");
        Assert.AreEqual("previous executable", File.ReadAllText(previous));
        Assert.AreEqual("previous settings", File.ReadAllText(nested));
        Assert.HasCount(0, fixture.Backups);
        Assert.HasCount(1, fixture.StagingDirectories);
        Assert.AreEqual("new executable", File.ReadAllText(Path.Combine(fixture.StagingDirectories[0], "DesktopOrganizer.exe")));
    }

    private static SafeFileHandle OpenDirectoryWithoutDeleteSharing(string path) =>
        CreateFile(path, 1, 3, IntPtr.Zero, 3, 0x02000000, IntPtr.Zero);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share,
        IntPtr security, uint disposition, uint flags, IntPtr template);

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public string Output { get; private set; } = "";
        public string ReleaseRoot => Path.Combine(_root, "release");
        public string[] Backups => Directory.GetDirectories(ReleaseRoot, "win-x64.backup-*");
        public string[] StagingDirectories => Directory.GetDirectories(ReleaseRoot, "win-x64.staging-*");

        public Fixture()
        {
            foreach (string name in new[] { "publish-win-x64.cmd", "publish-win-x64.ps1" })
            {
                string source = Path.Combine(TestProjectFiles.Root, "scripts", name);
                if (File.Exists(source)) Create("scripts/" + name, File.ReadAllText(source));
            }
            Create("global.json", File.ReadAllText(Path.Combine(TestProjectFiles.Root, "global.json")));
            Create("DesktopOrganizer.csproj", "<Project />");
        }

        public string Create(string relativePath, string content)
        {
            string path = Path.Combine(_root, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public int RunBatch()
        {
            var start = new ProcessStartInfo("cmd.exe")
            {
                Arguments = "/d /c \"\"" + Path.Combine(_root, "scripts", "publish-win-x64.cmd") + "\"\""
            };
            return Run(start);
        }

        public int RunActualCore()
        {
            var start = new ProcessStartInfo("powershell.exe");
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
                         Path.Combine(_root, "scripts", "publish-win-x64.ps1") })
                start.ArgumentList.Add(argument);
            start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
            return Run(start);
        }

        public int RunCore(string scenario)
        {
            string script = Path.Combine(_root, "scripts", "publish-win-x64.ps1").Replace("'", "''");
            var start = new ProcessStartInfo("powershell.exe");
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-ExecutionPolicy");
            start.ArgumentList.Add("Bypass");
            start.ArgumentList.Add("-Command");
            // Only the publisher is simulated; real filesystem renames and rollback run in isolation.
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                function global:dotnet {
                    if ((Get-Location).Path -ne $env:PUBLISH_TEST_ROOT) { throw 'Publisher must run from its project root.' }
                    $stage = $args[[Array]::IndexOf($args, '-o') + 1]
                    if (-not $stage) { throw 'Missing publish output argument.' }
                    [IO.File]::WriteAllText((Join-Path $stage 'partial.txt'), 'partial output')
                    if ($env:PUBLISH_TEST_SCENARIO -eq 'PartialFailure') { $global:LASTEXITCODE = 7; return }
                    if ($env:PUBLISH_TEST_SCENARIO -ne 'MissingExecutable') {
                        [IO.File]::WriteAllText((Join-Path $stage 'DesktopOrganizer.exe'), 'new executable')
                    }
                    if ($env:PUBLISH_TEST_SCENARIO -eq 'LockedStaging') {
                        Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles; public static class PublishDirectoryLock { [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern SafeFileHandle CreateFile(string p, uint a, uint s, IntPtr x, uint d, uint f, IntPtr t); }'
                        $global:stageLock = [PublishDirectoryLock]::CreateFile($stage, 1, 3, [IntPtr]::Zero, 3, 0x02000000, [IntPtr]::Zero)
                        if ($global:stageLock.IsInvalid) { throw 'Failed to lock isolated staging directory.' }
                    }
                    $global:LASTEXITCODE = 0
                }
                try {
                """ + "\n& '" + script + "'\n" + """
                } finally {
                    if ($global:stageLock) { $global:stageLock.Dispose() }
                }
                """);
            start.Environment["PUBLISH_TEST_SCENARIO"] = scenario;
            start.Environment["PUBLISH_TEST_ROOT"] = _root;
            return Run(start);
        }

        private int Run(ProcessStartInfo start)
        {
            start.WorkingDirectory = Path.GetTempPath();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            using var process = Process.Start(start)!;
            process.StandardInput.Close();
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Local publish test timed out.");
            }
            Output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            return process.ExitCode;
        }

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
