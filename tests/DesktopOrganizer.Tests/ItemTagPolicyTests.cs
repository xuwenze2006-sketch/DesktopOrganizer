using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ItemTagPolicyTests
{
    [TestMethod]
    public void ParseEditorText_SupportsDelimitersAndPreservesInternalSpaces()
    {
        List<string> tags = ItemTagPolicy.ParseEditorText(
            " 重要，Project Alpha;资料\n重要\t稍后 ");

        CollectionAssert.AreEquivalent(
            new[] { "重要", "Project Alpha", "资料", "稍后" },
            tags);
        CollectionAssert.AreEqual(
            tags.OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase).ToArray(),
            tags);
    }

    [TestMethod]
    public void Normalize_DeduplicatesCaseInsensitivelyAndFormatsForEditor()
    {
        List<string> tags = ItemTagPolicy.Normalize([" Beta ", "alpha", "ALPHA", ""]);

        CollectionAssert.AreEqual(new[] { "alpha", "Beta" }, tags);
        Assert.AreEqual("alpha，Beta", ItemTagPolicy.FormatEditorText(tags));
    }

    [TestMethod]
    public void SetTags_EquivalentInputIsNoChangeAndEmptyInputRemovesEntry()
    {
        var itemTags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Report.txt"] = ["Alpha", "Beta"]
        };

        Assert.IsFalse(ItemTagPolicy.SetTags(itemTags, "REPORT.TXT", ["beta", "alpha"]));
        Assert.IsTrue(ItemTagPolicy.SetTags(itemTags, "report.txt", Array.Empty<string>()));
        Assert.AreEqual(0, itemTags.Count);
    }

    [TestMethod]
    public void AddTag_MergesWithManualTagsWithoutDuplicates()
    {
        var itemTags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["item.txt"] = ["手工"]
        };

        Assert.IsTrue(ItemTagPolicy.AddTag(itemTags, "ITEM.TXT", "规则"));
        Assert.IsFalse(ItemTagPolicy.AddTag(itemTags, "item.txt", "规则"));
        CollectionAssert.AreEquivalent(
            new[] { "手工", "规则" },
            itemTags["item.txt"]);
    }

    [TestMethod]
    public void AddTags_MergesMultipleValuesAndIgnoresExistingCaseVariants()
    {
        var itemTags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["item.txt"] = ["Alpha"]
        };

        Assert.IsTrue(ItemTagPolicy.AddTags(
            itemTags,
            "ITEM.TXT",
            ["Beta", "ALPHA", " Gamma "]));
        Assert.IsFalse(ItemTagPolicy.AddTags(
            itemTags,
            "item.txt",
            ["beta", "gamma"]));
        var empty = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        Assert.IsFalse(ItemTagPolicy.AddTags(empty, "new.txt", Array.Empty<string>()));
        Assert.AreEqual(0, empty.Count);
        CollectionAssert.AreEqual(
            new[] { "Alpha", "Beta", "Gamma" },
            itemTags["item.txt"]);
    }

    [TestMethod]
    public void RemoveTags_RemovesMatchesAndDropsEmptyDictionaryEntry()
    {
        var itemTags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["item.txt"] = ["Alpha", "Beta"]
        };

        Assert.IsTrue(ItemTagPolicy.RemoveTags(
            itemTags,
            "ITEM.TXT",
            ["alpha", "missing"]));
        CollectionAssert.AreEqual(new[] { "Beta" }, itemTags["item.txt"]);
        Assert.IsFalse(ItemTagPolicy.RemoveTags(itemTags, "item.txt", ["missing"]));
        Assert.IsFalse(ItemTagPolicy.RemoveTags(itemTags, "item.txt", Array.Empty<string>()));
        Assert.IsTrue(ItemTagPolicy.RemoveTags(itemTags, "item.txt", ["BETA"]));
        Assert.IsFalse(itemTags.ContainsKey("item.txt"));
    }

    [TestMethod]
    public void NormalizeDictionary_DropsBlankEntriesAndReturnsIndependentLists()
    {
        var source = new Dictionary<string, List<string>>
        {
            ["item.txt"] = [" Beta ", "alpha", "ALPHA"],
            ["empty.txt"] = [" "],
            [" "] = ["ignored"]
        };

        Dictionary<string, List<string>> normalized = ItemTagPolicy.NormalizeDictionary(source);
        source["item.txt"][0] = "changed";

        Assert.AreEqual(1, normalized.Count);
        CollectionAssert.AreEqual(new[] { "alpha", "Beta" }, normalized["item.txt"]);
    }

    [TestMethod]
    public void TagEdits_CaseInsensitiveDictionary_PreservesOriginalKeySpelling()
    {
        var tags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["Report.txt"] = ["Alpha"]
        };

        Assert.IsTrue(ItemTagPolicy.SetTags(tags, "REPORT.TXT", ["Beta"]));
        Assert.IsTrue(ItemTagPolicy.AddTags(tags, "report.txt", ["Gamma"]));
        Assert.IsTrue(ItemTagPolicy.RemoveTags(tags, "REPORT.txt", ["BETA"]));
        CollectionAssert.AreEqual(new[] { "Report.txt" }, tags.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "Gamma" }, tags["Report.txt"]);
        Assert.IsTrue(ItemTagPolicy.RemoveTags(tags, "REPORT.TXT", ["Gamma"]));
        Assert.AreEqual(0, tags.Count);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void TagEdits_OtherComparers_KeepFirstOrdinalIgnoreCaseMatch(bool useTurkishComparer)
    {
        StringComparer comparer = useTurkishComparer
            ? StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("tr-TR"), true)
            : StringComparer.Ordinal;
        var tags = new Dictionary<string, List<string>>(comparer)
        {
            ["FILE.TXT"] = ["First"],
            ["file.txt"] = ["Second"]
        };

        // Even an exact match on the second key must retain the policy's existing
        // first ordinal-ignore-case match when the dictionary uses another comparer.
        Assert.IsTrue(ItemTagPolicy.SetTags(tags, "file.txt", ["Changed"]));
        Assert.IsTrue(ItemTagPolicy.AddTags(tags, "file.txt", ["Extra"]));
        Assert.IsTrue(ItemTagPolicy.RemoveTags(tags, "file.txt", ["Changed"]));
        CollectionAssert.AreEqual(new[] { "FILE.TXT", "file.txt" }, tags.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "Extra" }, tags["FILE.TXT"]);
        CollectionAssert.AreEqual(new[] { "Second" }, tags["file.txt"]);
    }
}
