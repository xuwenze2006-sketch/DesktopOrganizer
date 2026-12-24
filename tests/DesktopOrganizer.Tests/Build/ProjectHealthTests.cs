using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ProjectHealthTests
{
    [TestMethod]
    public void Report_CountsLogicalBytesAndChecksCurrentLocalLinksWithoutFollowingJunctions()
    {
        using var fixture = new Fixture();
        fixture.Write("src/样本.cs", "a\nb\nc");
        fixture.Write("src/short.cs", "x");
        fixture.Write("tests/generated.cs", "a\nb\nc");
        fixture.Write("docs/history/old.md", "[gone](old.cs)");
        fixture.Write("docs/说明 书.md", "[source](../src/样本.cs#top) [bad](gone.cs)");
        fixture.Write("README.md", """
            [guide](docs/说明%20书.md) [site](https://example.org) [heading](#test)
            [outside](../outside.txt) [link](src/junction/no.txt)
            `[inline](ignored.md)`
            ```
            [sample](missing.cs)
            ```
            """);
        fixture.Write("other/extra.cs", "a\nb\nc");
        fixture.Write("artifacts/backups/old/userdata/layout.json", "private");

        JsonElement report = fixture.Run(junction: true);

        var area = report.GetProperty("Areas").EnumerateArray().Single(item => Text(item, "Path") == "src");
        Assert.AreEqual(2, area.GetProperty("Files").GetInt32());
        Assert.AreEqual(6, area.GetProperty("Bytes").GetInt32());
        Assert.AreEqual("src/样本.cs", Text(report.GetProperty("LargeSources").EnumerateArray().Single(), "Path"));
        Assert.AreEqual(3, report.GetProperty("LinksChecked").GetInt32());
        Assert.AreEqual("gone.cs", Text(report.GetProperty("BrokenLinks").EnumerateArray().Single(), "Target"));
        CollectionAssert.AreEquivalent(new[] { "Link", "User data", "Outside project" },
            report.GetProperty("Skipped").EnumerateArray().Select(entry => Text(entry, "Reason")).ToArray());
    }

    [TestMethod]
    [DataRow(0, 0, 5)]
    [DataRow(12, 1, 2)]
    [DataRow(64, 2, 0)]
    public void Report_HashesOnlyMatchingSizesWithinBudgetAndLeavesFilesUntouched(int budget, int groups, int deferred)
    {
        using var fixture = new Fixture();
        fixture.Write("artifacts/publish/first.bin", "abcd");
        fixture.Write("artifacts/verification/copy.bin", "abcd");
        fixture.Write("artifacts/build/different.bin", "dcba");
        fixture.Write("artifacts/handoff/short.bin", "xy");
        fixture.Write("artifacts/short.zip", "xy");
        fixture.Write("artifacts/publish/unique.bin", "alone");
        fixture.Write("artifacts/backups/kept.bin", "abcd");
        fixture.Write("release/kept.bin", "abcd");
        var before = fixture.Inventory();

        JsonElement report = fixture.Run(budget);

        Assert.AreEqual(0, report.GetProperty("Skipped").GetArrayLength(), report.GetRawText());
        var areas = report.GetProperty("ArtifactAreas").EnumerateArray().ToArray();
        Assert.AreEqual(7, areas.Sum(item => item.GetProperty("Files").GetInt32()));
        Assert.AreEqual(25, areas.Sum(item => item.GetProperty("Bytes").GetInt32()));
        Assert.AreEqual(2, areas.Single(item => Text(item, "Path") == "artifacts/.").GetProperty("Bytes").GetInt32());
        var matches = report.GetProperty("DuplicateArtifacts");
        Assert.AreEqual(groups, matches.GetArrayLength());
        Assert.AreEqual(deferred, report.GetProperty("DeferredHashFiles").GetInt32());
        if (groups > 0)
        {
            Assert.AreEqual("88D4266FD4E6338D13B845FCF289579D209C897823B9217DA3E161936F031589", Text(matches[0], "SHA256"));
            CollectionAssert.AreEqual(new[] { "artifacts/publish/first.bin", "artifacts/verification/copy.bin" },
                matches[0].GetProperty("Paths").EnumerateArray().Select(path => path.GetString()).ToArray());
        }
        CollectionAssert.AreEqual(before, fixture.Inventory());
    }

    [TestMethod]
    public void Report_SkipsBusyArtifactAndStillComparesOtherCopies()
    {
        using var fixture = new Fixture();
        fixture.Write("artifacts/publish/a.bin", "same");
        fixture.Write("artifacts/publish/b.bin", "same");
        fixture.Write("artifacts/publish/busy.bin", "same");
        using var busy = fixture.Lock("artifacts/publish/busy.bin");

        JsonElement report = fixture.Run(12);

        Assert.AreEqual(1, report.GetProperty("Skipped").GetArrayLength(), report.GetRawText());
        Assert.AreEqual("artifacts/publish/busy.bin", Text(report.GetProperty("Skipped")[0], "Path"));
        var copies = report.GetProperty("DuplicateArtifacts").EnumerateArray().Single();
        Assert.AreEqual(2, copies.GetProperty("Paths").GetArrayLength());
        Assert.AreEqual(4, copies.GetProperty("BytesEach").GetInt32());
    }

    [TestMethod]
    public void Report_FindsMovedSourceAndMalformedTableButIgnoresHistoricalExamples()
    {
        using var fixture = new Fixture();
        fixture.Write("src/Focus/Clock.cs", "code");
        fixture.Write("docs/SOURCE_LAYOUT.md", """
            | File | Role |
            |---|---|
            | `src/Focus/Clock.cs` | timer |
            | `src/App/Clock.cs` | old | extra |

            ```
            `src/Example.cs`
            ```
            """);
        fixture.Write("docs/history/plan.md", "`src/App/Clock.cs`");

        JsonElement issues = fixture.Run().GetProperty("GuideIssues");

        Assert.AreEqual(2, issues.GetArrayLength());
        var missing = issues.EnumerateArray().Single(item => Text(item, "Problem") == "Missing file");
        Assert.AreEqual("src/App/Clock.cs", Text(missing, "Reference"));
        Assert.IsTrue(issues.EnumerateArray().Any(item => Text(item, "Problem") == "Table width"));
    }

    [TestMethod]
    public void Report_SeparatesBuildBinariesFromEvidenceAndReconcilesVerificationTotals()
    {
        using var fixture = new Fixture();
        const string task = "artifacts/verification/验证 A";
        const string project = task + "/source";
        const string obj = project + "/obj/Release/net10.0-windows/win-x64";
        const string bin = project + "/bin/Release/net10.0-windows/win-x64";
        fixture.Write(project + "/Sample.csproj", "p");
        fixture.Write(project + "/obj/project.assets.json", "{}");
        fixture.Write(project + "/obj/Sample.csproj.nuget.dgspec.json", "{}");
        fixture.Write(obj + "/Sample.csproj.FileListAbsolute.txt", "list");
        fixture.Write(obj + "/App.dll", "ab");
        fixture.Write(obj + "/R2R/App.r2r.dll", "abc");
        fixture.Write(bin + "/App.dll", "abcd");
        fixture.Write(bin + "/App.deps.json", "{}");
        fixture.Write(bin + "/notes.txt", "keep");
        fixture.Write(project + "/bin/Debug/net10.0-windows/App.dll", "keep");
        fixture.Write(project + "/bin/Debug/net10.0-windows/App.deps.json", "{}");
        fixture.Write(bin + "/publish/App.exe", "keep");
        fixture.Write(project + "/release/App.exe", "keep");
        fixture.Write("artifacts/verification/report.txt", "abc");
        fixture.Write("artifacts/verification/other/log.txt", "abcde");
        fixture.Write(task + "/userdata/layout.json", "private");
        fixture.Write("artifacts/backups/other/log.txt", "private");
        var before = fixture.Inventory();

        JsonElement report = fixture.Run();

        var tasks = report.GetProperty("VerificationTasks").EnumerateArray().ToArray();
        CollectionAssert.AreEqual(new[] { task, "artifacts/verification/other", "artifacts/verification/." },
            tasks.Select(row => Text(row, "Path")).ToArray());
        Assert.AreEqual(13, tasks[0].GetProperty("Files").GetInt32());
        Assert.AreEqual(9, tasks[0].GetProperty("BuildBytes").GetInt32());
        Assert.AreEqual(29, tasks[0].GetProperty("OtherBytes").GetInt32());
        CollectionAssert.AreEqual(new[] { bin, obj },
            tasks[0].GetProperty("BuildFolders").EnumerateArray().Select(value => value.GetString()).ToArray());
        var area = report.GetProperty("ArtifactAreas").EnumerateArray().Single(row => Text(row, "Path") == "artifacts/verification");
        Assert.AreEqual(46, area.GetProperty("Bytes").GetInt32());
        Assert.AreEqual(46, tasks.Sum(row => row.GetProperty("Bytes").GetInt32()));
        CollectionAssert.AreEqual(before, fixture.Inventory());
    }

    [TestMethod]
    public void Report_UnrelatedOrMismatchedMarkersDoNotPromoteHistoricalBinaries()
    {
        using var fixture = new Fixture();
        const string project = "artifacts/verification/incomplete";
        fixture.Write(project + "/Sample.csproj", "p");
        fixture.Write(project + "/obj/project.assets.json", "{}");
        fixture.Write(project + "/obj/Other.csproj.nuget.dgspec.json", "{}");
        fixture.Write(project + "/obj/Release/net10.0/Sample.csproj.FileListAbsolute.txt", "list");
        fixture.Write(project + "/obj/Release/net10.0/App.dll", "abc");
        fixture.Write(project + "/bin/Release/net10.0/App.dll", "abc");
        fixture.Write(project + "/bin/Release/net10.0/App.deps.json", "{}");
        fixture.Write(project + "/nested/obj/Sample.csproj.nuget.dgspec.json", "{}");

        JsonElement task = fixture.Run().GetProperty("VerificationTasks").EnumerateArray().Single();

        Assert.AreEqual(0, task.GetProperty("BuildBytes").GetInt32());
        Assert.AreEqual(0, task.GetProperty("BuildFolders").GetArrayLength());
        Assert.AreEqual(task.GetProperty("Bytes").GetInt32(), task.GetProperty("OtherBytes").GetInt32());
    }

    private static string Text(JsonElement item, string field) => item.GetProperty(field).GetString()!;

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("DesktopOrganizerHealth-");

        public Fixture()
        {
            Write("DesktopOrganizer.slnx", "");
            Write("scripts/get-project-health.ps1",
                File.ReadAllText(Path.Combine(TestProjectFiles.Root, "scripts/get-project-health.ps1")));
        }

        public void Write(string relative, string text)
        {
            string path = Path.Combine(_root.FullName, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        public FileStream Lock(string relative) =>
            File.Open(Path.Combine(_root.FullName, relative), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        public string[] Inventory() => Directory.EnumerateFiles(_root.FullName, "*", SearchOption.AllDirectories)
            .Order().Select(path => $"{path}:{File.GetLastWriteTimeUtc(path).Ticks}:{File.ReadAllText(path)}").ToArray();

        public JsonElement Run(int budget = 0, bool junction = false)
        {
            var start = new ProcessStartInfo("powershell.exe")
            {
                WorkingDirectory = _root.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (string option in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command" })
                start.ArgumentList.Add(option);
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
                if ($env:HEALTH_LINK -eq 'yes') {
                    New-Item -ItemType Junction -Path 'src/junction' -Target (Resolve-Path 'other').Path | Out-Null
                }
                & './scripts/get-project-health.ps1' -Json -MinimumLines 3 -MinimumDuplicateBytes 1 -MaxHashBytes $env:HEALTH_BUDGET
                """);
            start.Environment["HEALTH_LINK"] = junction ? "yes" : "no";
            start.Environment["HEALTH_BUDGET"] = budget.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Project health report timed out.");
            }
            Assert.AreEqual(0, process.ExitCode, stderr.GetAwaiter().GetResult());
            return JsonSerializer.Deserialize<JsonElement>(stdout.GetAwaiter().GetResult());
        }

        public void Dispose()
        {
            string link = Path.Combine(_root.FullName, "src", "junction");
            if (Directory.Exists(link)) Directory.Delete(link);
            _root.Delete(recursive: true);
        }
    }
}
