using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class AutoCategoryMembershipPlannerTests
{
    private static readonly DesktopCategoryDefinition Folders = new("folders", "文件夹", 30);
    private static readonly DesktopCategoryDefinition DevelopmentProjects =
        new("development-projects", "开发项目", 20);

    [TestMethod]
    public void Plan_ReliableChangedAutoMember_ReturnsMove()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project");
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Project"] = DevelopmentProjects
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { source },
                categories,
                new HashSet<string>(new[] { "Project" }, StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.AreEqual(1, moves.Count);
        Assert.AreEqual("Project", moves[0].ItemName);
        Assert.AreEqual("source", moves[0].SourceGroupId);
        Assert.AreEqual("development-projects", moves[0].TargetCategory.Key);
    }

    [TestMethod]
    public void Plan_UnreliableChangedAutoMember_DoesNotMove()
    {
        GroupInfo source = CreateAutoGroup("source", "development-projects", "Project");
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Project"] = Folders
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { source },
                categories,
                new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.AreEqual(0, moves.Count);
    }

    [TestMethod]
    public void Plan_ManualGroupMember_DoesNotMove()
    {
        var manualGroup = new GroupInfo
        {
            Id = "manual",
            IsAutoCategory = false,
            ItemNames = new List<string> { "Project" }
        };
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Project"] = DevelopmentProjects
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { manualGroup },
                categories,
                new HashSet<string>(new[] { "Project" }, StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.AreEqual(0, moves.Count);
    }

    [TestMethod]
    public void Plan_WhenPaused_DoesNotMove()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project");
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Project"] = DevelopmentProjects
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { source },
                categories,
                new HashSet<string>(new[] { "Project" }, StringComparer.OrdinalIgnoreCase),
                paused: true);

        Assert.AreEqual(0, moves.Count);
    }

    [TestMethod]
    public void Plan_UnchangedCategory_DoesNotMove()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Folder");
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Folder"] = Folders
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { source },
                categories,
                new HashSet<string>(new[] { "Folder" }, StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.AreEqual(0, moves.Count);
    }

    [TestMethod]
    public void Plan_ManuallyAssignedAutoMember_DoesNotMove()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project");
        source.ManuallyAssignedItemNames = ["project"];
        var categories = new Dictionary<string, DesktopCategoryDefinition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Project"] = DevelopmentProjects
        };

        IReadOnlyList<AutoCategoryMembershipMove> moves =
            AutoCategoryMembershipPlanner.Plan(
                new[] { source },
                categories,
                new HashSet<string>(new[] { "Project" }, StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.AreEqual(0, moves.Count);
    }

    [TestMethod]
    public void Apply_ExistingTarget_MergesAndRemovesEmptySource()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project");
        GroupInfo target = CreateAutoGroup("target", "development-projects", "Existing");
        var groups = new List<GroupInfo> { source, target };
        var moves = new[]
        {
            new AutoCategoryMembershipMove("Project", "source", DevelopmentProjects)
        };

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            moves,
            _ => true,
            category => CreateAutoGroup("created", category.Key));

        Assert.IsTrue(result.Changed);
        Assert.AreEqual(1, groups.Count);
        Assert.AreSame(target, groups[0]);
        CollectionAssert.AreEqual(new[] { "Existing", "Project" }, target.ItemNames);
    }

    [TestMethod]
    public void Apply_MissingTarget_CreatesGroupAndKeepsNonEmptySource()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Keep", "Project");
        var groups = new List<GroupInfo> { source };
        var moves = new[]
        {
            new AutoCategoryMembershipMove("Project", "source", DevelopmentProjects)
        };
        int createCount = 0;

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            moves,
            _ => true,
            category =>
            {
                createCount++;
                return CreateAutoGroup("created", category.Key);
            });

        Assert.IsTrue(result.Changed);
        Assert.AreEqual(1, createCount);
        Assert.AreEqual(2, groups.Count);
        CollectionAssert.AreEqual(new[] { "Keep" }, source.ItemNames);
        GroupInfo created = groups.Single(group => group.Id == "created");
        CollectionAssert.AreEqual(new[] { "Project" }, created.ItemNames);
    }

    [TestMethod]
    public void Apply_SwappingCategories_PreservesBothGroups()
    {
        GroupInfo folders = CreateAutoGroup("folders-group", "folders", "Project");
        GroupInfo projects = CreateAutoGroup("projects-group", "development-projects", "Folder");
        var groups = new List<GroupInfo> { folders, projects };
        var moves = new[]
        {
            new AutoCategoryMembershipMove("Project", "folders-group", DevelopmentProjects),
            new AutoCategoryMembershipMove("Folder", "projects-group", Folders)
        };

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            moves,
            _ => true,
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        Assert.AreEqual(2, groups.Count);
        CollectionAssert.AreEqual(new[] { "Folder" }, folders.ItemNames);
        CollectionAssert.AreEqual(new[] { "Project" }, projects.ItemNames);
    }

    [TestMethod]
    public void Apply_CustomTarget_PreservesStoredOrderAndCleansManualMarkers()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project", "Keep");
        source.ManuallyAssignedItemNames = ["Project", "Keep", "missing"];
        GroupInfo target = CreateAutoGroup(
            "target",
            "development-projects",
            "Zulu",
            "Alpha");
        target.ManuallyAssignedItemNames = ["alpha", "stale"];
        var groups = new List<GroupInfo> { source, target };

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            [new AutoCategoryMembershipMove("Project", "source", DevelopmentProjects)],
            _ => true,
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        CollectionAssert.AreEqual(new[] { "Keep" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Keep" }, source.ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { "Zulu", "Alpha", "Project" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Alpha" }, target.ManuallyAssignedItemNames);
    }

    [TestMethod]
    public void Apply_CustomTargetWithDuplicates_PreservesOrderSpellingAndExistenceChecks()
    {
        GroupInfo firstSource = CreateAutoGroup("first", "folders", "alpha", "Beta", "Gamma");
        GroupInfo secondSource = CreateAutoGroup("second", "folders", "BETA");
        GroupInfo target = CreateAutoGroup(
            "target", "development-projects", "Zulu", "Alpha", "ALPHA", "stale");
        target.ManuallyAssignedItemNames = ["alpha", "beta", "missing"];
        var groups = new List<GroupInfo> { firstSource, secondSource, target };
        var checkedNames = new List<string>();

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            [
                new AutoCategoryMembershipMove("alpha", "first", DevelopmentProjects),
                new AutoCategoryMembershipMove("Beta", "first", DevelopmentProjects),
                new AutoCategoryMembershipMove("BETA", "second", DevelopmentProjects),
                new AutoCategoryMembershipMove("Beta", "first", DevelopmentProjects),
                new AutoCategoryMembershipMove("Gamma", "first", DevelopmentProjects)
            ],
            name =>
            {
                checkedNames.Add(name);
                return name != "stale";
            },
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        CollectionAssert.AreEqual(new[] { target }, groups);
        CollectionAssert.AreEqual(new[] { "Zulu", "Alpha", "Beta", "Gamma" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Alpha", "Beta" }, target.ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { target }, result.AffectedGroups.ToArray());
        // Existing duplicate entries are checked before normalization; repeated moves are
        // checked even when their source no longer contains the item.
        CollectionAssert.AreEqual(
            new[]
            {
                "alpha", "Beta", "BETA", "Beta", "Gamma",
                "Zulu", "Alpha", "ALPHA", "stale", "Beta", "Gamma"
            },
            checkedNames);
    }

    [TestMethod]
    public void Apply_BulkMovesFromMultipleSources_KeepsEveryItemInMoveOrder()
    {
        string[] names = Enumerable.Range(0, 300)
            .Select(index => $"Project-{index:D3}")
            .ToArray();
        GroupInfo firstSource = CreateAutoGroup(
            "first", "folders", names.Where((_, index) => index % 2 == 0).ToArray());
        GroupInfo secondSource = CreateAutoGroup(
            "second", "folders", names.Where((_, index) => index % 2 != 0).ToArray());
        GroupInfo target = CreateAutoGroup("target", "development-projects", "Existing");
        var groups = new List<GroupInfo> { firstSource, secondSource, target };
        AutoCategoryMembershipMove[] moves = names
            .Select((name, index) => new AutoCategoryMembershipMove(
                name, index % 2 == 0 ? "first" : "second", DevelopmentProjects))
            .ToArray();

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            moves,
            _ => true,
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        CollectionAssert.AreEqual(new[] { target }, groups);
        Assert.AreEqual(301, target.ItemNames.Count);
        Assert.AreEqual("Existing", target.ItemNames[0]);
        CollectionAssert.AreEqual(names, target.ItemNames.Skip(1).ToArray());
        CollectionAssert.AreEqual(new[] { target }, result.AffectedGroups.ToArray());
        Assert.AreEqual(0, firstSource.ItemNames.Count);
        Assert.AreEqual(0, secondSource.ItemNames.Count);
    }

    [TestMethod]
    public void Apply_NullAndEmptyManualMarkers_ReturnsIndependentEmptyListsWithoutChangingOtherItems()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Keep", "Project");
        source.ManuallyAssignedItemNames = null!;
        GroupInfo target = CreateAutoGroup("target", "development-projects", "Existing");
        var unrelated = new GroupInfo
        {
            Id = "manual",
            ItemNames = ["Unrelated", "UNRELATED", "", "   "],
            ManuallyAssignedItemNames = []
        };
        List<string> sourceItems = source.ItemNames;
        List<string> unrelatedItems = unrelated.ItemNames;
        List<string> originalTargetMarkers = target.ManuallyAssignedItemNames;
        List<string> originalUnrelatedMarkers = unrelated.ManuallyAssignedItemNames;
        var groups = new List<GroupInfo> { source, target, unrelated };

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            [new AutoCategoryMembershipMove("Project", "source", DevelopmentProjects)],
            _ => true,
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        CollectionAssert.AreEqual(new[] { source, target, unrelated }, groups);
        Assert.AreSame(sourceItems, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Keep" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Existing", "Project" }, target.ItemNames);
        Assert.AreSame(unrelatedItems, unrelated.ItemNames);
        CollectionAssert.AreEqual(new[] { "Unrelated", "UNRELATED", "", "   " }, unrelated.ItemNames);
        Assert.IsNotNull(source.ManuallyAssignedItemNames);
        Assert.AreEqual(0, source.ManuallyAssignedItemNames.Count);
        Assert.AreEqual(0, target.ManuallyAssignedItemNames.Count);
        Assert.AreEqual(0, unrelated.ManuallyAssignedItemNames.Count);
        Assert.AreNotSame(originalTargetMarkers, target.ManuallyAssignedItemNames);
        Assert.AreNotSame(originalUnrelatedMarkers, unrelated.ManuallyAssignedItemNames);
        Assert.AreNotSame(source.ManuallyAssignedItemNames, target.ManuallyAssignedItemNames);
        Assert.AreNotSame(source.ManuallyAssignedItemNames, unrelated.ManuallyAssignedItemNames);
        Assert.AreNotSame(target.ManuallyAssignedItemNames, unrelated.ManuallyAssignedItemNames);
        CollectionAssert.AreEquivalent(new[] { source, target }, result.AffectedGroups.ToArray());
    }

    [TestMethod]
    public void Apply_UnrelatedNonEmptyManualMarkers_StillNormalizesCanonicalSpellingAndOrder()
    {
        GroupInfo source = CreateAutoGroup("source", "folders", "Project");
        GroupInfo target = CreateAutoGroup("target", "development-projects", "Existing");
        var unrelated = new GroupInfo
        {
            Id = "manual",
            ItemNames = ["Zulu", "Alpha", "ALPHA", "", "   "],
            ManuallyAssignedItemNames = ["alpha", "ALPHA", "zULu", "missing", "", "   "]
        };
        List<string> unrelatedItems = unrelated.ItemNames;
        List<string> originalMarkers = unrelated.ManuallyAssignedItemNames;
        var groups = new List<GroupInfo> { source, target, unrelated };

        AutoCategoryMembershipUpdateResult result = AutoCategoryMembershipPlanner.Apply(
            groups,
            [new AutoCategoryMembershipMove("Project", "source", DevelopmentProjects)],
            _ => true,
            category => CreateAutoGroup("unexpected", category.Key));

        Assert.IsTrue(result.Changed);
        CollectionAssert.AreEqual(new[] { target, unrelated }, groups);
        Assert.AreSame(unrelatedItems, unrelated.ItemNames);
        CollectionAssert.AreEqual(new[] { "Zulu", "Alpha", "ALPHA", "", "   " }, unrelated.ItemNames);
        Assert.AreNotSame(originalMarkers, unrelated.ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { "Alpha", "Zulu" }, unrelated.ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { target }, result.AffectedGroups.ToArray());
    }

    private static GroupInfo CreateAutoGroup(string id, string categoryKey, params string[] names) =>
        new()
        {
            Id = id,
            IsAutoCategory = true,
            AutoCategoryKey = categoryKey,
            ItemNames = names.ToList()
        };
}
