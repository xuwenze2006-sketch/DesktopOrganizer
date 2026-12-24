using System.Diagnostics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class GridCellPlacementTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RefreshPlan_FullGridPreservesAllOverflowResults(bool initiallyFull)
    {
        GridPlacementRequest[] requests = Enumerable.Range(0, 1000)
            .Select(index => new GridPlacementRequest($"item-{index}", 20, 10)).ToArray();
        GridCell[] persisted = Enumerable.Range(0, initiallyFull ? 231 : 230)
            .Select(index => new GridCell(index % 21, index / 21)).ToArray();
        for (int warmup = 0; warmup < 3; warmup++)
            GridRefreshPlacementPlanner.Plan(21, 11, requests, persisted, (_, _) => true);

        long before = GC.GetAllocatedBytesForCurrentThread();
        long started = Stopwatch.GetTimestamp();
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(
            21, 11, requests, persisted, (_, _) => true);
        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.HasCount(1000, result);
        Assert.AreEqual(initiallyFull ? null : new GridCell(20, 10), result["item-0"]);
        Assert.IsTrue(requests.Skip(initiallyFull ? 0 : 1).All(request => result[request.Key] is null));
        TestContext.WriteLine($"1000次请求，初始已满={initiallyFull}：{elapsed.TotalMilliseconds:F4}ms，{bytes}字节");
    }

    [TestMethod]
    public void RefreshPlan_OutOfRangeAndDuplicateReservationsDoNotHideTheLastCell()
    {
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(2, 1,
            [new("first", 0, 0), new("overflow", 0, 0)],
            [new(-1, 0), new(2, 0), new(0, -1), new(0, 1), new(0, 0), new(0, 0)],
            (_, _) => true);

        Assert.AreEqual(new GridCell(1, 0), result["first"]);
        Assert.IsNull(result["overflow"]);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RefreshPlan_DuplicateKeysPreserveSearchOrderAndComparer(bool initiallyFull)
    {
        int checks = 0;
        ArgumentException exception = Assert.ThrowsExactly<ArgumentException>(() =>
            GridRefreshPlacementPlanner.Plan(2, 1, [new("item", 0, 0), new("ITEM", 0, 0)],
                initiallyFull ? [new(0, 0), new(1, 0)] : [], (_, _) => { checks++; return true; },
                StringComparer.OrdinalIgnoreCase));
        Assert.AreEqual("newItemRequests", exception.ParamName);
        Assert.AreEqual(initiallyFull ? 0 : 2, checks);
    }

    [TestMethod]
    public void RefreshPlan_UnreservedBlockedCellCanBecomeAvailableForTheNextRequest()
    {
        int checks = 0;
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(1, 1,
            [new("blocked", 0, 0), new("available", 0, 0), new("overflow", 0, 0)], [], (_, _) => ++checks > 1);

        Assert.IsNull(result["blocked"]);
        Assert.AreEqual(new GridCell(0, 0), result["available"]);
        Assert.IsNull(result["overflow"]);
        Assert.AreEqual(2, checks);
    }

    [TestMethod]
    [DataRow(-2, -3, false)]
    [DataRow(65536, 65536, true)]
    public void RefreshPlan_DimensionsPreserveEmptyAndLargeCapacity(int columns, int rows, bool expectedCell)
    {
        int checks = 0;
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(columns, rows,
            [new("item", 0, 0)], [], (_, _) => { checks++; return true; });

        Assert.AreEqual(expectedCell ? new GridCell(0, 0) : null, result["item"]);
        Assert.AreEqual(expectedCell ? 1 : 0, checks);
    }

    [TestMethod]
    [DataRow(40, 30, 40, 30)]
    [DataRow(-4, -8, 0, 0)]
    [DataRow(90, 80, 79, 59)]
    public void FindNearest_AvailablePreferenceNeedsOnlyOneAvailabilityCheck(
        int preferredColumn, int preferredRow, int expectedColumn, int expectedRow)
    {
        int checks = 0;
        GridCell? result = GridCellSearch.FindNearest(80, 60, preferredColumn, preferredRow,
            (_, _) => { checks++; return true; });

        Assert.AreEqual(new GridCell(expectedColumn, expectedRow), result);
        Assert.AreEqual(1, checks,
            "首选格可用时已经找到距离为零的最优位置，不应继续查询整个网格。");
    }

    [TestMethod]
    public void FindNearest_BlockedPreferenceAvoidsRepeatedChecksAndPreservesTieOrder()
    {
        var visits = new Dictionary<GridCell, int>();
        GridCell? result = GridCellSearch.FindNearest(8, 6, 3, 2, (column, row) =>
        {
            var cell = new GridCell(column, row);
            visits[cell] = visits.GetValueOrDefault(cell) + 1;
            return cell != new GridCell(3, 2);
        });

        Assert.AreEqual(new GridCell(3, 1), result);
        Assert.IsLessThanOrEqualTo(48, visits.Count);
        Assert.IsTrue(visits.Values.All(count => count == 1),
            "首选格不可用时，回退搜索不应重复执行同一格的几何检查。");
    }

    [TestMethod]
    [DataRow(0, 10)]
    [DataRow(10, 0)]
    [DataRow(-1, 10)]
    [DataRow(10, -1)]
    public void FindNearest_InvalidDimensionsDoNotCheckAvailability(int columns, int rows)
    {
        int checks = 0;
        GridCell? result = GridCellSearch.FindNearest(columns, rows, 0, 0,
            (_, _) => { checks++; return true; });

        Assert.IsNull(result);
        Assert.AreEqual(0, checks);
    }

    [TestMethod]
    public void RefreshPlan_FreePreferredCellsNeedOnlyOneGeometryCheckPerItem()
    {
        List<GridPlacementRequest> requests = Enumerable.Range(0, 120)
            .Select(index => new GridPlacementRequest($"item-{index}", index % 20, index / 20))
            .ToList();
        int checks = 0;
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(
            20, 12, requests, [], (_, _) => { checks++; return true; });

        Assert.HasCount(120, result);
        foreach (GridPlacementRequest request in requests)
            Assert.AreEqual(new GridCell(request.PreferredColumn, request.PreferredRow), result[request.Key]);
        TestContext.WriteLine($"20×12 网格放置 120 个项目的几何检查次数：{checks}");
        Assert.AreEqual(120, checks,
            "默认位置全部可用时，批量刷新不应为每个新项目重查整个网格。");
    }

    [TestMethod]
    public void FindNearest_PreferredCellAvailable_ReturnsPreferredCell()
    {
        GridCell? result = GridCellSearch.FindNearest(
            columns: 4,
            rows: 3,
            preferredColumn: 2,
            preferredRow: 1,
            (_, _) => true);

        Assert.AreEqual(new GridCell(2, 1), result);
    }

    [TestMethod]
    public void FindNearest_EqualDistance_UsesRowThenColumnOrder()
    {
        GridCell? result = GridCellSearch.FindNearest(
            columns: 3,
            rows: 3,
            preferredColumn: 1,
            preferredRow: 1,
            (column, row) => (column, row) is (1, 0) or (0, 1));

        Assert.AreEqual(new GridCell(1, 0), result);
    }

    [TestMethod]
    public void FindNearest_PreferredCellUnavailable_SkipsIt()
    {
        GridCell? result = GridCellSearch.FindNearest(
            columns: 3,
            rows: 1,
            preferredColumn: 1,
            preferredRow: 0,
            (column, _) => column != 1);

        Assert.AreEqual(new GridCell(0, 0), result);
    }

    [TestMethod]
    public void FindNearest_OutOfRangePreference_IsClampedBeforeSearch()
    {
        GridCell? result = GridCellSearch.FindNearest(
            columns: 3,
            rows: 2,
            preferredColumn: 99,
            preferredRow: -4,
            (_, _) => true);

        Assert.AreEqual(new GridCell(2, 0), result);
    }

    [TestMethod]
    public void FindNearest_NoAvailableCell_ReturnsNullInsteadOfPreferredCell()
    {
        GridCell? result = GridCellSearch.FindNearest(
            columns: 2,
            rows: 2,
            preferredColumn: 0,
            preferredRow: 0,
            (_, _) => false);

        Assert.IsNull(result);
    }

    [TestMethod]
    public void TryPlan_ReservesEachPlacementForFollowingRequests()
    {
        Dictionary<string, GridCell>? result = GridPlacementPlanner.TryPlan(
            columns: 2,
            rows: 1,
            requests:
            [
                new GridPlacementRequest("first", 0, 0),
                new GridPlacementRequest("second", 0, 0)
            ],
            occupied: [],
            (_, _) => true,
            StringComparer.OrdinalIgnoreCase);

        Assert.IsNotNull(result);
        Assert.AreEqual(new GridCell(0, 0), result["first"]);
        Assert.AreEqual(new GridCell(1, 0), result["second"]);
    }

    [TestMethod]
    public void TryPlan_InsufficientCapacity_ReturnsNullWithoutChangingOccupiedInput()
    {
        var occupied = new HashSet<GridCell> { new(0, 0) };

        Dictionary<string, GridCell>? result = GridPlacementPlanner.TryPlan(
            columns: 2,
            rows: 1,
            requests:
            [
                new GridPlacementRequest("first", 1, 0),
                new GridPlacementRequest("second", 1, 0)
            ],
            occupied,
            (_, _) => true,
            StringComparer.OrdinalIgnoreCase);

        Assert.IsNull(result);
        CollectionAssert.AreEquivalent(
            new[] { new GridCell(0, 0) },
            occupied.ToArray());
    }

    [TestMethod]
    public void RefreshPlan_NewEarlierName_DoesNotTakePersistedLaterItemsCell()
    {
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(
            columns: 2,
            rows: 1,
            newItemRequests: [new GridPlacementRequest("A-new", 0, 0)],
            persistedCells: [new GridCell(0, 0)],
            (_, _) => true,
            StringComparer.OrdinalIgnoreCase);

        Assert.AreEqual(new GridCell(1, 0), result["A-new"]);
    }

    [TestMethod]
    public void RefreshPlan_FullGrid_ReturnsNullForOverflowWithoutInventingCell()
    {
        Dictionary<string, GridCell?> result = GridRefreshPlacementPlanner.Plan(
            columns: 1,
            rows: 1,
            newItemRequests: [new GridPlacementRequest("new", 0, 0)],
            persistedCells: [new GridCell(0, 0)],
            (_, _) => true,
            StringComparer.OrdinalIgnoreCase);

        Assert.IsNull(result["new"]);
    }
}
