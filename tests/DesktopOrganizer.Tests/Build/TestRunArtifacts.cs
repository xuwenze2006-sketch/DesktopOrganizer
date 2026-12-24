using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace DesktopOrganizer.Tests;

// One private, flat directory per test host. Never sweep old runs or follow links.
internal sealed class TestRunArtifacts
{
    private readonly DirectoryInfo _parent;
    private bool _passed;
    private bool _keep;

    internal TestRunArtifacts(string parent)
    {
        _parent = new DirectoryInfo(parent);
        CheckDirectory(_parent.Parent!);
        CheckDirectory(_parent);
        string name = Guid.NewGuid().ToString("N");
        Root = Path.Combine(_parent.FullName, name);
        if (Directory.Exists(Root)) throw new IOException($"Test directory already exists: {Root}");
        CheckDirectory(Directory.CreateDirectory(Root));
    }

    internal string Root { get; }

    internal void Record(UnitTestOutcome outcome)
    {
        if (outcome == UnitTestOutcome.Passed) _passed = true;
        else _keep = true;
    }

    internal bool TryClean()
    {
        if (!_passed || _keep) return false;
        try
        {
            CheckDirectory(_parent.Parent!);
            CheckDirectory(_parent);
            var run = new DirectoryInfo(Root);
            CheckDirectory(run);
            FileSystemInfo[] entries = run.GetFileSystemInfos();
            if (entries.Any(entry => entry is not FileInfo ||
                entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || !IsTemporaryFile(entry.Name)))
                return false;

            foreach (FileSystemInfo file in entries) file.Delete();
            run.Delete(recursive: false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Cannot clean test directory: {ex.Message}");
            return false;
        }
    }

    private static void CheckDirectory(DirectoryInfo directory)
    {
        directory.Refresh();
        if (directory.LinkTarget is not null ||
            (directory.Exists && directory.Attributes.HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException($"Unexpected link in test directory: {directory.FullName}");
    }

    private static bool IsTemporaryFile(string name) =>
        name is "library.json" or "alpha.gif" or "alpha.png" ||
        DateTime.TryParseExact(name, "'desktoporganizer-'yyyyMMdd'.log'",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _);
}
