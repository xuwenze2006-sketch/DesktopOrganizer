using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class BackupIndexTests
{
    [TestMethod]
    public void Check_MatchesAllKindsAndLeavesTheIndexAndUserDataUntouched()
    {
        using var fixture = new Fixture();
        fixture.Write("artifacts/backups/旧备份/program/DesktopOrganizer.dll", "app");
        fixture.Write("artifacts/verification/check/package-manifest.json", "{}");
        fixture.Write("artifacts/verification/check/DesktopOrganizer-local-abcdef0-win-x64.zip", "verified");
        fixture.Write("artifacts/verification/ignored/DesktopOrganizer-abcdef1-win-x64.zip", "no manifest");
        string data = fixture.Write("artifacts/backups/旧备份/userdata/layout.json", "private");
        using var locked = File.Open(data, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        JsonElement report = fixture.Check();

        Assert.IsTrue(report.GetProperty("Matches").GetBoolean(), report.GetRawText());
        Assert.AreEqual(3, report.GetProperty("IndexedCount").GetInt32());
        Assert.AreEqual(3, report.GetProperty("CurrentCount").GetInt32());
        foreach (string field in new[] { "Added", "Missing", "Changed", "Duplicates" })
            Assert.AreEqual(0, report.GetProperty(field).GetArrayLength());
    }

    [TestMethod]
    public void Check_ReportsChangesOfContentMetadataAndMembershipWithoutOpeningIndexedPaths()
    {
        using var fixture = new Fixture();
        fixture.Write("artifacts/backups/old/program/DesktopOrganizer.exe", "app");
        JsonElement report = fixture.Check("""
            $zip = $rows | Where-Object Kind -eq 'handoff'
            $zip.SHA256 = '0' * 64
            $zip.Bytes = 9
            ($rows | Where-Object Kind -eq 'backups').HasUserData = $true
            $stale = $zip.PSObject.Copy()
            $stale.HashFile = '../forbidden/<invalid>'
            $rows += $stale
            Set-Content -LiteralPath 'artifacts/handoff/one/DesktopOrganizer-0123456-win-x64.zip' -Value 'new'
            """);

        Assert.IsFalse(report.GetProperty("Matches").GetBoolean());
        Assert.AreEqual("artifacts/handoff/one/DesktopOrganizer-0123456-win-x64.zip", Single(report, "Added"));
        Assert.AreEqual("../forbidden/<invalid>", Single(report, "Missing"));
        JsonElement changes = report.GetProperty("Changed");
        Assert.AreEqual(2, changes.GetArrayLength());
        Assert.AreEqual("HasUserData", Single(changes[0], "Fields"));
        Assert.AreEqual(Fixture.Zip, changes[1].GetProperty("HashFile").GetString());
        CollectionAssert.AreEquivalent(new[] { "Bytes", "SHA256" },
            changes[1].GetProperty("Fields").EnumerateArray().Select(x => x.GetString()).ToArray());
    }

    [TestMethod]
    public void Check_DoesNotLetCaseVariantDuplicatesHideBehindAMatchingRow()
    {
        using var fixture = new Fixture();
        JsonElement report = fixture.Check("""
            $extra = $rows[0].PSObject.Copy()
            $extra.HashFile = $extra.HashFile.ToUpperInvariant()
            $rows += $extra
            $rows += $extra
            """);

        Assert.IsFalse(report.GetProperty("Matches").GetBoolean());
        Assert.AreEqual(3, report.GetProperty("IndexedCount").GetInt32());
        Assert.AreEqual(1, report.GetProperty("CurrentCount").GetInt32());
        Assert.AreEqual(Fixture.Zip.ToUpperInvariant(), Single(report, "Duplicates")!.ToUpperInvariant());
    }

    [TestMethod]
    [DataRow("$rows = @()", "empty")]
    [DataRow("$rows = $rows | Select-Object HashFile", "column")]
    [DataRow("$rows[0].HashFile = ' '", "HashFile")]
    public void Check_RejectsUnusableIndexes(string prepare, string error)
    {
        using var fixture = new Fixture();
        fixture.Check(prepare, error);
    }

    private static string? Single(JsonElement report, string property) =>
        report.GetProperty(property).EnumerateArray().Single().GetString();

    private sealed class Fixture : IDisposable
    {
        public const string Zip = "artifacts/handoff/one/DesktopOrganizer-abcdef0-win-x64.zip";
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("DesktopOrganizerBackupIndex-");

        public Fixture()
        {
            Write("scripts/get-backup-index.ps1",
                File.ReadAllText(Path.Combine(TestProjectFiles.Root, "scripts/get-backup-index.ps1")));
            Write(Zip, "zip");
        }

        public string Write(string relative, string contents)
        {
            string path = Path.Combine(_root.FullName, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, contents);
            return path;
        }

        public JsonElement Check(string prepare = "", string? expectedError = null)
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                WorkingDirectory = _root.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            // 测试进程可能继承 PowerShell 7 的模块目录。让 Windows PowerShell 发现自身的 Get-FileHash。
            start.Environment.Remove("PSModulePath");
            foreach (string option in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command" })
                start.ArgumentList.Add(option);
            start.ArgumentList.Add($$"""
                $ErrorActionPreference = 'Stop'
                [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
                $script = './scripts/get-backup-index.ps1'
                $index = './artifacts/backup-index.csv'
                $rows = @(& $script | Sort-Object HashFile -Descending)
                {{prepare}}
                $rows | Export-Csv -NoTypeInformation -LiteralPath $index -Encoding UTF8
                $before = (Get-FileHash -LiteralPath $index).Hash
                $stamp = (Get-Item -LiteralPath $index).LastWriteTimeUtc
                try { & $script -Check | ConvertTo-Json -Depth 5 }
                finally {
                    if ($before -ne (Get-FileHash -LiteralPath $index).Hash -or
                        $stamp -ne (Get-Item -LiteralPath $index).LastWriteTimeUtc) { throw 'Index modified' }
                }
                """);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Backup index check timed out.");
            }
            string error = errors.GetAwaiter().GetResult();
            if (expectedError != null)
            {
                Assert.AreNotEqual(0, process.ExitCode, error);
                StringAssert.Contains(error, expectedError);
                return default;
            }
            Assert.AreEqual(0, process.ExitCode, error);
            return JsonSerializer.Deserialize<JsonElement>(output.GetAwaiter().GetResult());
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
