using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopDirectoryScannerTests
{
    private static DesktopPathSnapshot Paths(string user = @"C:\User", string common = @"C:\Public") =>
        new(new(user, user, true, null), new(common, common, true, null), 1);

    [TestMethod]
    public void SameDirectory_EnumeratesOnceAndIgnoresDesktopIni()
    {
        int reads = 0;
        var scan = DesktopDirectoryScanner.Scan(Paths(common: @"C:\USER"), CancellationToken.None,
            directory =>
            {
                reads++;
                return [Path.Combine(directory, "Desktop.INI"), Path.Combine(directory, "  Note.txt")];
            });

        Assert.IsTrue(scan.Complete);
        Assert.AreEqual(1, reads);
        Assert.AreEqual(@"C:\User\  Note.txt", scan.Items.Single().Value);
    }

    [TestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void InterruptedDirectory_RejectsBothHalvesAndStopsReading(bool user, bool denied)
    {
        var paths = Paths();
        int reads = 0;
        IEnumerable<string> Enumerate(string directory)
        {
            reads++;
            yield return Path.Combine(directory, $"{reads}.txt");
            if (user != (directory == paths.UserDesktop.Path)) yield break;
            if (denied) throw new UnauthorizedAccessException();
            throw new IOException();
        }

        var scan = DesktopDirectoryScanner.Scan(paths, CancellationToken.None, Enumerate);
        Assert.IsFalse(scan.Complete);
        Assert.IsEmpty(scan.Items);
        Assert.AreEqual(user ? 2 : 1, reads);
    }

    [TestMethod]
    [DataRow("first")]
    [DataRow("last")]
    [DataRow("error")]
    public void Cancellation_TakesPrecedenceOverEmptyOrFailedEnumeration(string stage)
    {
        using var cancellation = new CancellationTokenSource();
        int reads = 0;
        IEnumerable<string> Enumerate(string directory)
        {
            reads++;
            if (reads == 1 && stage == "last") yield break;
            cancellation.Cancel();
            if (stage == "error") throw new IOException();
        }

        var error = Assert.ThrowsExactly<OperationCanceledException>(() =>
            DesktopDirectoryScanner.Scan(Paths(), cancellation.Token, Enumerate));
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
        Assert.AreEqual(stage == "last" ? 2 : 1, reads);
    }
}
