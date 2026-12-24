using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Diagnostics;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class CommandWrapperExitCodeTests
{
    [TestMethod]
    [DataRow("ci-local.cmd", true, 0)]
    [DataRow("ci-local.cmd", true, 7)]
    [DataRow("run-tests.cmd", true, 0)]
    [DataRow("run-tests.cmd", true, 7)]
    [DataRow("ci-local.cmd", false, 0)]
    [DataRow("ci-local.cmd", false, 7)]
    [DataRow("run-tests.cmd", false, 0)]
    [DataRow("run-tests.cmd", false, 7)]
    public void Wrapper_PropagatesCiExitCode(string wrapperName, bool usePwsh, int expectedExitCode)
    {
        string systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        string windowsPowerShellDirectory = Path.Combine(systemDirectory, "WindowsPowerShell", "v1.0");
        string? pwshDirectory = usePwsh ? FindPwshDirectory() : null;
        if (usePwsh && pwshDirectory is null)
            Assert.Inconclusive("PowerShell 7 is not available on PATH; its wrapper branch cannot run.");

        string root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", "command-wrapper-" + Guid.NewGuid().ToString("N"));
        string scriptsDirectory = Path.Combine(root, "scripts");
        Directory.CreateDirectory(scriptsDirectory);
        try
        {
            string wrapper = Path.Combine(scriptsDirectory, wrapperName);
            File.Copy(Path.Combine(TestProjectFiles.Root, "scripts", wrapperName), wrapper);
            // Only replace CI's expensive build/test/publish work; execute the real CMD wrapper.
            File.WriteAllText(Path.Combine(scriptsDirectory, "ci.ps1"),
                "[CmdletBinding()]param([switch]$LocalTests)\n" +
                "Write-Output ('LOCAL:' + $LocalTests.IsPresent)\n" +
                "Write-Output ('SHELL:' + $PSVersionTable.PSEdition)\n" +
                $"exit {expectedExitCode}\n");

            var start = new ProcessStartInfo(Path.Combine(systemDirectory, "cmd.exe"))
            {
                Arguments = "/d /c \"\"" + wrapper + "\"\"",
                WorkingDirectory = root,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            // A restricted child PATH selects each real shell without changing machine settings.
            string fallbackPath = systemDirectory + Path.PathSeparator + windowsPowerShellDirectory;
            start.Environment["PATH"] = usePwsh
                ? pwshDirectory + Path.PathSeparator + fallbackPath
                : fallbackPath;
            start.Environment["PATHEXT"] = ".COM;.EXE;.BAT;.CMD";
            start.Environment.Remove("ERRORLEVEL");

            using var process = Process.Start(start)!;
            process.StandardInput.Close(); // PAUSE must not wait for interactive input on failure.
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                Assert.Fail($"{wrapperName} did not exit after the isolated CI stub completed.");
            }

            string output = stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult();
            StringAssert.Contains(output, usePwsh ? "SHELL:Core" : "SHELL:Desktop",
                "The intended shell branch must execute the isolated CI stub.\n" + output);
            StringAssert.Contains(output, "LOCAL:" + (wrapperName == "run-tests.cmd"), output);
            Assert.AreEqual(expectedExitCode, process.ExitCode,
                $"{wrapperName} must preserve CI's exit code.\n{output}");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    internal static string? FindPwshDirectory()
    {
        foreach (string directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string candidate = directory.Trim().Trim('"');
            if (candidate.Length > 0 && File.Exists(Path.Combine(candidate, "pwsh.exe")))
                return candidate;
        }
        return null;
    }
}
