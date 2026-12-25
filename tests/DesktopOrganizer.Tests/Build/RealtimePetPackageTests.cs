using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RealtimePetPackageTests
{
    private const string Source = "scripts/pet-animation/realtime";
    private const string Target = "scripts/pet-animation/RealtimePet.targets";
    private const string Output = "Assets/Pets/Realtime";

    private static string[] PageAndDependencies()
    {
        string page = TestProjectFiles.ReadSource(Source + "/desktop.html");
        var scripts = Regex.Matches(page, """<script\b[^>]*\bsrc\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase)
            .Select(match => match.Groups[1].Value).ToArray();
        CollectionAssert.Contains(scripts, "assets/partner.js");
        CollectionAssert.Contains(scripts, "desktop.js");
        return ["desktop.html", .. scripts, "assets/README.md", "vendor/LICENSE", "vendor/vrm-LICENSE.txt"];
    }

    [TestMethod]
    public void BuildOutput_ContainsOnlyDesktopPageDependenciesAndNotices()
    {
        string root = Path.Combine(AppContext.BaseDirectory, Output);
        string[] files = Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/')).ToArray();
        CollectionAssert.AreEquivalent(PageAndDependencies(), files);
        foreach (string name in files)
        {
            using var source = File.OpenRead(TestProjectFiles.SourcePath(Source + "/" + name));
            using var output = File.OpenRead(Path.Combine(root, name));
            Assert.IsTrue(output.Length > 0, name);
            CollectionAssert.AreEqual(SHA256.HashData(source), SHA256.HashData(output), name);
        }
    }

    [TestMethod]
    [DataRow("Clean", "")]
    [DataRow("Missing", "vrm-LICENSE.txt")]
    [DataRow("Changed", "partner.js")]
    [DataRow("Extra", "test-rig.cjs")]
    public void Publish_OnlyAcceptsCompleteUnchangedRuntimeFiles(string scenario, string failure)
    {
        // No app, SDK restore or real release path. Import the actual item declarations and
        // validation target into a tiny project which simulates the single-file copy step.
        var root = Directory.CreateTempSubdirectory("Pet package ");
        try
        {
            void Create(string name, string contents)
            {
                string path = Path.Combine(root.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, contents);
            }
            Create(Target, TestProjectFiles.ReadSource(Target));
            foreach (string name in PageAndDependencies()) Create(Source + "/" + name, name);
            Create(Source + "/vendor/private-debug.js", "development only");
            Create(Source + "/silver/source/test-rig.cjs", "development only");
            Create("Check.proj", """
                <Project>
                  <PropertyGroup>
                    <PublishDir>isolated stage</PublishDir>
                  </PropertyGroup>
                  <Import Project="scripts\pet-animation\RealtimePet.targets" />
                  <Target Name="Publish">
                    <ItemGroup>
                      <External Include="@(Content)" Condition="'%(Content.ExcludeFromSingleFile)' == 'true' and '%(Content.CopyToPublishDirectory)' != 'Never'" />
                    </ItemGroup>
                    <Copy SourceFiles="@(External)" DestinationFiles="@(External->'$(PublishDir)\%(Link)')" />
                    <Delete Condition="'$(Scenario)' == 'Missing'" Files="$(PublishDir)\Assets\Pets\Realtime\vendor\vrm-LICENSE.txt" />
                    <WriteLinesToFile Condition="'$(Scenario)' == 'Changed'" File="$(PublishDir)\Assets\Pets\Realtime\assets\partner.js" Lines="stale model" Overwrite="true" />
                    <Copy Condition="'$(Scenario)' == 'Extra'" SourceFiles="scripts\pet-animation\realtime\silver\source\test-rig.cjs" DestinationFolder="$(PublishDir)\Assets\Pets\Realtime\silver\source" />
                  </Target>
                </Project>
                """);

            var start = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = TestProjectFiles.Root, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                ArgumentList = { "msbuild", Path.Combine(root.FullName, "Check.proj"), "-t:Publish", "-p:Scenario=" + scenario, "-nologo" }
            };
            using var process = Process.Start(start)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                Assert.Fail("Realtime pet package validation timed out.");
            }
            string log = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            Assert.AreEqual(failure.Length == 0, process.ExitCode == 0, log);
            if (failure.Length != 0) StringAssert.Contains(log, failure);
            Assert.IsFalse(File.Exists(Path.Combine(root.FullName, "isolated stage", Output, "vendor/private-debug.js")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
