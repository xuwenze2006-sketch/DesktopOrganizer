using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalServiceTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Read_EnumeratedMetadataOnlyNeedsPathQueriesForUnverifiedItems(bool vanished)
    {
        string root = CreateTestDirectory();
        try
        {
            string file = Path.Combine(root, "sample.txt");
            File.WriteAllText(file, "");
            int lookups = 0;
            int identities = 0;
            var service = new FolderPortalService(ReadExpectedIdentity, Directory.Exists, null,
                path => { lookups++; return File.GetAttributes(path); },
                path => { lookups++; return File.GetLastWriteTimeUtc(path); },
                (string path, out string id) =>
                {
                    identities++;
                    id = "sample";
                    if (vanished) File.Delete(path);
                    return !vanished;
                });
            var result = service.Read(CreatePortal(root, "root-id"));
            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.HasCount(vanished ? 0 : 1, result.Entries);
            Assert.AreEqual(1, identities);
            Assert.AreEqual(vanished ? 1 : 0, lookups);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Read_FiveHundredLocalEntries_PreservesMetadataAndIdentity()
    {
        string root = CreateTestDirectory();
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root, "child")).FullName;
            string hidden = Path.Combine(root, "hidden.txt");
            File.WriteAllText(hidden, "sample");
            File.SetAttributes(hidden, FileAttributes.Hidden);
            File.SetLastWriteTimeUtc(hidden, DateTime.UnixEpoch.AddDays(123));
            for (int index = 2; index < FolderPortalService.MaximumEntryCount; index++)
                File.WriteAllText(Path.Combine(root, $"item-{index}.txt"), "");

            Assert.IsTrue(FileOperationIdentityGuard.TryCapture(root, out string identity));
            var portal = CreatePortal(root, identity);
            var service = new FolderPortalService();
            var result = service.Read(portal);
            Assert.IsTrue(result.Success, result.ErrorMessage);
            var samples = new List<double>();
            for (int attempt = 0; attempt < 5; attempt++)
            {
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                result = service.Read(portal);
                samples.Add(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                Assert.IsTrue(result.Success, result.ErrorMessage);
                Assert.IsFalse(result.IsTruncated);
                Assert.HasCount(FolderPortalService.MaximumEntryCount, result.Entries);
                Assert.IsTrue(result.Entries.All(e => !string.IsNullOrWhiteSpace(e.Identity)));
            }
            Console.WriteLine($"Portal 500 median ms: {samples.Order().ElementAt(2):F2}, samples: {string.Join(", ", samples)}");
            Assert.AreEqual(folder, result.Entries[0].FullPath);
            Assert.IsTrue(result.Entries[0].CanNavigate);
            var row = result.Entries.Single(e => e.FullPath == hidden);
            Assert.AreEqual(File.GetLastWriteTimeUtc(hidden), row.LastWriteTimeUtc);
            Assert.IsTrue(service.IsCurrentEntry(portal, row));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    [DataRow("missing")]
    [DataRow("parent-link")]
    [DataRow("file-link")]
    [DataRow("unverified")]
    public void EntryCommand_RefusesUnreadableOrRedirectedTarget(string change)
    {
        var portal = CreatePortal(@"C:\Root", "root-id");
        portal.CurrentRelativePath = "inside";
        bool afterRead = false;
        int targetLookups = 0;
        var service = new FolderPortalService(ReadExpectedIdentity, _ => true,
            path => [Path.Combine(path, "note.txt")],
            path =>
            {
                if (path.EndsWith("inside", StringComparison.Ordinal))
                    return afterRead && change == "parent-link"
                        ? FileAttributes.Directory | FileAttributes.ReparsePoint : FileAttributes.Directory;
                if (afterRead && change == "missing") throw new FileNotFoundException();
                return afterRead && change == "file-link" ? FileAttributes.ReparsePoint : FileAttributes.Normal;
            },
            _ => DateTime.UnixEpoch,
            (string _, out string identity) =>
            {
                targetLookups++;
                identity = "entry-id";
                return change != "unverified";
            });
        var entry = service.Read(portal).Entries.Single();
        afterRead = true;
        Assert.IsFalse(service.IsCurrentEntry(portal, entry));
        Assert.AreEqual(1, targetLookups);
    }

    [TestMethod]
    public void Read_ItemDisappearsDuringEnumeration_PreservesSurvivingEntries()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-vanishing-entry");
        string vanished = Path.Combine(root, "vanished.txt");
        string survivor = Path.Combine(root, "survivor.txt");
        var service = new FolderPortalService(ReadExpectedIdentity, _ => true,
            _ => new[] { vanished, survivor },
            path => path == vanished ? throw new FileNotFoundException() :
                path == root ? FileAttributes.Directory : FileAttributes.Normal,
            _ => DateTime.UnixEpoch);

        PortalReadResult result = service.Read(CreatePortal(root, "root-id"));
        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.HasCount(1, result.Entries);
        Assert.AreEqual(survivor, result.Entries[0].FullPath);
    }

    [TestMethod]
    public void Read_ItemPermissionFailure_StillRejectsPartialSnapshot()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-denied-entry");
        var service = new FolderPortalService(ReadExpectedIdentity, _ => true,
            _ => new[] { Path.Combine(root, "denied.txt") },
            path => path == root ? FileAttributes.Directory : throw new UnauthorizedAccessException(),
            _ => DateTime.UnixEpoch);
        Assert.IsFalse(service.Read(CreatePortal(root, "root-id")).Success);
    }

    [TestMethod]
    public void Read_CurrentDirectoryDisappears_DoesNotReportSuccessfulEmptySnapshot()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-disappearing-root");
        bool directoryExists = true;
        var service = new FolderPortalService(ReadExpectedIdentity, _ => directoryExists,
            _ =>
            {
                directoryExists = false;
                return new[] { Path.Combine(root, "cached-entry.txt") };
            },
            path => path == root ? FileAttributes.Directory : throw new DirectoryNotFoundException(),
            _ => DateTime.UnixEpoch);
        Assert.IsFalse(service.Read(CreatePortal(root, "root-id")).Success);
    }

    [TestMethod]
    public void LayoutPolicy_NormalizesSafelyAndRemovesDuplicateRoots()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-layout-root");
        List<FolderPortalInfo> normalized = FolderPortalLayoutPolicy.Normalize(
        [
            new FolderPortalInfo
            {
                Id = "same",
                Name = "  资料  ",
                RootPath = root,
                RootIdentity = " root-id ",
                CurrentRelativePath = Path.Combine("child", "..", "outside"),
                X = double.NaN,
                Width = 20,
                Height = 5000
            },
            new FolderPortalInfo
            {
                Id = "other",
                RootPath = root + Path.DirectorySeparatorChar,
                RootIdentity = "root-id"
            },
            new FolderPortalInfo
            {
                RootPath = "relative-root",
                RootIdentity = "relative-id"
            }
        ]);

        Assert.AreEqual(1, normalized.Count);
        FolderPortalInfo portal = normalized[0];
        Assert.AreEqual("资料", portal.Name);
        Assert.AreEqual("root-id", portal.RootIdentity);
        Assert.AreEqual(string.Empty, portal.CurrentRelativePath);
        Assert.AreEqual(40, portal.X);
        Assert.AreEqual(300, portal.Width);
        Assert.AreEqual(680, portal.Height);
    }

    [TestMethod]
    public void LayoutPolicy_RejectedDuplicateIdentityDoesNotReserveAnotherRoot()
    {
        string firstRoot = Path.Combine(Path.GetTempPath(), "portal-first-root");
        string secondRoot = Path.Combine(Path.GetTempPath(), "portal-second-root");
        var first = CreatePortal(firstRoot, "first-identity");
        var duplicate = CreatePortal(secondRoot, "first-identity");
        var valid = CreatePortal(secondRoot, "second-identity");

        List<FolderPortalInfo> normalized = FolderPortalLayoutPolicy.Normalize([first, duplicate, valid]);

        CollectionAssert.AreEqual(new[] { first, valid }, normalized);
        Assert.HasCount(2, FolderPortalLayoutPolicy.Normalize(normalized), "重复规范化不能再丢失有效入口。");
    }

    [TestMethod]
    public void TryResolveRelativePath_RejectsRootedAndParentTraversalPaths()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-root");

        Assert.IsFalse(FolderPortalService.TryResolveRelativePath(
            "relative-root",
            "child",
            out _,
            out _,
            out _));
        Assert.IsFalse(FolderPortalService.TryResolveRelativePath(
            root,
            Path.Combine(Path.GetPathRoot(root)!, "outside"),
            out _,
            out _,
            out _));
        Assert.IsFalse(FolderPortalService.TryResolveRelativePath(
            root,
            Path.Combine("child", "..", "outside"),
            out _,
            out _,
            out _));
    }

    [TestMethod]
    [DataRow(" Child", @"C:\Root\ Child")]
    [DataRow(@"Parent\ Child", @"C:\Root\Parent\ Child")]
    [DataRow(@" Child\ Nested", @"C:\Root\ Child\ Nested")]
    public void LayoutPolicy_RoundTripPreservesSpacesInRelativeDirectoryNames(string relativePath, string expectedPath)
    {
        FolderPortalInfo portal = CreatePortal(@"C:\Root", "root-id");
        portal.CurrentRelativePath = relativePath;
        var restored = JsonSerializer.Deserialize<FolderPortalInfo>(JsonSerializer.Serialize(portal))!;

        FolderPortalInfo normalized = FolderPortalLayoutPolicy.Normalize([restored]).Single();

        Assert.AreEqual(relativePath, normalized.CurrentRelativePath);
        Assert.IsTrue(FolderPortalService.TryResolveRelativePath(normalized.RootPath, normalized.CurrentRelativePath,
            out string resolved, out string normalizedRelative, out string error), error);
        Assert.AreEqual(expectedPath, resolved);
        Assert.AreEqual(relativePath, normalizedRelative);
    }

    [TestMethod]
    [DataRow(@"Child\ ..\outside")]
    [DataRow(@"Child\.. \outside")]
    [DataRow(@" .\Child")]
    [DataRow(@"Parent\ \Child")]
    public void TryResolveRelativePath_RejectsWhitespacePaddedTraversalOrBlankSegments(string relativePath)
    {
        Assert.IsFalse(FolderPortalService.TryResolveRelativePath(@"C:\Root", relativePath,
            out _, out _, out _));
    }

    [TestMethod]
    public void IsPathWithinRoot_RejectsSimilarPrefixOutsideRoot()
    {
        string parent = Path.Combine(Path.GetTempPath(), "portal");
        string child = Path.Combine(parent, "child");
        string similarPrefix = parent + "-other";

        Assert.IsTrue(FolderPortalService.IsPathWithinRoot(parent, parent));
        Assert.IsTrue(FolderPortalService.IsPathWithinRoot(parent, child));
        Assert.IsFalse(FolderPortalService.IsPathWithinRoot(parent, similarPrefix));
    }

    [TestMethod]
    public void Read_EnumeratesOnlyTopDirectory()
    {
        string root = CreateTestDirectory();
        try
        {
            string directFile = Path.Combine(root, "direct.txt");
            string childDirectory = Path.Combine(root, "child");
            string nestedFile = Path.Combine(childDirectory, "nested.txt");
            File.WriteAllText(directFile, "direct");
            Directory.CreateDirectory(childDirectory);
            File.WriteAllText(nestedFile, "nested");

            FolderPortalService service = CreateServiceWithIdentity("root-id");
            PortalReadResult result = service.Read(CreatePortal(root, "root-id"));

            Assert.IsTrue(result.Success, result.ErrorMessage);
            CollectionAssert.AreEquivalent(
                new[] { "direct.txt", "child" },
                result.Entries.Select(entry => entry.Name).ToArray());
            Assert.IsFalse(result.Entries.Any(entry => entry.FullPath.Equals(
                nestedFile,
                StringComparison.OrdinalIgnoreCase)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void Read_StopsAfterDetectingFiveHundredAndFirstEntry()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-limit-root");
        int yielded = 0;
        IEnumerable<string> Enumerate(string _)
        {
            for (int index = 0; index < 800; index++)
            {
                yielded++;
                yield return Path.Combine(root, $"item-{index:0000}.txt");
            }
        }

        var service = new FolderPortalService(
            ReadExpectedIdentity,
            _ => true,
            Enumerate,
            _ => FileAttributes.Normal,
            _ => DateTime.UnixEpoch);

        PortalReadResult result = service.Read(CreatePortal(root, "root-id"));

        Assert.IsTrue(result.Success, result.ErrorMessage);
        Assert.AreEqual(FolderPortalService.MaximumEntryCount, result.Entries.Count);
        Assert.IsTrue(result.IsTruncated);
        Assert.AreEqual(FolderPortalService.MaximumEntryCount + 1, yielded);
    }

    [TestMethod]
    public void Read_ReparseDirectoryIsVisibleButCannotNavigate()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-reparse-root");
        string link = Path.Combine(root, "linked-folder");
        int enumerationCalls = 0;
        var service = new FolderPortalService(
            ReadExpectedIdentity,
            path => path.Equals(root, StringComparison.OrdinalIgnoreCase) ||
                    path.Equals(link, StringComparison.OrdinalIgnoreCase),
            path =>
            {
                enumerationCalls++;
                return path.Equals(root, StringComparison.OrdinalIgnoreCase)
                    ? new[] { link }
                    : Array.Empty<string>();
            },
            path => path.Equals(link, StringComparison.OrdinalIgnoreCase)
                ? FileAttributes.Directory | FileAttributes.ReparsePoint
                : FileAttributes.Directory,
            _ => DateTime.UnixEpoch);

        PortalReadResult rootResult = service.Read(CreatePortal(root, "root-id"));
        PortalDirectoryEntry entry = rootResult.Entries.Single();

        Assert.IsTrue(rootResult.Success, rootResult.ErrorMessage);
        Assert.IsTrue(entry.IsDirectory);
        Assert.IsTrue(entry.IsReparsePoint);
        Assert.IsFalse(entry.CanNavigate);

        FolderPortalInfo nestedPortal = CreatePortal(root, "root-id");
        nestedPortal.CurrentRelativePath = "linked-folder";
        PortalReadResult nestedResult = service.Read(nestedPortal);

        Assert.IsFalse(nestedResult.Success);
        StringAssert.Contains(nestedResult.ErrorMessage, "重解析点");
        Assert.AreEqual(1, enumerationCalls, "拒绝重解析点时不应枚举链接目标。");
    }

    [TestMethod]
    public void Read_ChangedRootIdentityDoesNotInvokeEnumerator()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-identity-root");
        int enumerationCalls = 0;
        var service = new FolderPortalService(
            (string _, out string identity) =>
            {
                identity = "replacement-id";
                return true;
            },
            _ => true,
            _ =>
            {
                enumerationCalls++;
                return Array.Empty<string>();
            },
            _ => FileAttributes.Directory,
            _ => DateTime.UnixEpoch);

        PortalReadResult result = service.Read(CreatePortal(root, "original-id"));

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.ErrorMessage, "身份已改变");
        Assert.AreEqual(0, enumerationCalls);
    }

    [TestMethod]
    public void Read_RootIdentityChangedDuringValidationDoesNotInvokeEnumerator()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-race-root");
        int identityReads = 0;
        int enumerationCalls = 0;
        var service = new FolderPortalService(
            (string _, out string identity) =>
            {
                identity = ++identityReads == 1 ? "root-id" : "replacement-id";
                return true;
            },
            _ => true,
            _ =>
            {
                enumerationCalls++;
                return Array.Empty<string>();
            },
            _ => FileAttributes.Directory,
            _ => DateTime.UnixEpoch);

        PortalReadResult result = service.Read(CreatePortal(root, "root-id"));

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.ErrorMessage, "读取前已改变");
        Assert.AreEqual(2, identityReads);
        Assert.AreEqual(0, enumerationCalls);
    }

    [TestMethod]
    public void Read_EnumeratorReturningNonDirectChildFailsClosed()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-boundary-root");
        string nested = Path.Combine(root, "child", "nested.txt");
        var service = new FolderPortalService(
            ReadExpectedIdentity,
            _ => true,
            _ => new[] { nested },
            _ => FileAttributes.Normal,
            _ => DateTime.UnixEpoch);

        PortalReadResult result = service.Read(CreatePortal(root, "root-id"));

        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, result.Entries.Count);
        StringAssert.Contains(result.ErrorMessage, "指定目录之外");
    }

    [TestMethod]
    public void Read_CanceledRequestNeverInvokesEnumerator()
    {
        string root = Path.Combine(Path.GetTempPath(), "portal-canceled-root");
        int enumerationCalls = 0;
        var service = new FolderPortalService(
            ReadExpectedIdentity,
            _ => true,
            _ =>
            {
                enumerationCalls++;
                return Array.Empty<string>();
            },
            _ => FileAttributes.Directory,
            _ => DateTime.UnixEpoch);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsExactly<OperationCanceledException>(() =>
            service.Read(CreatePortal(root, "root-id"), cancellation.Token));
        Assert.AreEqual(0, enumerationCalls);
    }

    [TestMethod]
    [DataRow("root")]
    [DataRow("child")]
    [DataRow("identity")]
    [DataRow("empty")]
    [DataRow("attributes")]
    [DataRow("timestamp")]
    [DataRow("error")]
    public void Read_CancellationBetweenFileSystemCallsStopsBeforeNextCall(string stage)
    {
        using var cancellation = new CancellationTokenSource();
        int identityReads = 0;
        var callsAfterCancel = new List<string>();
        void Step(string name)
        {
            if (cancellation.IsCancellationRequested) callsAfterCancel.Add(name);
            if (stage == name) cancellation.Cancel();
        }

        IEnumerable<string> Entries(string path)
        {
            Step("empty");
            if (stage == "empty") yield break;
            yield return Path.Combine(path, "item.txt");
            Step("next");
        }

        var portal = CreatePortal(@"C:\Root", "root-id");
        portal.CurrentRelativePath = @"Child\Nested";
        var service = new FolderPortalService(
            (string _, out string identity) =>
            {
                Step(++identityReads == 2 ? "identity" : "initial");
                identity = "root-id";
                return true;
            },
            path => { Step(path == portal.RootPath ? "root" : "directory"); return true; },
            Entries,
            path =>
            {
                if (!path.EndsWith(".txt", StringComparison.Ordinal))
                {
                    Step("child");
                    return FileAttributes.Directory;
                }
                Step("attributes");
                if (stage == "error")
                {
                    cancellation.Cancel();
                    throw new IOException("read interrupted");
                }
                return FileAttributes.Normal;
            },
            _ => { Step("timestamp"); return DateTime.UnixEpoch; });

        var error = Assert.ThrowsExactly<OperationCanceledException>(() => service.Read(portal, cancellation.Token));
        Assert.AreEqual(cancellation.Token, error.CancellationToken);
        Assert.IsEmpty(callsAfterCancel, "取消后仍在读取文件系统。");
    }

    private static FolderPortalService CreateServiceWithIdentity(string expectedIdentity) => new(
        (string _, out string identity) =>
        {
            identity = expectedIdentity;
            return true;
        },
        Directory.Exists,
        path => Directory.EnumerateFileSystemEntries(
            path,
            "*",
            SearchOption.TopDirectoryOnly),
        File.GetAttributes,
        File.GetLastWriteTimeUtc);

    private static FolderPortalInfo CreatePortal(string rootPath, string rootIdentity) => new()
    {
        RootPath = rootPath,
        RootIdentity = rootIdentity
    };

    private static bool ReadExpectedIdentity(string _, out string identity)
    {
        identity = "root-id";
        return true;
    }

    private static string CreateTestDirectory()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "DesktopOrganizer.Tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
