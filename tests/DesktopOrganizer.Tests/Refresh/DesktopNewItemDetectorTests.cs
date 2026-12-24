using System.Collections;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopNewItemDetectorTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    [DataRow(false, true)]
    public void FindNewItemNames_KnownItemsDoNotRescanCurrentSnapshot(
        bool hasFileIds, bool addNewItem)
    {
        var current = new Dictionary<string, DesktopItemIdentityInfo>(StringComparer.OrdinalIgnoreCase);
        var next = new Dictionary<string, DesktopItemIdentityInfo>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < 512; index++)
        {
            string name = $"Item{index:D4}.txt";
            string? fileId = hasFileIds ? $"volume:{index}" : null;
            current.Add(name, Physical(@"C:\Desktop\" + name, fileId, index));
            next.Add(name.ToUpperInvariant(), Physical(@"c:\desktop\" + name, fileId, index));
        }
        if (addNewItem)
        {
            next.Add("new.txt", Physical(@"C:\Desktop\new.txt", "volume:new", 1000));
        }
        var countedCurrent = new CountingDictionary(current);

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(countedCurrent, next);

        CollectionAssert.AreEquivalent(addNewItem ? new[] { "new.txt" } : Array.Empty<string>(),
            result.ToArray());
        TestContext.WriteLine($"512 known items, FileIds={hasFileIds}, new item={addNewItem}: " +
            $"{countedCurrent.IdentityVisits} old identities enumerated.");
        Assert.IsLessThanOrEqualTo(1024, countedCurrent.IdentityVisits,
            "已知项目不应逐项重新遍历旧快照；单个新增项目仍可使用完整身份回退。");
    }

    [TestMethod]
    public void FindNewItemNames_KnownIdentityWithoutLayoutPosition_IsNotNew()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["overflow.txt"] = Physical(@"C:\Desktop\overflow.txt", "volume:file", 10)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["overflow.txt"] = Physical(@"C:\Desktop\overflow.txt", "volume:file", 10)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.AreEqual(0, result.Count);
    }

    [TestMethod]
    public void FindNewItemNames_PreviouslyUnknownIdentity_IsNew()
    {
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["new.txt"] = Physical(@"C:\Desktop\new.txt", "volume:new", 20)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(
            new Dictionary<string, DesktopItemIdentityInfo>(),
            next);

        CollectionAssert.AreEquivalent(new[] { "new.txt" }, result.ToArray());
    }

    [TestMethod]
    public void FindNewItemNames_RenamedStableIdentity_IsNotNew()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["old.txt"] = Physical(@"C:\Desktop\old.txt", "volume:same", 30)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["renamed.txt"] = Physical(@"C:\Desktop\renamed.txt", "volume:same", 30)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.AreEqual(0, result.Count);
    }

    [TestMethod]
    public void FindNewItemNames_SameNameReplacementWithDifferentIdentity_IsNew()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["same.txt"] = Physical(@"C:\Desktop\same.txt", "volume:old", 40)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["same.txt"] = Physical(@"C:\Desktop\same.txt", "volume:new", 50)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        CollectionAssert.AreEquivalent(new[] { "same.txt" }, result.ToArray());
    }

    [TestMethod]
    public void FindNewItemNames_MissingFileIdFallsBackToSamePath()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["unknown.txt"] = Physical(@"C:\Desktop\unknown.txt", null, null)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["unknown.txt"] = Physical(@"C:\Desktop\unknown.txt", null, null)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.AreEqual(0, result.Count);
    }

    [TestMethod]
    [DataRow(10L, 20L, true)]
    [DataRow(null, 20L, false)]
    [DataRow(10L, null, false)]
    public void FindNewItemNames_SameFileIdPreservesCreationTimeRules(
        long? currentTicks, long? nextTicks, bool expectedNew)
    {
        var current = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["same.txt"] = Physical(@"C:\Desktop\same.txt", "volume:same", currentTicks)
        };
        var next = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["same.txt"] = Physical(@"C:\Desktop\same.txt", "VOLUME:SAME", nextTicks)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.AreEqual(expectedNew, result.Contains("same.txt"));
    }

    [TestMethod]
    public void FindNewItemNames_SameNameMismatchStillMatchesIdentityUnderAnotherName()
    {
        var current = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["old.txt"] = Physical(@"C:\Desktop\old.txt", "volume:moved", 10),
            ["target.txt"] = Physical(@"C:\Desktop\target.txt", "volume:replaced", 20)
        };
        var next = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["target.txt"] = Physical(@"C:\Desktop\target.txt", "volume:moved", 10)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.IsEmpty(result);
    }

    [TestMethod]
    public void FindNewItemNames_CaseSensitiveDictionaryPreservesCaseInsensitivePathFallback()
    {
        var current = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["known.txt"] = Physical(@"C:\Desktop\known.txt", null, null)
        };
        var next = new Dictionary<string, DesktopItemIdentityInfo>
        {
            ["KNOWN.TXT"] = Physical(@"c:\desktop\KNOWN.TXT", null, null)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(current, next);

        Assert.IsEmpty(result);
    }

    [TestMethod]
    public void FindNewItemNames_ConfirmedRenameTargetIsNotNewWithoutStableIdentity()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["old.txt"] = Physical(@"C:\Desktop\old.txt", null, null)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["renamed.txt"] = Physical(@"C:\Desktop\renamed.txt", null, null)
        };

        HashSet<string> unconfirmed = DesktopNewItemDetector.FindNewItemNames(current, next);
        HashSet<string> confirmed = DesktopNewItemDetector.FindNewItemNames(
            current,
            next,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["OLD.TXT"] = "RENAMED.TXT"
            });

        CollectionAssert.AreEquivalent(new[] { "renamed.txt" }, unconfirmed.ToArray());
        Assert.IsEmpty(confirmed);
    }

    [TestMethod]
    public void FindNewItemNames_ConfirmedRenameWithReusedSourceNameMarksOnlySourceAsNew()
    {
        Dictionary<string, DesktopItemIdentityInfo> current = new()
        {
            ["old.txt"] = Physical(@"C:\Desktop\old.txt", null, null)
        };
        Dictionary<string, DesktopItemIdentityInfo> next = new()
        {
            ["old.txt"] = Physical(@"C:\Desktop\old.txt", null, null),
            ["renamed.txt"] = Physical(@"C:\Desktop\renamed.txt", null, null)
        };

        HashSet<string> result = DesktopNewItemDetector.FindNewItemNames(
            current,
            next,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["old.txt"] = "renamed.txt"
            });

        CollectionAssert.AreEquivalent(new[] { "old.txt" }, result.ToArray());
    }

    private sealed class CountingDictionary(IReadOnlyDictionary<string, DesktopItemIdentityInfo> items)
        : IReadOnlyDictionary<string, DesktopItemIdentityInfo>
    {
        public int IdentityVisits { get; private set; }
        public int Count => items.Count;
        public DesktopItemIdentityInfo this[string key] => items[key];
        public IEnumerable<string> Keys => this.Select(pair => pair.Key);
        public IEnumerable<DesktopItemIdentityInfo> Values => this.Select(pair => pair.Value);
        public bool ContainsKey(string key) => items.ContainsKey(key);
        public bool TryGetValue(string key, out DesktopItemIdentityInfo value) =>
            items.TryGetValue(key, out value!);

        public IEnumerator<KeyValuePair<string, DesktopItemIdentityInfo>> GetEnumerator()
        {
            foreach (var pair in items)
            {
                IdentityVisits++;
                yield return pair;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private static DesktopItemIdentityInfo Physical(
        string path,
        string? fileId,
        long? creationTimeUtcTicks) => new()
    {
        Kind = DesktopItemKind.FileSystem,
        LastKnownPath = path,
        FileId = fileId,
        CreationTimeUtcTicks = creationTimeUtcTicks,
        IsDirectory = false
    };
}
