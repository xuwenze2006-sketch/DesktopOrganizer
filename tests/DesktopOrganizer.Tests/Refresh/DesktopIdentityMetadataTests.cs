using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopIdentityMetadataTests
{
    private static readonly DateTime Created = new(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
    private static readonly DateTime Written = new(2025, 4, 5, 6, 7, 8, DateTimeKind.Utc);

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExistingPath_CapturesTypeAndBothTimestamps(bool directory)
    {
        using var fixture = new Fixture();
        string path = fixture.Item;
        if (directory)
        {
            Directory.CreateDirectory(path);
            Directory.SetCreationTimeUtc(path, Created);
            Directory.SetLastWriteTimeUtc(path, Written);
        }
        else
        {
            File.WriteAllText(path, "metadata");
            File.SetCreationTimeUtc(path, Created);
            File.SetLastWriteTimeUtc(path, Written);
        }

        (DesktopItemIdentityInfo identity, bool? knownDirectory) = Capture(path);

        Assert.AreEqual(directory, knownDirectory);
        Assert.AreEqual(directory, identity.IsDirectory);
        Assert.AreEqual(File.GetCreationTimeUtc(path).Ticks, identity.CreationTimeUtcTicks);
        Assert.AreEqual(File.GetLastWriteTimeUtc(path).Ticks, identity.LastWriteTimeUtcTicks);
        Assert.AreEqual(Path.GetFullPath(path), identity.LastKnownPath);
        Assert.AreEqual(DesktopItemKind.FileSystem, identity.Kind);
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("missing-parent")]
    [DataRow("deleted-file")]
    [DataRow("deleted-directory")]
    public void MissingMetadata_KeepsTypeUnknownAndTimestampsEmpty(string scenario)
    {
        using var fixture = new Fixture();
        string path = scenario == "missing-parent" ? Path.Combine(fixture.Item, "nested") : fixture.Item;
        if (scenario == "deleted-file")
        {
            File.WriteAllText(path, "deleted");
            File.Delete(path);
        }
        if (scenario == "deleted-directory")
        {
            Directory.CreateDirectory(path);
            Directory.Delete(path);
        }

        (DesktopItemIdentityInfo identity, bool? knownDirectory) = Capture(path);

        Assert.IsNull(knownDirectory, "缺失属性不能因 -1 包含 Directory 位而变成已知目录。");
        Assert.IsFalse(identity.IsDirectory);
        Assert.IsNull(identity.CreationTimeUtcTicks);
        Assert.IsNull(identity.LastWriteTimeUtcTicks);
        Assert.IsNull(identity.FileId);
        Assert.AreEqual(Path.GetFullPath(path), identity.LastKnownPath);
    }

    [TestMethod]
    public void RepeatedCapture_RefreshesMetadataAfterTimeAndKindChanges()
    {
        using var fixture = new Fixture();
        File.WriteAllText(fixture.Item, "first");
        File.SetLastWriteTimeUtc(fixture.Item, Written);
        var first = Capture(fixture.Item);
        File.SetLastWriteTimeUtc(fixture.Item, Written.AddDays(1));
        var second = Capture(fixture.Item);
        Assert.AreNotEqual(first.Identity.LastWriteTimeUtcTicks, second.Identity.LastWriteTimeUtcTicks);
        Assert.AreEqual(File.GetLastWriteTimeUtc(fixture.Item).Ticks, second.Identity.LastWriteTimeUtcTicks);

        File.Delete(fixture.Item);
        Directory.CreateDirectory(fixture.Item);
        var directory = Capture(fixture.Item);
        Assert.AreEqual(true, directory.KnownDirectory);
        Assert.IsTrue(directory.Identity.IsDirectory);
        Directory.Delete(fixture.Item);
        File.WriteAllText(fixture.Item, "replacement");
        var replacement = Capture(fixture.Item);
        Assert.AreEqual(false, replacement.KnownDirectory);
        Assert.IsFalse(replacement.Identity.IsDirectory);
    }

    [TestMethod]
    public void RuntimeMetadataCache_RetainsSampleUntilExplicitRefresh()
    {
        using var fixture = new Fixture();
        File.WriteAllText(fixture.Item, "cached");
        File.SetCreationTimeUtc(fixture.Item, Created);
        File.SetLastWriteTimeUtc(fixture.Item, Written);
        var info = new FileInfo(fixture.Item);
        info.Refresh();
        FileAttributes attributes = info.Attributes;
        DateTime created = info.CreationTimeUtc;
        DateTime written = info.LastWriteTimeUtc;
        File.Delete(fixture.Item);

        Assert.AreEqual(attributes, info.Attributes);
        Assert.AreEqual(created, info.CreationTimeUtc);
        Assert.AreEqual(written, info.LastWriteTimeUtc);
        info.Refresh();
        Assert.AreEqual((FileAttributes)(-1), info.Attributes,
            "当前 Windows 运行库对缺失路径返回 -1，调用方须显式保持未知类型。");
    }

    [TestMethod]
    public void Read_UsesOneScanForIdentityCategoryAndTypeWithoutMutatingPreviousResult()
    {
        using var fixture = new Fixture();
        string directory = Path.GetDirectoryName(fixture.Item)!;
        string path = Path.Combine(directory, "Report.txt");
        var resolver = new DesktopPathResolver(_ => directory);
        File.WriteAllText(path, "document");
        DesktopScanSnapshot before = DesktopScanSnapshot.Read(resolver, CancellationToken.None);

        File.Delete(path);
        Directory.CreateDirectory(path);
        DesktopScanSnapshot after = DesktopScanSnapshot.Read(resolver, CancellationToken.None);

        Assert.AreEqual(before.Paths.Revision, after.Paths.Revision);
        Assert.IsTrue(before.PhysicalScanComplete && after.PhysicalScanComplete);
        Assert.IsFalse(before.KnownFileSystemTypes[path]);
        Assert.IsFalse(before.Identities["Report.txt"].IsDirectory);
        Assert.AreEqual("documents", before.Categories["Report.txt"].Key);
        Assert.IsTrue(after.KnownFileSystemTypes[path]);
        Assert.IsTrue(after.Identities["Report.txt"].IsDirectory);
        Assert.AreEqual("folders", after.Categories["Report.txt"].Key);
        Assert.IsTrue(after.ReliableCategoryNames.Contains("report.TXT"));
        Assert.IsFalse(after.MatchesContent(before.Items, before.Categories, before.ReliableCategoryNames, before.Identities));
    }

    [TestMethod]
    public void Read_AlreadyCanceledSkipsPathQueries()
    {
        using var source = new CancellationTokenSource();
        source.Cancel();
        var resolver = new DesktopPathResolver(_ => throw new InvalidOperationException("不应探测路径。"));

        var error = Assert.ThrowsExactly<OperationCanceledException>(() => DesktopScanSnapshot.Read(resolver, source.Token));

        Assert.AreEqual(source.Token, error.CancellationToken);
        Assert.AreEqual(0L, resolver.Current.Revision);
    }

    private static (DesktopItemIdentityInfo Identity, bool? KnownDirectory) Capture(string path)
    {
        var identity = DesktopItemIdentityReader.ReadFile(path, out FileAttributes? attributes);
        return (identity, attributes?.HasFlag(FileAttributes.Directory));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public string Item => Path.Combine(_root, "item");
        public Fixture() => Directory.CreateDirectory(_root);
        public void Dispose() => Directory.Delete(_root, recursive: true);
    }
}
