using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Globalization;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class WorkspaceSnapshotAllocationTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    [DataRow("en-US")]
    [DataRow("tr-TR")]
    public void CaptureAndApply_PreserveFirstSpellingOrderAndIndependentMembership(string cultureName)
    {
        CultureInfo previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var layout = new AppLayoutData
            {
                Groups =
                [
                    new GroupInfo
                    {
                        ItemNames = [null!, " ", "Z.txt", "a.txt", "Z.TXT", " a.txt ", "A.TXT", "I.txt", "i.txt"],
                        ManuallyAssignedItemNames = [null!, "", "A.TXT", "Z.TXT", "a.txt", "ghost.txt", " a.txt ", "i.txt"]
                    },
                    new GroupInfo { ItemNames = null!, ManuallyAssignedItemNames = ["ghost.txt"] },
                    new GroupInfo { ItemNames = ["one.txt"], ManuallyAssignedItemNames = null! }
                ]
            };
            string sourceBefore = JsonSerializer.Serialize(layout);

            WorkspaceLayoutState snapshot = WorkspaceLayoutManager.Capture(layout);
            var applied = new AppLayoutData();
            WorkspaceLayoutManager.Apply(applied, snapshot);

            string[] expectedItems = ["Z.txt", "a.txt", " a.txt ", "I.txt"];
            string[] expectedManual = ["a.txt", "Z.txt", " a.txt ", "I.txt"];
            CollectionAssert.AreEqual(expectedItems, snapshot.Groups[0].ItemNames);
            CollectionAssert.AreEqual(expectedManual, snapshot.Groups[0].ManuallyAssignedItemNames);
            CollectionAssert.AreEqual(expectedItems, applied.Groups[0].ItemNames);
            CollectionAssert.AreEqual(expectedManual, applied.Groups[0].ManuallyAssignedItemNames);
            Assert.IsEmpty(snapshot.Groups[1].ItemNames);
            Assert.IsEmpty(snapshot.Groups[1].ManuallyAssignedItemNames);
            CollectionAssert.AreEqual(new[] { "one.txt" }, snapshot.Groups[2].ItemNames);
            Assert.IsEmpty(snapshot.Groups[2].ManuallyAssignedItemNames);
            Assert.AreEqual(sourceBefore, JsonSerializer.Serialize(layout), "捕获不能规范化或改写源布局。");

            applied.Groups[0].ItemNames.Clear();
            applied.Groups[0].ManuallyAssignedItemNames.Clear();
            CollectionAssert.AreEqual(expectedItems, snapshot.Groups[0].ItemNames);
            CollectionAssert.AreEqual(expectedManual, snapshot.Groups[0].ManuallyAssignedItemNames);
            snapshot.Groups[0].ItemNames.Clear();
            snapshot.Groups[0].ManuallyAssignedItemNames.Clear();
            Assert.AreEqual(sourceBefore, JsonSerializer.Serialize(layout), "快照和应用结果均须独立于源布局。");
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [TestMethod]
    public void Capture_EightLargeGroupsStayWithinAllocationBudget()
    {
        var layout = new AppLayoutData
        {
            Groups = Enumerable.Range(0, 8).Select(group => new GroupInfo
            {
                Id = $"group-{group}",
                ItemNames = Enumerable.Range(0, 512).Select(item => $"Item-{group}-{item}.txt").ToList()
            }).ToList()
        };
        for (int warmup = 0; warmup < 5; warmup++)
            GC.KeepAlive(WorkspaceLayoutManager.Capture(layout));

        const int iterations = 8;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int iteration = 0; iteration < iterations; iteration++)
            GC.KeepAlive(WorkspaceLayoutManager.Capture(layout));
        long bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;

        WorkspaceLayoutState snapshot = WorkspaceLayoutManager.Capture(layout);
        Assert.HasCount(8, snapshot.Groups);
        Assert.IsTrue(snapshot.Groups.All(group => group.ItemNames.Count == 512));
        TestContext.WriteLine($"8 组 x 512 项工作区快照分配：{bytes} 字节");
        // 固定规模的回归预算，覆盖重复名称索引的开销；不是程序总内存上限。
        Assert.IsLessThan(393_216L, bytes,
            "成员复制应复用去重时的规范名称查找，避免为同一批成员再建索引。");
    }
}
