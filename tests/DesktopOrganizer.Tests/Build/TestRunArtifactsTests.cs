using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class TestRunArtifactsTests
{
    [TestMethod]
    public void PassingRun_RemovesOnlyItsOwnTemporaryFiles()
    {
        using var fixture = new Fixture();
        var other = new TestRunArtifacts(fixture.Parent);
        string sibling = Path.Combine(other.Root, "library.json");
        File.WriteAllText(sibling, "keep");
        foreach (string file in new[] { "alpha.gif", "alpha.png", "desktoporganizer-20260101.log" })
            File.WriteAllText(Path.Combine(fixture.Run.Root, file), "test");

        fixture.Run.Record(UnitTestOutcome.Passed);
        Assert.IsTrue(fixture.Run.TryClean());
        Assert.IsFalse(Directory.Exists(fixture.Run.Root));
        Assert.AreEqual("keep", File.ReadAllText(sibling));
    }

    [TestMethod]
    public void MissingOrEarlierFailedOutcome_PreservesEvidenceEvenAfterAPass()
    {
        using var fixture = new Fixture();
        Assert.IsFalse(fixture.Run.TryClean());
        fixture.Run.Record(UnitTestOutcome.Failed);
        fixture.Run.Record(UnitTestOutcome.Passed);
        Assert.IsFalse(fixture.Run.TryClean());
        Assert.IsTrue(File.Exists(fixture.Index));
    }

    [TestMethod]
    [DataRow("desktoporganizer-notes.log", false)]
    [DataRow("desktoporganizer-20260101.log", true)]
    [DataRow("backup.json", false)]
    public void UnexpectedEntry_PreservesEntireRun(string name, bool directory)
    {
        using var fixture = new Fixture();
        string path = Path.Combine(fixture.Run.Root, name);
        if (directory) Directory.CreateDirectory(path);
        else File.WriteAllText(path, "keep");
        fixture.Run.Record(UnitTestOutcome.Passed);
        Assert.IsFalse(fixture.Run.TryClean());
        Assert.IsTrue(Path.Exists(path));
        Assert.IsTrue(File.Exists(fixture.Index));
    }

    private sealed class Fixture : IDisposable
    {
        public string Parent { get; } = Directory.CreateTempSubdirectory("OrganizerRun-").FullName;
        public TestRunArtifacts Run { get; }
        public string Index => Path.Combine(Run.Root, "library.json");

        public Fixture()
        {
            Run = new TestRunArtifacts(Parent);
            File.WriteAllText(Index, "{}");
        }

        public void Dispose() => Directory.Delete(Parent, recursive: true);
    }
}
