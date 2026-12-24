namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchPageTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 23, 0, 0, 0, TimeSpan.Zero);

    [TestMethod]
    [DataRow(1, 0, "needle")]
    [DataRow(50, 0, "needle")]
    [DataRow(173, 0, "needle NEEDLE")]
    [DataRow(int.MaxValue, 0, "needle extra")]
    [DataRow(50, 1, "needle")]
    [DataRow(50, 2, "needle")]
    [DataRow(50, 3, "needle")]
    [DataRow(50, 4, "needle")]
    public void Page_MatchesFullReferenceRankingAndCount(int limit, int viewValue, string query)
    {
        DesktopSmartView view = (DesktopSmartView)viewValue;
        var items = new Dictionary<string, string>();
        var categories = new Dictionary<string, DesktopCategoryDefinition>();
        var metadata = new Dictionary<string, DesktopSearchItemMetadata>();
        var groups = new List<GroupInfo>();
        var expected = new List<(string Name, int Score)>();
        // Reverse source order and interleave all field weights; better matches occur after the heap fills.
        for (int i = 599; i >= 0; i--)
        {
            int kind = i % 12;
            string name = kind switch { 0 => $"needle-{i:D5}", 1 => $"a-{i:D5}-needle", _ => $"b-{i:D5}" };
            int score = new[] { 300, 200, 160, 150, 140, 130, 120, 110, 100, 90, 80, 0 }[kind];
            items[name] = @"C:\Desktop\" + name;
            string? tag = kind switch { 2 => "needle", 3 => "needle-tag", 4 => "a-needle-tag", _ => null };
            metadata[name] = new DesktopSearchItemMetadata(tag == null ? ["extra"] : [tag, "extra"],
                i % 2 == 0 ? Now.AddDays(-1) : Now.AddDays(-30),
                i % 5 == 0 ? Now : null, i % 3 == 0);
            bool grouped = kind is >= 5 and <= 7;
            if (grouped) groups.Add(new GroupInfo { Id = $"g{i}", ItemNames = [name],
                Name = kind switch { 5 => "needle", 6 => "needle-group", _ => "a-needle-group" } });
            if (kind is >= 8 and <= 10) categories[name] = new DesktopCategoryDefinition("type",
                kind switch { 8 => "needle", 9 => "needle-type", _ => "a-needle-type" }, 0);
            bool matchesView = view switch
            {
                DesktopSmartView.Unclassified => !grouped,
                DesktopSmartView.RecentlyAdded => i % 2 == 0,
                DesktopSmartView.PendingConfirmation => i % 3 == 0,
                DesktopSmartView.RecentlyMoved => i % 5 == 0,
                _ => true
            };
            if (score > 0 && matchesView) expected.Add((name, score));
        }
        var index = DesktopSearchIndex.Build(items, categories, groups, metadata);
        var request = new DesktopSearchRequest(query, view, Now, limit);
        DesktopSearchPage page = index.SearchPage(request);
        string[] reference = expected.OrderByDescending(item => item.Score)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.Ordinal).Take(limit).Select(item => item.Name).ToArray();
        Assert.AreEqual(expected.Count, page.TotalMatches);
        CollectionAssert.AreEqual(reference, page.Items.Select(item => item.DisplayName).ToArray());
        Assert.AreEqual(reference.Length < expected.Count, page.HasMore);
        CollectionAssert.AreEqual(reference, index.Search(request).Select(item => item.DisplayName).ToArray());
    }

    [TestMethod]
    [DataRow(null, 50, 73)]
    [DataRow(" ", int.MaxValue, 73)]
    [DataRow("missing", 50, 0)]
    [DataRow("item missing", 50, 0)]
    [DataRow("item", 0, 0)]
    [DataRow("item", -1, 0)]
    public void Page_HandlesBlankUnmatchedAndNonpositiveLimits(string? query, int limit, int expectedTotal)
    {
        var items = Enumerable.Range(0, 73).ToDictionary(i => $"item-{i:D3}", i => i.ToString());
        var index = DesktopSearchIndex.Build(items, new Dictionary<string, DesktopCategoryDefinition>(), [],
            new Dictionary<string, DesktopSearchItemMetadata>());
        DesktopSearchPage page = index.SearchPage(new DesktopSearchRequest(query, DesktopSmartView.All, Now, limit));
        Assert.AreEqual(expectedTotal, page.TotalMatches);
        Assert.AreEqual(Math.Min(Math.Max(0, limit), expectedTotal), page.Items.Count);
        Assert.AreEqual(page.Items.Count < expectedTotal, page.HasMore);
    }

    [TestMethod]
    public void Page_ReturnedTagsDoNotMutateIndexOrLaterPages()
    {
        var index = DesktopSearchIndex.Build(new Dictionary<string, string> { ["item"] = "path" },
            new Dictionary<string, DesktopCategoryDefinition>(), [],
            new Dictionary<string, DesktopSearchItemMetadata> { ["item"] = new(["original"]) });
        var request = new DesktopSearchRequest("original", DesktopSmartView.All, Now);
        DesktopSearchPage first = index.SearchPage(request);
        ((string[])first.Items[0].Tags)[0] = "changed";
        DesktopSearchPage second = index.SearchPage(request);
        Assert.AreEqual(1, second.TotalMatches);
        CollectionAssert.AreEqual(new[] { "original" }, second.Items[0].Tags.ToArray());
    }
}
