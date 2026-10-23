namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchFilterTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero);

    [TestMethod]
    [DataRow(null, null, "todo", "a.txt,c.png")]
    [DataRow("DOCS", null, null, "a.txt,b.txt")]
    [DataRow(null, "SECOND", null, "a.txt,c.png")]
    [DataRow("docs", "second", "ToDo", "a.txt")]
    [DataRow(null, null, "todo later", "b.txt")]
    [DataRow(null, null, "tod", "")]
    [DataRow("", null, null, "unknown")]
    [DataRow(null, "missing", null, "")]
    public void Filters_UseExactKeysAndCompleteTagsAcrossAllGroupMemberships(string? type, string? group, string? tag, string expected)
    {
        DesktopSearchIndex index = CreateIndex();
        var page = index.SearchPage(new DesktopSearchRequest(null, DesktopSmartView.All, Now,
            Filters: new(type, group, tag)));
        Assert.AreEqual(expected, string.Join(',', page.Items.Select(item => item.DisplayName)));
        Assert.AreEqual(page.Items.Count, page.TotalMatches);
    }

    [TestMethod]
    public void Filters_IntersectTextAndView_WithoutChangingExistingRanking()
    {
        DesktopSearchIndex index = CreateIndex();
        var request = new DesktopSearchRequest("todo", DesktopSmartView.PendingConfirmation, Now, Filters: new(Tag: "todo"));
        CollectionAssert.AreEqual(new[] { "a.txt" }, index.SearchPage(request).Items.Select(item => item.DisplayName).ToArray());
        Assert.AreEqual(0, index.SearchPage(request with { Text = "todo later" }).TotalMatches);
        Assert.AreEqual(0, index.SearchPage(request with { View = DesktopSmartView.Unclassified }).TotalMatches);
    }

    [TestMethod]
    public void Options_AreCompleteCountedImmutableAndDistinguishSameNameGroups()
    {
        DesktopSearchIndex index = CreateIndex();
        DesktopSearchFilterOptions options = index.GetFilterOptions();
        Assert.AreSame(options, index.GetFilterOptions());
        Assert.AreEqual(2, options.Types.Single(option => option.Value == "docs").Count);
        Assert.AreEqual(1, options.Types.Single(option => option.Value == "").Count);
        Assert.AreEqual(2, options.Tags.Single(option => option.Value.Equals("todo", StringComparison.OrdinalIgnoreCase)).Count);
        Assert.AreEqual(1, options.Tags.Single(option => option.Value == "todo later").Count);
        Assert.AreEqual(2, options.Groups.Single(option => option.Value == "second").Count);
        Assert.AreNotEqual(options.Groups[0].Name, options.Groups[1].Name);
        Assert.ThrowsExactly<NotSupportedException>(() => ((IList<DesktopSearchFilterOption>)options.Tags)[0] = new("wrong", "wrong", 9));
    }

    [TestMethod]
    public void SameNameSuffixes_DoNotCollideWithExistingLiteralGroupNames()
    {
        var index = DesktopSearchIndex.Build(new Dictionary<string, string> { ["a"] = "a", ["b"] = "b", ["c"] = "c" },
            new Dictionary<string, DesktopCategoryDefinition>(),
            [new GroupInfo { Id = "a", Name = "学习", ItemNames = ["a"] },
             new GroupInfo { Id = "b", Name = "学习", ItemNames = ["b"] },
             new GroupInfo { Id = "c", Name = "学习（分组 1）", ItemNames = ["c"] }],
            new Dictionary<string, DesktopSearchItemMetadata>());
        Assert.AreEqual(3, index.GetFilterOptions().Groups.Select(option => option.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [TestMethod]
    public void Filtering_PreservesRelativeRankingAcrossDifferentMatchWeights()
    {
        string[] names = ["needle", "needle-prefix", "a-needle", "tag-match", "excluded"];
        var index = DesktopSearchIndex.Build(names.ToDictionary(name => name, name => name),
            new Dictionary<string, DesktopCategoryDefinition>(), [],
            new Dictionary<string, DesktopSearchItemMetadata>
            {
                ["needle"] = new(["keep"]), ["needle-prefix"] = new(["keep"]),
                ["a-needle"] = new(["keep"]), ["tag-match"] = new(["keep", "needle"]), ["excluded"] = new(["needle"])
            });
        var page = index.SearchPage(new DesktopSearchRequest("needle", DesktopSmartView.All, Now, Filters: new(Tag: "keep")));
        CollectionAssert.AreEqual(new[] { "needle", "needle-prefix", "a-needle", "tag-match" }, page.Items.Select(item => item.DisplayName).ToArray());
    }

    [TestMethod]
    public void FilteredPaging_CountsAllMatchesAndOptionsBeyondFirstBatch()
    {
        var items = Enumerable.Range(0, 130).ToDictionary(i => $"item-{i:D3}", i => i.ToString());
        var metadata = items.Keys.ToDictionary(name => name, name => new DesktopSearchItemMetadata(
            int.Parse(name[5..]) < 73 ? ["chosen"] : ["last"]));
        var index = DesktopSearchIndex.Build(items, new Dictionary<string, DesktopCategoryDefinition>(), [], metadata);
        var request = new DesktopSearchRequest("item", DesktopSmartView.All, Now, Filters: new(Tag: "chosen"));
        var first = index.SearchPage(request);
        Assert.AreEqual(73, first.TotalMatches);
        Assert.HasCount(50, first.Items);
        Assert.IsTrue(first.HasMore);
        var all = index.SearchPage(request with { Limit = 100 });
        Assert.HasCount(73, all.Items);
        Assert.IsFalse(all.HasMore);
        Assert.AreEqual("item-072", all.Items[^1].DisplayName);
        Assert.AreEqual(57, index.GetFilterOptions().Tags.Single(option => option.Value == "last").Count);
    }

    private static DesktopSearchIndex CreateIndex() => DesktopSearchIndex.Build(
        new Dictionary<string, string> { ["a.txt"] = "a", ["b.txt"] = "b", ["c.png"] = "c", ["unknown"] = "d" },
        new Dictionary<string, DesktopCategoryDefinition>
        {
            ["a.txt"] = new("docs", "文档", 1), ["b.txt"] = new("docs", "文档", 1), ["c.png"] = new("images", "图片", 2)
        },
        [new GroupInfo { Id = "first", Name = "相同组名", ItemNames = ["a.txt"] },
         new GroupInfo { Id = "second", Name = "相同组名", ItemNames = ["a.txt", "a.txt", "c.png"] }],
        new Dictionary<string, DesktopSearchItemMetadata>
        {
            ["a.txt"] = new(["todo", "TODO"], IsPendingConfirmation: true),
            ["b.txt"] = new(["todo later"], IsPendingConfirmation: true),
            ["c.png"] = new(["ToDo"])
        });
}
