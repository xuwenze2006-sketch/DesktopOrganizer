using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Text.Json;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxBatchManualGroupTests
{
    [STATestMethod]
    [DataRow("current")]
    [DataRow("inbox")]
    [DataRow("both")]
    [DataRow("missing-inbox")]
    [DataRow("missing-current")]
    public void BatchMove_MixedIdentitiesMovesOnlyCurrentSelectedRows(string changed)
    {
        using var fixture = new Fixture();
        fixture.Add("ready.txt");
        fixture.Add("stale.txt");
        fixture.Add("unselected.txt");
        InboxListItemView[] selected = fixture.Rows("ready.txt", "stale.txt");
        if (changed is "current" or "both") fixture.Layout.ItemIdentities["stale.txt"].FileId = "replacement";
        if (changed is "inbox" or "both") fixture.Layout.InboxItems["stale.txt"].Identity.FileId = "replacement";
        if (changed == "missing-inbox") fixture.Layout.InboxItems.Remove("stale.txt");
        if (changed == "missing-current") fixture.Layout.ItemIdentities.Remove("stale.txt");
        string staleBefore = fixture.ItemState("stale.txt");
        string unselectedBefore = fixture.ItemState("unselected.txt");

        bool moved = fixture.Move(selected, "manual", out string message);

        Assert.IsTrue(moved);
        CollectionAssert.AreEqual(new[] { "ready.txt" }, fixture.Target.ItemNames);
        CollectionAssert.AreEqual(new[] { "ready.txt" }, fixture.Target.ManuallyAssignedItemNames);
        Assert.AreEqual(staleBefore, fixture.ItemState("stale.txt"));
        Assert.AreEqual(unselectedBefore, fixture.ItemState("unselected.txt"));
        Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey("ready.txt"));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey("ready.txt"));
        Assert.IsFalse(fixture.Layout.AutoClassificationOriginalPositions.ContainsKey("ready.txt"));
        CollectionAssert.AreEqual(new[] { "保留标签" }, fixture.Layout.ItemTags["ready.txt"]);
        Assert.IsTrue(fixture.Layout.ItemLastMovedUtcTicks["ready.txt"] > fixture.OldTicks);
        StringAssert.Contains(message, "1 项");
        StringAssert.Contains(message, "跳过 1");
        Assert.AreEqual(message, fixture.Window.StatusText.Text);
    }

    [STATestMethod]
    public void BatchMove_DeduplicatesNamesAndAllowsExplicitUnreliableDeferredAndProtectedRows()
    {
        using var fixture = new Fixture();
        fixture.Add("uncertain.txt").Reliability = ClassificationReliability.Conservative;
        fixture.Add("later.txt").ReviewState = InboxReviewState.Deferred;
        fixture.Add("protected.txt");
        var previous = new GroupInfo
        {
            Id = "previous", Name = "旧手工分组", IsSizeLocked = true,
            ItemNames = ["protected.txt"], ManuallyAssignedItemNames = ["protected.txt"]
        };
        fixture.Layout.Groups.Add(previous);
        InboxListItemView[] rows = fixture.Rows("uncertain.txt", "later.txt", "protected.txt");
        InboxListItemView duplicate = rows[0] with { DisplayName = "UNCERTAIN.TXT" };

        bool moved = fixture.Move([rows[0], duplicate, rows[1], rows[2], rows[2]], "MANUAL", out string message);

        Assert.IsTrue(moved);
        CollectionAssert.AreEqual(new[] { "uncertain.txt", "later.txt", "protected.txt" }, fixture.Target.ItemNames);
        CollectionAssert.AreEqual(fixture.Target.ItemNames, fixture.Target.ManuallyAssignedItemNames);
        Assert.AreEqual(GroupSortMode.Custom, fixture.Target.SortMode);
        Assert.HasCount(0, previous.ItemNames);
        Assert.HasCount(0, previous.ManuallyAssignedItemNames);
        Assert.HasCount(0, fixture.Layout.InboxItems);
        Assert.HasCount(0, fixture.Layout.FreeIcons);
        Assert.HasCount(0, fixture.Layout.AutoClassificationOriginalPositions);
        Assert.HasCount(3, fixture.Layout.ItemLastMovedUtcTicks);
        foreach (string name in fixture.Target.ItemNames)
            CollectionAssert.AreEqual(new[] { "保留标签" }, fixture.Layout.ItemTags[name]);
        StringAssert.Contains(message, "3 项");
        StringAssert.Contains(message, "跳过 0");
    }

    [STATestMethod]
    [DataRow("missing")]
    [DataRow("automatic")]
    [DataRow("rule")]
    public void BatchMove_InvalidTargetRejectsTheEntireBatch(string target)
    {
        using var fixture = new Fixture();
        fixture.Add("first.txt");
        fixture.Add("second.txt");
        fixture.Layout.Groups.Add(new GroupInfo { Id = "automatic", Name = "自动", IsAutoCategory = true });
        fixture.Layout.Groups.Add(new GroupInfo { Id = "rule", Name = "规则", UserRuleId = "rule-id" });
        string before = JsonSerializer.Serialize(fixture.Layout);

        bool moved = fixture.Move(fixture.Rows("first.txt", "second.txt"), target, out string message);

        Assert.IsFalse(moved);
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        Assert.IsFalse(fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.IsFalse(string.IsNullOrWhiteSpace(message));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void BatchMove_NoCurrentRowsDoesNotChangeLayoutOrUndo(bool empty)
    {
        using var fixture = new Fixture();
        fixture.Add("stale.txt");
        InboxListItemView[] rows = empty ? [] : fixture.Rows("stale.txt");
        fixture.Layout.ItemIdentities["stale.txt"].FileId = "replacement";
        fixture.Window.UndoSmartLayoutButton.IsEnabled = true;
        string before = JsonSerializer.Serialize(fixture.Layout);

        bool moved = fixture.Move(rows, "manual", out string message);

        Assert.IsFalse(moved);
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.IsTrue(fixture.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        Assert.IsFalse(fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.IsFalse(string.IsNullOrWhiteSpace(message));
    }

    [STATestMethod]
    public void BatchMove_FinalizesAllItemsAndPreservesLockedGroupSize()
    {
        using var fixture = new Fixture();
        fixture.Target.IsSizeLocked = false;
        fixture.Target.Width = 190;
        fixture.Target.Height = 134;
        var locked = new GroupInfo { Id = "locked", Name = "锁定", Width = 417, Height = 319, IsSizeLocked = true };
        fixture.Layout.Groups.Add(locked);
        fixture.Add("one.txt");
        fixture.Add("two.txt");
        fixture.Add("three.txt");
        fixture.Window.UndoSmartLayoutButton.IsEnabled = true;

        Assert.IsTrue(fixture.Move(fixture.Rows("one.txt", "two.txt", "three.txt"), "manual", out _));

        Assert.IsTrue(fixture.Target.Width > 220, "应以整批的三项内容调整目标宽度。");
        Assert.AreEqual(417d, locked.Width);
        Assert.AreEqual(319d, locked.Height);
        Assert.IsFalse(fixture.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.IsTrue(fixture.Field<bool>("_layoutDirty"));
        Assert.AreEqual("待整理", fixture.Window.InboxButton.Content);
    }

    private static MethodInfo? BatchMethod() => typeof(MainWindow).GetMethod(
        "TryMoveInboxItemsToManualGroup", BindingFlags.Instance | BindingFlags.NonPublic);

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        public MainWindow Window { get; } = new(false, backgroundLayoutWriter: _ => { });
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public GroupInfo Target { get; }
        public long OldTicks { get; } = DateTime.UnixEpoch.Ticks;

        public Fixture()
        {
            Set("_layoutWriteProtected", true);
            Assert.IsFalse(Field<bool>("_desktopSnapshotInitialized"));
            Layout.InboxItems.Clear();
            Layout.ItemIdentities.Clear();
            Layout.ItemTags.Clear();
            Layout.ItemFirstSeenUtcTicks.Clear();
            Layout.ItemLastMovedUtcTicks.Clear();
            Layout.FreeIcons.Clear();
            Layout.AutoClassificationOriginalPositions.Clear();
            Layout.Groups.Clear();
            Layout.FolderPortals.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Target = new GroupInfo { Id = "manual", Name = "目标手工分组", IsSizeLocked = true };
            Layout.Groups.Add(Target);
        }

        public InboxItemInfo Add(string name)
        {
            DesktopItemIdentityInfo Identity() => new()
            {
                LastKnownPath = $@"C:\Desktop\{name}", FileId = name,
                CreationTimeUtcTicks = DateTime.UnixEpoch.Ticks
            };
            var entry = new InboxItemInfo
            {
                Identity = Identity(), DetectedUtc = DateTime.UnixEpoch,
                UpdatedUtc = DateTime.UnixEpoch, ReviewState = InboxReviewState.Pending,
                Reliability = ClassificationReliability.Reliable
            };
            Layout.InboxItems[name] = entry;
            Layout.ItemIdentities[name] = Identity();
            Layout.ItemTags[name] = ["保留标签"];
            Layout.ItemLastMovedUtcTicks[name] = OldTicks;
            Layout.FreeIcons[name] = new IconPosition { X = 600, Y = 80 };
            Layout.AutoClassificationOriginalPositions[name] = new IconPosition { X = 400, Y = 100 };
            return entry;
        }

        public InboxListItemView[] Rows(params string[] names) => names
            .Select(name => Window.GetInboxItems().Single(row => row.DisplayName == name)).ToArray();

        public string ItemState(string name) => JsonSerializer.Serialize(new
        {
            Inbox = Layout.InboxItems.GetValueOrDefault(name),
            Identity = Layout.ItemIdentities.GetValueOrDefault(name),
            Tags = Layout.ItemTags.GetValueOrDefault(name),
            LastMoved = Layout.ItemLastMovedUtcTicks.GetValueOrDefault(name),
            Free = Layout.FreeIcons.GetValueOrDefault(name),
            Original = Layout.AutoClassificationOriginalPositions.GetValueOrDefault(name)
        });

        public bool Move(IReadOnlyList<InboxListItemView> rows, string target, out string message)
        {
            MethodInfo? method = BatchMethod();
            Assert.IsNotNull(method, "缺少带行身份快照的批量手工移入入口。");
            object?[] arguments = [rows, target, null];
            bool result = (bool)method.Invoke(Window, arguments)!;
            message = (string)arguments[2]!;
            return result;
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        private void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);

        public void Dispose()
        {
            // 不 Show/Close，也不触发加载用户布局和退出落盘。
            Set("_isClosing", true);
            Window.DisposeFocusCountdown();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance)
                         .Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
        }
    }
}
