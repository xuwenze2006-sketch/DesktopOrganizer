using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GroupItemDropPolicyTests
{
    [TestMethod]
    [DataRow(49.9, 0, 0, 0)]
    [DataRow(50.0, 0, 0, 1)]
    [DataRow(100.0, 0, 0, 1)]
    [DataRow(149.9, 0, 0, 1)]
    [DataRow(150.0, 0, 0, 2)]
    [DataRow(50.0, 80, 0, 4)]
    [DataRow(50.0, 0, 80, 4)]
    public void CalculateInsertionBoundary_UsesCellHalvesAndVerticalOffset(
        double x,
        double y,
        double verticalOffset,
        int expected)
    {
        int actual = GroupItemDropPolicy.CalculateInsertionBoundary(
            x,
            y,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset,
            itemCount: 8);

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public void CalculateInsertionBoundary_ClampsOutsideGridAndPartialLastRow()
    {
        Assert.AreEqual(
            0,
            GroupItemDropPolicy.CalculateInsertionBoundary(
                -50, -20, 3, 100, 80, 0, itemCount: 5));
        Assert.AreEqual(
            3,
            GroupItemDropPolicy.CalculateInsertionBoundary(
                500, 20, 3, 100, 80, 0, itemCount: 5));
        Assert.AreEqual(
            5,
            GroupItemDropPolicy.CalculateInsertionBoundary(
                500, 100, 3, 100, 80, 0, itemCount: 5));
        Assert.AreEqual(
            5,
            GroupItemDropPolicy.CalculateInsertionBoundary(
                20, 500, 3, 100, 80, 0, itemCount: 5));
        Assert.AreEqual(
            0,
            GroupItemDropPolicy.CalculateInsertionBoundary(
                20, 20, 3, 100, 80, 0, itemCount: 0));
    }

    [TestMethod]
    public void CalculateInsertionIndicatorRect_TracksRowBoundariesAndScrollOffset()
    {
        Rect insideFirstRow = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 2,
            localY: 20,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 8);
        Rect nextRowStart = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 3,
            localY: 100,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 8);
        Rect scrolled = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 6,
            localY: 20,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 160,
            itemCount: 8);

        Assert.AreEqual(new Rect(198, 8, 4, 64), insideFirstRow);
        Assert.AreEqual(new Rect(0, 88, 4, 64), nextRowStart);
        Assert.AreEqual(new Rect(0, 8, 4, 64), scrolled);
    }

    [TestMethod]
    public void CalculateInsertionIndicatorRect_AppendingAfterLastItemStaysVisible()
    {
        Rect partialLastRow = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 5,
            localY: 100,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 5);
        Rect fullLastRow = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 6,
            localY: 100,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 6);

        Assert.AreEqual(new Rect(198, 88, 4, 64), partialLastRow);
        Assert.AreEqual(new Rect(296, 88, 4, 64), fullLastRow);
    }

    [TestMethod]
    public void CalculateInsertionIndicatorRect_WrappedBoundaryStaysNearPointerRow()
    {
        Rect previousRowEnd = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 6,
            localY: 100,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 8);
        Rect nextRowStart = GroupItemDropPolicy.CalculateInsertionIndicatorRect(
            insertionBoundary: 6,
            localY: 170,
            columnCount: 3,
            slotWidth: 100,
            rowHeight: 80,
            verticalOffset: 0,
            itemCount: 8);

        Assert.AreEqual(new Rect(296, 88, 4, 64), previousRowEnd);
        Assert.AreEqual(new Rect(0, 168, 4, 64), nextRowStart);
    }

    [TestMethod]
    public void Apply_CrossGroup_UsesVisibleTargetOrderAndMovesManualMarker()
    {
        GroupInfo source = Group("source", GroupSortMode.Name, "One", "Move.txt", "Two");
        source.ManuallyAssignedItemNames = ["MOVE.TXT"];
        GroupInfo target = Group("target", GroupSortMode.Name, "Zulu.txt", "Alpha.txt");
        var groups = new List<GroupInfo> { source, target };

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            groups,
            "Move.txt",
            source.Id,
            target.Id,
            targetBoundary: 1,
            targetVisibleOrder: ["Alpha.txt", "Zulu.txt"]);

        Assert.IsTrue(result.Applied);
        Assert.IsTrue(result.Changed);
        Assert.IsTrue(result.MovedBetweenGroups);
        Assert.AreEqual(1, result.TargetIndex);
        CollectionAssert.AreEqual(new[] { "One", "Two" }, source.ItemNames);
        Assert.AreEqual(0, source.ManuallyAssignedItemNames.Count);
        CollectionAssert.AreEqual(
            new[] { "Alpha.txt", "Move.txt", "Zulu.txt" },
            target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Move.txt" }, target.ManuallyAssignedItemNames);
        Assert.AreEqual(GroupSortMode.Custom, target.SortMode);
    }

    [TestMethod]
    public void Apply_CrossAutoGroups_PreventsImmediateAutomaticRollback()
    {
        GroupInfo source = Group("documents", GroupSortMode.Name, "Move.txt");
        source.IsAutoCategory = true;
        source.AutoCategoryKey = "documents";
        GroupInfo target = Group("folders", GroupSortMode.Name);
        target.IsAutoCategory = true;
        target.AutoCategoryKey = "folders";
        var groups = new List<GroupInfo> { source, target };

        GroupItemDropResult drop = GroupItemDropPolicy.Apply(
            groups,
            "Move.txt",
            source.Id,
            target.Id,
            targetBoundary: 0,
            targetVisibleOrder: []);
        var categories = new Dictionary<string, DesktopCategoryDefinition>(
            StringComparer.OrdinalIgnoreCase)
        {
            ["Move.txt"] = new DesktopCategoryDefinition("documents", "文档", 10)
        };

        IReadOnlyList<AutoCategoryMembershipMove> rollbackMoves =
            AutoCategoryMembershipPlanner.Plan(
                groups,
                categories,
                new HashSet<string>(["Move.txt"], StringComparer.OrdinalIgnoreCase),
                paused: false);

        Assert.IsTrue(drop.Applied);
        Assert.AreEqual(0, rollbackMoves.Count);
        CollectionAssert.AreEqual(new[] { "Move.txt" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Move.txt" }, target.ManuallyAssignedItemNames);
    }

    [TestMethod]
    public void Apply_SameGroupMovingEarlier_RebuildsFromCurrentVisibleOrder()
    {
        GroupInfo target = Group("target", GroupSortMode.Name, "z.txt", "a.txt", "m.txt");

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            new List<GroupInfo> { target },
            "z.txt",
            target.Id,
            target.Id,
            targetBoundary: 1,
            targetVisibleOrder: ["a.txt", "m.txt", "z.txt"]);

        Assert.IsTrue(result.Applied);
        Assert.IsFalse(result.MovedBetweenGroups);
        Assert.AreEqual(1, result.TargetIndex);
        CollectionAssert.AreEqual(new[] { "a.txt", "z.txt", "m.txt" }, target.ItemNames);
        Assert.AreEqual(GroupSortMode.Custom, target.SortMode);
        Assert.AreEqual(0, target.ManuallyAssignedItemNames.Count);
    }

    [TestMethod]
    public void Apply_SameGroupMovingLater_AdjustsBoundaryAfterRemovingSource()
    {
        GroupInfo target = Group("target", GroupSortMode.Custom, "A", "B", "C", "D");

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            new List<GroupInfo> { target },
            "B",
            target.Id,
            target.Id,
            targetBoundary: 4,
            targetVisibleOrder: ["A", "B", "C", "D"]);

        Assert.AreEqual(3, result.TargetIndex);
        CollectionAssert.AreEqual(new[] { "A", "C", "D", "B" }, target.ItemNames);
    }

    [TestMethod]
    public void Apply_CurrentBoundaryWithExistingMarker_IsNoOp()
    {
        GroupInfo target = Group("target", GroupSortMode.Custom, "A", "B", "C");
        target.ManuallyAssignedItemNames = ["b"];

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            new List<GroupInfo> { target },
            "B",
            target.Id,
            target.Id,
            targetBoundary: 2,
            targetVisibleOrder: ["A", "B", "C"]);

        Assert.IsTrue(result.Applied);
        Assert.IsFalse(result.Changed);
        Assert.AreEqual(1, result.TargetIndex);
        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "b" }, target.ManuallyAssignedItemNames);
    }

    [TestMethod]
    public void Apply_RemovesCaseInsensitiveDuplicatesAndOldMarkersFromEveryGroup()
    {
        GroupInfo source = Group("source", GroupSortMode.Custom, "move", "Keep");
        source.ManuallyAssignedItemNames = ["MOVE"];
        GroupInfo duplicate = Group("duplicate", GroupSortMode.Custom, "Other", "MOVE");
        duplicate.ManuallyAssignedItemNames = ["move"];
        GroupInfo target = Group("target", GroupSortMode.Custom, "Before", "Move", "After");
        target.ManuallyAssignedItemNames = ["MOVE"];
        var groups = new List<GroupInfo> { source, duplicate, target };

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            groups,
            "Move",
            source.Id,
            target.Id,
            targetBoundary: 0,
            targetVisibleOrder: ["Before", "Move", "After", "AFTER"]);

        Assert.IsTrue(result.Applied);
        CollectionAssert.AreEqual(new[] { "Keep" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Other" }, duplicate.ItemNames);
        CollectionAssert.AreEqual(new[] { "Move", "Before", "After" }, target.ItemNames);
        Assert.AreEqual(
            1,
            groups.Sum(group => group.ItemNames.Count(name =>
                name.Equals("move", StringComparison.OrdinalIgnoreCase))));
        Assert.AreEqual(
            1,
            groups.Sum(group => group.ManuallyAssignedItemNames.Count(name =>
                name.Equals("move", StringComparison.OrdinalIgnoreCase))));
    }

    [TestMethod]
    public void Apply_InvalidTargetHasNoSideEffects()
    {
        GroupInfo source = Group("source", GroupSortMode.Name, "Move", "Keep");
        source.ManuallyAssignedItemNames = ["Move"];
        string[] originalItems = source.ItemNames.ToArray();
        string[] originalMarkers = source.ManuallyAssignedItemNames.ToArray();

        GroupItemDropResult result = GroupItemDropPolicy.Apply(
            new List<GroupInfo> { source },
            "Move",
            source.Id,
            "missing",
            targetBoundary: 0,
            targetVisibleOrder: []);

        Assert.IsFalse(result.Applied);
        Assert.IsFalse(result.Changed);
        CollectionAssert.AreEqual(originalItems, source.ItemNames);
        CollectionAssert.AreEqual(originalMarkers, source.ManuallyAssignedItemNames);
        Assert.AreEqual(GroupSortMode.Name, source.SortMode);
    }

    [TestMethod]
    public void ApplyBatch_MovesFreeAndGroupedItemsAndMaintainsManualOwnership()
    {
        GroupInfo autoSource = Group("auto", GroupSortMode.Name, "B");
        autoSource.IsAutoCategory = true;
        autoSource.ManuallyAssignedItemNames = ["B"];
        GroupInfo manualSource = Group("manual", GroupSortMode.Custom, "C");
        manualSource.ManuallyAssignedItemNames = ["C"];
        GroupInfo target = Group("target", GroupSortMode.Custom, "Keep");
        target.ManuallyAssignedItemNames = ["Keep"];
        var groups = new List<GroupInfo> { autoSource, manualSource, target };
        var freeIcons = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["A"] = new IconPosition(),
            ["untouched"] = new IconPosition()
        };
        var originalPositions = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["B"] = new IconPosition(),
            ["C"] = new IconPosition()
        };

        GroupItemBatchMoveResult result = GroupItemDropPolicy.ApplyBatch(
            groups,
            freeIcons,
            originalPositions,
            ["C", "A", "B", "Keep", "a"],
            target.Id);

        Assert.IsTrue(result.TargetFound);
        Assert.AreEqual(3, result.MovedCount);
        CollectionAssert.AreEqual(new[] { "A", "B", "C" }, result.MovedNames.ToArray());
        CollectionAssert.AreEqual(new[] { "Keep", "A", "B", "C" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Keep", "A", "B", "C" }, target.ManuallyAssignedItemNames);
        Assert.AreEqual(0, autoSource.ItemNames.Count);
        Assert.AreEqual(0, autoSource.ManuallyAssignedItemNames.Count);
        Assert.AreEqual(0, manualSource.ItemNames.Count);
        Assert.AreEqual(0, manualSource.ManuallyAssignedItemNames.Count);
        Assert.IsFalse(freeIcons.ContainsKey("A"));
        Assert.IsTrue(freeIcons.ContainsKey("untouched"));
        Assert.IsFalse(originalPositions.ContainsKey("B"));
        Assert.IsTrue(originalPositions.ContainsKey("C"));
        Assert.AreEqual(GroupSortMode.Custom, target.SortMode);
    }

    [TestMethod]
    public void ApplyBatch_PreservesNonCustomTargetSortMode()
    {
        GroupInfo target = Group("target", GroupSortMode.Name, "Z");
        var freeIcons = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["A"] = new IconPosition(),
            ["B"] = new IconPosition()
        };

        GroupItemBatchMoveResult result = GroupItemDropPolicy.ApplyBatch(
            new List<GroupInfo> { target },
            freeIcons,
            new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase),
            ["B", "A", "Z"],
            target.Id);

        Assert.AreEqual(2, result.MovedCount);
        CollectionAssert.AreEqual(new[] { "Z", "A", "B" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "A", "B" }, target.ManuallyAssignedItemNames);
        Assert.AreEqual(GroupSortMode.Name, target.SortMode);
    }

    [TestMethod]
    public void ApplyBatch_MissingTargetOrExistingMembersHaveNoSideEffects()
    {
        GroupInfo target = Group("target", GroupSortMode.Custom, "Keep");
        target.ManuallyAssignedItemNames = ["Keep"];
        var groups = new List<GroupInfo> { target };
        var freeIcons = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Move"] = new IconPosition()
        };
        var originalPositions = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase)
        {
            ["Move"] = new IconPosition()
        };

        GroupItemBatchMoveResult missing = GroupItemDropPolicy.ApplyBatch(
            groups,
            freeIcons,
            originalPositions,
            ["Move"],
            "missing");
        GroupItemBatchMoveResult unchanged = GroupItemDropPolicy.ApplyBatch(
            groups,
            freeIcons,
            originalPositions,
            ["KEEP", "keep"],
            target.Id);

        Assert.IsFalse(missing.TargetFound);
        Assert.AreEqual(0, missing.MovedCount);
        Assert.IsTrue(unchanged.TargetFound);
        Assert.AreEqual(0, unchanged.MovedCount);
        CollectionAssert.AreEqual(new[] { "Keep" }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { "Keep" }, target.ManuallyAssignedItemNames);
        Assert.IsTrue(freeIcons.ContainsKey("Move"));
        Assert.IsTrue(originalPositions.ContainsKey("Move"));
    }

    [TestMethod]
    public void ApplyBatch_AmbiguousDestinationCannotChangeEitherGroup()
    {
        GroupInfo first = Group("same", GroupSortMode.Custom, "keep");
        GroupInfo second = Group("SAME", GroupSortMode.Name);
        var free = new Dictionary<string, IconPosition> { ["move"] = new() };
        var result = GroupItemDropPolicy.ApplyBatch([first, second], free,
            new Dictionary<string, IconPosition>(), ["move"], second.Id);
        Assert.IsFalse(result.TargetFound);
        Assert.IsTrue(free.ContainsKey("move"));
        CollectionAssert.AreEqual(new[] { "keep" }, first.ItemNames);
        Assert.IsEmpty(second.ItemNames);
    }

    [TestMethod]
    public void ApplyBatch_LargeSelectionPreservesExistingOrderAndLimitsTemporaryAllocations()
    {
        var groups = Enumerable.Range(0, 64).Select(i =>
            Group($"g{i}", GroupSortMode.Custom, $"keep{i}", $"file{i:D4}")).ToList();
        var target = Group("target", GroupSortMode.Name, "b", "a");
        groups.Add(target);
        var names = Enumerable.Range(0, 1500).Select(i => $"file{i:D4}").Reverse().ToArray();
        var free = new Dictionary<string, IconPosition>();
        var original = new Dictionary<string, IconPosition>();
        GroupItemDropPolicy.ApplyBatch(groups, free, original, ["a"], target.Id);
        long start = GC.GetAllocatedBytesForCurrentThread();
        var result = GroupItemDropPolicy.ApplyBatch(groups, free, original, names, target.Id);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Console.WriteLine($"Batch grouping allocations: {allocated} bytes");
        Assert.AreEqual(1500, result.MovedCount);
        CollectionAssert.AreEqual(new[] { "b", "a", "file0000", "file0001" }, target.ItemNames.Take(4).ToArray());
        Assert.AreEqual("file1499", target.ItemNames.Last());
        Assert.AreEqual(1500, target.ManuallyAssignedItemNames.Count);
        Assert.IsTrue(groups.Take(64).All(g => g.ItemNames.Count == 1));
        Assert.IsTrue(allocated < 650_000, $"批量归组产生了 {allocated} 字节的临时分配");
    }

    private static GroupInfo Group(string id, GroupSortMode sortMode, params string[] names) =>
        new()
        {
            Id = id,
            SortMode = sortMode,
            ItemNames = names.ToList(),
            ManuallyAssignedItemNames = new List<string>()
        };
}
