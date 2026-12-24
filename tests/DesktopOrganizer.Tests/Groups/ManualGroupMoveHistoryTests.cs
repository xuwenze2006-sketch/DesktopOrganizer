using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class ManualGroupMoveHistoryTests
{
    [STATestMethod]
    public void ApplyVirtualGroupDrop_FromFreeIconRecordsMembershipChange()
    {
        using var fixture = new Fixture();
        fixture.AddFree("Moved.txt", 900, 500);
        GroupInfo target = fixture.AddGroup("target", "Existing.txt");
        var searchCache = new DesktopSearchIndexCache();
        Assert.IsEmpty(fixture.RecentMoves(searchCache));
        GroupItemDropResult? result = null;

        var interval = fixture.During(() => result = fixture.Drop("Moved.txt", null, target, 1));

        Assert.IsNotNull(result);
        Assert.IsTrue(result.Applied && result.Changed);
        CollectionAssert.AreEqual(new[] { "Existing.txt", "Moved.txt" }, target.ItemNames);
        Assert.IsTrue(target.ManuallyAssignedItemNames.Contains("Moved.txt"));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        fixture.AssertMoved("Moved.txt", interval);
        fixture.AssertUnchanged("Existing.txt");
        CollectionAssert.AreEqual(new[] { "Moved.txt" }, fixture.RecentMoves(searchCache)
            .Select(item => item.DisplayName).ToArray());
    }

    [STATestMethod]
    public void ApplyVirtualGroupDrop_BetweenGroupsRecordsOnlyMovedItem()
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved.txt", "Kept.txt");
        GroupInfo target = fixture.AddGroup("target", "Existing.txt");
        GroupItemDropResult? result = null;

        var interval = fixture.During(() => result = fixture.Drop("Moved.txt", source, target, 1));

        Assert.IsNotNull(result);
        Assert.IsTrue(result.Applied && result.MovedBetweenGroups);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, source.ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { "Existing.txt", "Moved.txt" }, target.ItemNames);
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        fixture.AssertMoved("Moved.txt", interval);
        fixture.AssertUnchanged("Kept.txt", "Existing.txt");
    }

    [STATestMethod]
    [DataRow(1, false)]
    [DataRow(2, false)]
    [DataRow(3, true)]
    public void ApplyVirtualGroupDrop_SameGroupReorderOrUnchangedPositionKeepsMoveHistory(int boundary, bool reordered)
    {
        using var fixture = new Fixture();
        GroupInfo group = fixture.AddGroup("source", "A.txt", "B.txt", "C.txt");

        GroupItemDropResult result = fixture.Drop("B.txt", group, group, boundary);

        Assert.IsTrue(result.Applied);
        Assert.AreEqual(reordered, result.Changed);
        Assert.IsFalse(result.MovedBetweenGroups);
        CollectionAssert.AreEqual(reordered
            ? new[] { "A.txt", "C.txt", "B.txt" }
            : new[] { "A.txt", "B.txt", "C.txt" }, group.ItemNames);
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("B.txt"));
        fixture.AssertUnchanged("A.txt", "B.txt", "C.txt");
    }

    [STATestMethod]
    public void ApplyVirtualGroupDrop_MissingTargetKeepsMembershipAndMoveHistory()
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved.txt");
        var missingTarget = new GroupInfo { Id = "deleted-target" };

        GroupItemDropResult result = fixture.Drop("Moved.txt", source, missingTarget, 0);

        Assert.IsFalse(result.Applied);
        CollectionAssert.AreEqual(new[] { "Moved.txt" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Moved.txt" }, source.ManuallyAssignedItemNames);
        Assert.IsEmpty(missingTarget.ItemNames);
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        fixture.AssertUnchanged("Moved.txt");
    }

    [STATestMethod]
    public void CommitFreeIconDrop_FromGroupRecordsMembershipChange()
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved.txt", "Kept.txt");
        var position = new IconPosition { X = 900, Y = 500 };
        bool changed = false;

        var interval = fixture.During(() => changed = fixture.Invoke<bool>(
            "CommitFreeIconDrop", "Moved.txt", source, position));

        Assert.IsTrue(changed);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, source.ManuallyAssignedItemNames);
        Assert.AreEqual(900d, fixture.Layout.FreeIcons["Moved.txt"].X);
        Assert.AreEqual(500d, fixture.Layout.FreeIcons["Moved.txt"].Y);
        fixture.AssertMoved("Moved.txt", interval);
        fixture.AssertUnchanged("Kept.txt");
    }

    [STATestMethod]
    public void CommitFreeIconDrop_OnlyCoordinatesChangeKeepsMoveHistory()
    {
        using var fixture = new Fixture();
        fixture.AddFree("Moved.txt", 600, 200);

        bool changed = fixture.Invoke<bool>("CommitFreeIconDrop", "Moved.txt", null,
            new IconPosition { X = 900, Y = 500 });

        Assert.IsTrue(changed);
        Assert.IsEmpty(fixture.Layout.Groups);
        Assert.AreEqual(900d, fixture.Layout.FreeIcons["Moved.txt"].X);
        Assert.AreEqual(500d, fixture.Layout.FreeIcons["Moved.txt"].Y);
        fixture.AssertUnchanged("Moved.txt");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void RemoveAlreadyFreeItem_WithStaleSourceGroupKeepsMoveHistory(bool dragged)
    {
        using var fixture = new Fixture();
        GroupInfo previousSource = fixture.AddGroup("source", "Kept.txt");
        fixture.AddFree("Moved.txt", 600, 200);

        if (dragged)
            fixture.Invoke("CommitFreeIconDrop", "Moved.txt", previousSource,
                new IconPosition { X = 900, Y = 500 });
        else
            fixture.Invoke("RemoveFromGroup", previousSource, "Moved.txt");

        CollectionAssert.AreEqual(new[] { "Kept.txt" }, previousSource.ItemNames);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, previousSource.ManuallyAssignedItemNames);
        Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        fixture.AssertUnchanged("Moved.txt", "Kept.txt");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReleaseFromGroup_RecordsOnlyActuallyReleasedMembers(bool deleteGroup)
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved.txt", "Other.txt");
        fixture.AddFree("AlreadyFree.txt", 900, 500);
        if (deleteGroup)
        {
            // 删除分组只释放当前桌面快照中仍存在的项目。
            source.ItemNames.Add("Missing.txt");
            fixture.Layout.ItemLastMovedUtcTicks["Missing.txt"] = fixture.OldTicks;
        }

        var interval = fixture.During(() => fixture.Release(source, deleteGroup));

        Assert.IsFalse(fixture.Layout.Groups.Any(group => group.ItemNames.Contains("Moved.txt")));
        Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        fixture.AssertMoved("Moved.txt", interval);
        if (deleteGroup)
        {
            Assert.IsFalse(fixture.Layout.Groups.Contains(source));
            Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey("Other.txt"));
            Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Missing.txt"));
            fixture.AssertMoved("Other.txt", interval);
            fixture.AssertUnchanged("Missing.txt");
        }
        else
        {
            CollectionAssert.AreEqual(new[] { "Other.txt" }, source.ItemNames);
            CollectionAssert.AreEqual(new[] { "Other.txt" }, source.ManuallyAssignedItemNames);
            fixture.AssertUnchanged("Other.txt");
        }
        fixture.AssertUnchanged("AlreadyFree.txt");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ReleaseFromGroup_WhenDesktopFullKeepsMembershipAndMoveHistory(bool deleteGroup)
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved.txt", "Other.txt");
        fixture.FillDesktop(source);

        fixture.Release(source, deleteGroup);

        Assert.IsTrue(fixture.Layout.Groups.Contains(source));
        CollectionAssert.AreEqual(new[] { "Moved.txt", "Other.txt" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Moved.txt", "Other.txt" }, source.ManuallyAssignedItemNames);
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved.txt"));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Other.txt"));
        fixture.AssertUnchanged("Moved.txt", "Other.txt", "Blocked-A.txt", "Blocked-B.txt");
        StringAssert.Contains(fixture.Window.StatusText.Text, "没有");
    }

    [STATestMethod]
    public void RemoveSelectedItemsFromGroups_RecordsOnlySelectedGroupedMembers()
    {
        using var fixture = new Fixture();
        GroupInfo first = fixture.AddGroup("first", "Moved-A.txt", "Kept.txt");
        GroupInfo second = fixture.AddGroup("second", "Moved-B.txt");
        fixture.AddFree("AlreadyFree.txt", 900, 500);
        fixture.Selected.UnionWith(["Moved-A.txt", "Moved-B.txt", "AlreadyFree.txt"]);

        var interval = fixture.During(() => fixture.Invoke("RemoveSelectedItemsFromGroups"));

        CollectionAssert.AreEqual(new[] { "Kept.txt" }, first.ItemNames);
        CollectionAssert.AreEqual(new[] { "Kept.txt" }, first.ManuallyAssignedItemNames);
        Assert.IsEmpty(second.ItemNames);
        Assert.IsEmpty(second.ManuallyAssignedItemNames);
        Assert.IsEmpty(fixture.Selected);
        foreach (string name in new[] { "Moved-A.txt", "Moved-B.txt" })
        {
            Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey(name));
            fixture.AssertMoved(name, interval);
        }
        fixture.AssertUnchanged("Kept.txt", "AlreadyFree.txt");
        Assert.AreEqual(900d, fixture.Layout.FreeIcons["AlreadyFree.txt"].X);
        Assert.AreEqual(500d, fixture.Layout.FreeIcons["AlreadyFree.txt"].Y);
    }

    [STATestMethod]
    public void RemoveSelectedItemsFromGroups_WhenDesktopFullKeepsEntireBatchUnchanged()
    {
        using var fixture = new Fixture();
        GroupInfo source = fixture.AddGroup("source", "Moved-A.txt", "Moved-B.txt", "Kept.txt");
        fixture.FillDesktop(source);
        fixture.Selected.UnionWith(["Moved-A.txt", "Moved-B.txt", "Blocked-A.txt"]);

        fixture.Invoke("RemoveSelectedItemsFromGroups");

        CollectionAssert.AreEqual(new[] { "Moved-A.txt", "Moved-B.txt", "Kept.txt" }, source.ItemNames);
        CollectionAssert.AreEqual(new[] { "Moved-A.txt", "Moved-B.txt", "Kept.txt" }, source.ManuallyAssignedItemNames);
        Assert.IsTrue(fixture.Selected.SetEquals(["Moved-A.txt", "Moved-B.txt", "Blocked-A.txt"]));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved-A.txt"));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("Moved-B.txt"));
        fixture.AssertUnchanged("Moved-A.txt", "Moved-B.txt", "Kept.txt", "Blocked-A.txt", "Blocked-B.txt");
        StringAssert.Contains(fixture.Window.StatusText.Text, "没有足够");
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private string Root { get; } = Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests", Guid.NewGuid().ToString("N"));
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public HashSet<string> Selected => Field<HashSet<string>>("_selectedItemNames");
        public long OldTicks { get; } = DateTime.UtcNow.AddDays(-14).Ticks;

        public Fixture()
        {
            Directory.CreateDirectory(Root);
            // 不调用 Show/Loaded；路径、图标加载和剪贴板均与真实桌面隔离。
            Window = new MainWindow(false, _ => { }, new DesktopPathResolver(_ => Root),
                desktopFileClipboard: new UnusedFileClipboard());
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            Set("_desktopItemTypes", new DesktopItemTypeLookup(_ => false, _ => false));
            Set("_desktopSnapshotInitialized", true);
            Set("_isSafeModeActive", true);
            Set("_layoutWriteProtected", true);
            Layout.Groups.Clear();
            Layout.FreeIcons.Clear();
            Layout.FolderPortals.Clear();
            Layout.ItemLastMovedUtcTicks.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Layout.SnapToGrid = false;
            Window.ControlPanel.Visibility = Visibility.Collapsed;
            Window.RecycleBinWidget.Visibility = Visibility.Collapsed;
            SetGeometry(1200, 800);
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!.SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
        }

        public GroupInfo AddGroup(string id, params string[] names)
        {
            var group = new GroupInfo
            {
                Id = id, Name = id, X = 20 + Layout.Groups.Count * 310, Y = 100,
                Width = 220, Height = 200, IsSizeLocked = true,
                ItemNames = names.ToList(), ManuallyAssignedItemNames = names.ToList()
            };
            Layout.Groups.Add(group);
            foreach (string name in names) AddItem(name);
            return group;
        }

        public void AddFree(string name, double x, double y)
        {
            AddItem(name);
            Layout.FreeIcons[name] = new IconPosition { X = x, Y = y };
        }

        private void AddItem(string name)
        {
            Field<Dictionary<string, string>>("_desktopItems")[name] = Path.Combine(Root, name);
            Layout.ItemLastMovedUtcTicks[name] = OldTicks;
        }

        public void FillDesktop(GroupInfo source)
        {
            SetGeometry(180, 90);
            source.X = source.Y = 0;
            source.Width = 180;
            source.Height = 90;
            AddFree("Blocked-A.txt", 0, 0);
            AddFree("Blocked-B.txt", 90, 0);
        }

        private void SetGeometry(double width, double height) => Set("_desktopGeometry", new DesktopGeometry([
            new DesktopMonitorRegion { DeviceName = "TEST", IsPrimary = true,
                Bounds = new Rect(0, 0, width, height), WorkArea = new Rect(0, 0, width, height) }
        ]));

        public GroupItemDropResult Drop(string name, GroupInfo? source, GroupInfo target, int boundary) =>
            Invoke<GroupItemDropResult>("ApplyVirtualGroupDrop", name, source, target, boundary, target.ItemNames.ToArray());

        public void Release(GroupInfo source, bool deleteGroup)
        {
            if (deleteGroup) Invoke("DeleteGroup", source);
            else Invoke("RemoveFromGroup", source, "Moved.txt");
        }

        public (long Before, long After) During(Action action)
        {
            long before = DateTime.UtcNow.Ticks;
            action();
            return (before, DateTime.UtcNow.Ticks);
        }

        public void AssertMoved(string name, (long Before, long After) interval)
        {
            Assert.IsTrue(Layout.ItemLastMovedUtcTicks.TryGetValue(name, out long ticks), name);
            Assert.IsTrue(ticks >= interval.Before && ticks <= interval.After,
                $"{name} 的移动时间应位于实际操作期间，实际 ticks={ticks}，范围={interval.Before}..{interval.After}。");
        }

        public void AssertUnchanged(params string[] names)
        {
            foreach (string name in names) Assert.AreEqual(OldTicks, Layout.ItemLastMovedUtcTicks[name], name);
        }

        public IReadOnlyList<DesktopSearchResult> RecentMoves(DesktopSearchIndexCache cache) =>
            cache.GetOrBuild(Field<Dictionary<string, string>>("_desktopItems"),
                Field<Dictionary<string, DesktopCategoryDefinition>>("_desktopCategories"), Layout)
                .Search(new DesktopSearchRequest(null, DesktopSmartView.RecentlyMoved, DateTimeOffset.UtcNow));

        private T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        private void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public object? Invoke(string name, params object?[] args) =>
            typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);
        public T Invoke<T>(string name, params object?[] args) => (T)Invoke(name, args)!;

        public void Dispose()
        {
            Set("_isClosing", true);
            Window.DisposeFocusCountdown();
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Invoke("CancelScheduledDesktopRefresh");
            Invoke("StopDesktopWatchers");
            Field<RefreshCancellationEpoch>("_refreshCancellationEpoch").Dispose();
            Invoke("StopAsyncIconLoading");
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();

            string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer.Tests")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }

    private sealed class UnusedFileClipboard : IDesktopFileClipboard
    {
        public bool ContainsFiles => false;
        public uint Sequence => throw new AssertFailedException("不应读取真实剪贴板序列。");
        public string[] ReadFiles() => throw new AssertFailedException("不应读取真实剪贴板文件。");
        public void CopyFiles(string[] paths) => throw new AssertFailedException("不应复制真实文件。");
        public void Paste(string targetFolder, IntPtr owner, uint expectedSequence) =>
            throw new AssertFailedException("不应粘贴真实文件。");
    }
}
