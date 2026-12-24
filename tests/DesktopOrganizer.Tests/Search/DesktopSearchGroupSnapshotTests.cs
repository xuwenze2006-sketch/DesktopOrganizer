namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopSearchGroupSnapshotTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public void Build_GroupChangesDoNotAlterExistingMembersOrSearchSnapshot()
    {
        var group = new GroupInfo { Id = "work", Name = "Original", ItemNames = ["A.txt", "B.txt"] };
        DesktopSearchIndex index = BuildIndex([group]);

        group.Id = "changed";
        group.Name = "Changed";
        group.ItemNames.Clear();
        group.ItemNames.Add("C.txt");

        DesktopSearchPage original = Search(index, "original");
        AssertNames(original, "A.txt", "B.txt");
        foreach (DesktopSearchResult item in original.Items)
        {
            Assert.AreEqual("work", item.GroupId);
            Assert.AreEqual("Original", item.GroupName);
        }
        AssertNames(Search(index, filters: new(GroupId: "WORK")), "A.txt", "B.txt");
        AssertNames(Search(index, view: DesktopSmartView.Unclassified), "C.txt");
        AssertNames(Search(index, "changed"));
        AssertNames(Search(index, filters: new(GroupId: "changed")));
        DesktopSearchFilterOption option = index.GetFilterOptions().Groups.Single();
        Assert.AreEqual("work", option.Value);
        Assert.AreEqual("Original", option.Name);
        Assert.AreEqual(2, option.Count);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Build_RepeatedMembersAndCaseVariantGroupIdsCountEachItemOnce(bool reverse)
    {
        GroupInfo[] groups =
        [
            new() { Id = "work", Name = "Alpha", ItemNames = ["A.txt", "a.TXT", "A.txt", "B.txt"] },
            new() { Id = "WORK", Name = "Zulu", ItemNames = ["B.txt", "b.TXT", "A.txt"] }
        ];
        DesktopSearchIndex index = BuildIndex(reverse ? groups.Reverse() : groups, reverse);

        DesktopSearchPage page = Search(index, filters: new(GroupId: "WoRk"));
        AssertNames(page, "A.txt", "B.txt");
        foreach (DesktopSearchResult item in page.Items)
        {
            Assert.AreEqual("work", item.GroupId);
            Assert.AreEqual("Alpha", item.GroupName);
        }
        AssertNames(Search(index, "alpha"), "A.txt", "B.txt");
        AssertNames(Search(index, "zulu"));
        AssertNames(Search(index, view: DesktopSmartView.Unclassified), "C.txt");
        DesktopSearchFilterOption option = index.GetFilterOptions().Groups.Single();
        Assert.AreEqual("work", option.Value);
        Assert.AreEqual("Alpha", option.Name);
        Assert.AreEqual(2, option.Count);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Build_OverlappingSameIdGroupsKeepFirstSortedNameForEachMember(bool reverse)
    {
        GroupInfo[] groups =
        [
            new() { Id = "same", Name = "Alpha", ItemNames = ["A.txt", "B.txt"] },
            new() { Id = "SAME", Name = "Zulu", ItemNames = ["B.txt", "C.txt"] }
        ];
        DesktopSearchIndex index = BuildIndex(reverse ? groups.Reverse() : groups, reverse);

        DesktopSearchPage all = Search(index);
        AssertNames(all, "A.txt", "B.txt", "C.txt");
        CollectionAssert.AreEqual(new[] { "Alpha", "Alpha", "Zulu" },
            all.Items.Select(item => item.GroupName).ToArray());
        CollectionAssert.AreEqual(new[] { "same", "same", "SAME" },
            all.Items.Select(item => item.GroupId).ToArray());
        AssertNames(Search(index, "alpha"), "A.txt", "B.txt");
        AssertNames(Search(index, "zulu"), "C.txt");
        AssertNames(Search(index, filters: new(GroupId: "SaMe")), "A.txt", "B.txt", "C.txt");
        AssertNames(Search(index, "zulu", filters: new(GroupId: "same")), "C.txt");
        AssertNames(Search(index, view: DesktopSmartView.Unclassified));
        DesktopSearchFilterOption option = index.GetFilterOptions().Groups.Single();
        Assert.AreEqual("same", option.Value);
        Assert.AreEqual("Alpha", option.Name);
        Assert.AreEqual(3, option.Count);
    }

    private static DesktopSearchIndex BuildIndex(IEnumerable<GroupInfo> groups, bool reverseItems = false)
    {
        string[] names = ["A.txt", "B.txt", "C.txt"];
        IEnumerable<string> orderedNames = reverseItems ? names.Reverse() : names;
        return DesktopSearchIndex.Build(
            orderedNames.ToDictionary(name => name, name => name, StringComparer.OrdinalIgnoreCase),
            new Dictionary<string, DesktopCategoryDefinition>(), groups,
            new Dictionary<string, DesktopSearchItemMetadata>());
    }

    private static DesktopSearchPage Search(
        DesktopSearchIndex index,
        string? text = null,
        DesktopSmartView view = DesktopSmartView.All,
        DesktopSearchFilters? filters = null) =>
        index.SearchPage(new DesktopSearchRequest(text, view, Now, Filters: filters));

    private static void AssertNames(DesktopSearchPage page, params string[] expected)
    {
        Assert.AreEqual(expected.Length, page.TotalMatches);
        CollectionAssert.AreEqual(expected, page.Items.Select(item => item.DisplayName).ToArray());
        Assert.IsFalse(page.HasMore);
    }
}
