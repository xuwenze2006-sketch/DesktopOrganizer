using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxActionIdentityTests
{
    private const string ItemName = "report.txt";
    private const string OriginalIdentity = "volume:original";
    private const string ReplacementIdentity = "volume:replacement";

    [STATestMethod]
    [DataRow("接受建议")]
    [DataRow("留在桌面")]
    [DataRow("以后再说")]
    [DataRow("加入手工分组")]
    public void StaleRowAction_PreservesSameNameReplacementAndRefreshesDisplayedIdentity(string action)
    {
        using var fixture = new Fixture();
        Assert.AreEqual(OriginalIdentity, fixture.Selected.ExpectedIdentity.FileId);

        // 模拟窗口打开后完整扫描发现同名新文件；窗口仍持有旧行快照。
        fixture.Layout.InboxItems[ItemName].Identity.FileId = ReplacementIdentity;
        fixture.Layout.ItemIdentities[ItemName].FileId = ReplacementIdentity;
        string before = JsonSerializer.Serialize(fixture.Layout);

        Click(fixture.Window, action);

        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout),
            "旧行上的操作不得消费、延后或归组后来出现的同名文件。");
        Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[ItemName].ReviewState);
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"), "拒绝过期操作时不应请求保存布局。");
        Assert.AreEqual(ReplacementIdentity, fixture.Selected.ExpectedIdentity.FileId,
            "拒绝后刷新当前行，让下一次显式操作针对用户现在看到的项目。");
        Assert.IsFalse(string.IsNullOrWhiteSpace(fixture.Window.StatusText.Text));
    }

    [STATestMethod]
    [DataRow("接受建议")]
    [DataRow("留在桌面")]
    [DataRow("以后再说")]
    [DataRow("加入手工分组")]
    public void CurrentRowAction_AppliesRequestedOrganizationChange(string action)
    {
        using var fixture = new Fixture();

        Click(fixture.Window, action);

        Assert.IsTrue(fixture.Field<bool>("_layoutDirty"), "有效操作仍应请求保存布局。");
        Assert.AreEqual(OriginalIdentity, fixture.Layout.ItemIdentities[ItemName].FileId);
        CollectionAssert.AreEqual(new[] { "已保存" }, fixture.Layout.ItemTags[ItemName]);
        if (action == "以后再说")
        {
            Assert.AreEqual(InboxReviewState.Deferred, fixture.Layout.InboxItems[ItemName].ReviewState);
            Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey(ItemName));
            Assert.IsTrue(fixture.Layout.Groups.All(group => !group.ItemNames.Contains(ItemName)));
        }
        else
        {
            Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey(ItemName));
            if (action == "留在桌面")
            {
                Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey(ItemName));
                Assert.IsTrue(fixture.Layout.Groups.All(group => !group.ItemNames.Contains(ItemName)));
            }
            else
            {
                string groupId = action == "接受建议" ? "documents" : "manual";
                GroupInfo target = fixture.Layout.Groups.Single(group => group.Id == groupId);
                CollectionAssert.AreEqual(new[] { ItemName }, target.ItemNames);
                Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey(ItemName));
                Assert.IsTrue(fixture.Layout.ItemLastMovedUtcTicks.ContainsKey(ItemName));
                if (action == "加入手工分组")
                {
                    CollectionAssert.AreEqual(new[] { ItemName }, target.ManuallyAssignedItemNames);
                }
            }
        }
    }

    [STATestMethod]
    public void BatchAccept_StaleRowPreservesReplacementAndRefreshesDisplayedIdentity()
    {
        using var fixture = new Fixture();
        Assert.AreEqual(OriginalIdentity, fixture.Row(ItemName).ExpectedIdentity.FileId);
        fixture.ReplaceOriginalItem();
        string before = JsonSerializer.Serialize(fixture.Layout);

        ClickAcceptAll(fixture.Window);

        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout),
            "旧列表上的批量接受不得消费或归组后来出现的同名文件。");
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[ItemName].ReviewState);
        Assert.AreEqual(ReplacementIdentity, fixture.Row(ItemName).ExpectedIdentity.FileId,
            "拒绝旧身份后应显示新身份，供下一次显式操作确认。");
        Assert.IsFalse(string.IsNullOrWhiteSpace(fixture.Window.StatusText.Text));
    }

    [STATestMethod]
    public void BatchAccept_MixedRowsAppliesOnlyCurrentVisibleReliableUnprotectedItems()
    {
        using var fixture = new Fixture();
        const string ready = "ready.txt";
        const string uncertain = "uncertain.txt";
        const string protectedName = "protected.txt";
        const string deferred = "later.txt";
        const string unseen = "arrived.txt";
        fixture.AddInboxItem(ready, "volume:ready");
        fixture.AddInboxItem(uncertain, "volume:uncertain").Reliability = ClassificationReliability.Conservative;
        fixture.AddInboxItem(protectedName, "volume:protected");
        fixture.AddInboxItem(deferred, "volume:deferred").ReviewState = InboxReviewState.Deferred;
        GroupInfo manual = fixture.Layout.Groups.Single(group => group.Id == "manual");
        manual.ItemNames.Add(protectedName);
        manual.ManuallyAssignedItemNames.Add(protectedName);
        fixture.Layout.FreeIcons.Remove(protectedName);
        fixture.RefreshRows();
        Assert.AreEqual(OriginalIdentity, fixture.Row(ItemName).ExpectedIdentity.FileId);

        fixture.ReplaceOriginalItem();
        fixture.AddInboxItem(unseen, "volume:arrived");
        Assert.IsFalse(fixture.Window.InboxList.Items.Cast<InboxListItemView>()
            .Any(row => row.DisplayName == unseen), "新项目尚未出现在用户看到的旧列表中。");
        string[] survivors = [ItemName, uncertain, protectedName, deferred, unseen];
        var beforeEntries = survivors.ToDictionary(name => name,
            name => JsonSerializer.Serialize(fixture.Layout.InboxItems[name]));

        ClickAcceptAll(fixture.Window);

        CollectionAssert.AreEquivalent(survivors, fixture.Layout.InboxItems.Keys.ToArray());
        foreach (string name in survivors)
        {
            Assert.AreEqual(beforeEntries[name], JsonSerializer.Serialize(fixture.Layout.InboxItems[name]), name);
            CollectionAssert.AreEqual(new[] { "已保存" }, fixture.Layout.ItemTags[name], name);
        }
        GroupInfo target = fixture.Layout.Groups.Single(group => group.Id == "documents");
        CollectionAssert.AreEqual(new[] { ready }, target.ItemNames);
        CollectionAssert.AreEqual(new[] { protectedName }, manual.ItemNames);
        CollectionAssert.AreEqual(new[] { protectedName }, manual.ManuallyAssignedItemNames);
        CollectionAssert.AreEquivalent(new[] { ItemName, uncertain, deferred, unseen }, fixture.Layout.FreeIcons.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { ready }, fixture.Layout.ItemLastMovedUtcTicks.Keys.ToArray());
        Assert.IsTrue(fixture.Field<bool>("_layoutDirty"));
        Assert.AreEqual(ReplacementIdentity, fixture.Row(ItemName).ExpectedIdentity.FileId);
        Assert.AreEqual("volume:arrived", fixture.Row(unseen).ExpectedIdentity.FileId);
    }

    [STATestMethod]
    public void BatchAccept_AfterStaleRowsRefreshSecondClickAcceptsReplacement()
    {
        using var fixture = new Fixture();
        fixture.ReplaceOriginalItem();

        ClickAcceptAll(fixture.Window);

        Assert.IsTrue(fixture.Layout.InboxItems.ContainsKey(ItemName),
            "首次操作仅刷新旧行，替换项须等待用户再次确认。");
        Assert.AreEqual(ReplacementIdentity, fixture.Row(ItemName).ExpectedIdentity.FileId);

        ClickAcceptAll(fixture.Window);

        Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey(ItemName));
        Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey(ItemName));
        CollectionAssert.AreEqual(new[] { ItemName },
            fixture.Layout.Groups.Single(group => group.Id == "documents").ItemNames);
        Assert.AreEqual(ReplacementIdentity, fixture.Layout.ItemIdentities[ItemName].FileId);
        CollectionAssert.AreEqual(new[] { "已保存" }, fixture.Layout.ItemTags[ItemName]);
        Assert.IsTrue(fixture.Layout.ItemLastMovedUtcTicks.ContainsKey(ItemName));
        Assert.IsTrue(fixture.Field<bool>("_layoutDirty"));
        Assert.AreEqual(0, fixture.Window.InboxList.Items.Count);
    }

    private static void ClickAcceptAll(InboxWindow window)
    {
        Assert.IsTrue(window.AcceptAllReliableButton.IsEnabled,
            "回归必须通过当前可用的批量按钮入口。");
        window.AcceptAllReliableButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static void Click(InboxWindow window, string content)
    {
        Button button = Buttons(window).Single(candidate => Equals(candidate.Content, content));
        Assert.IsTrue(button.IsEnabled, "回归必须通过当前可用的窗口按钮入口。");
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }

    private static IEnumerable<Button> Buttons(DependencyObject root)
    {
        if (root is Button button)
        {
            yield return button;
        }
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            foreach (Button descendant in Buttons(child))
            {
                yield return descendant;
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        public MainWindow Main { get; }
        public AppLayoutData Layout { get; }
        public InboxWindow Window { get; }
        public InboxListItemView Selected => (InboxListItemView)Window.InboxList.SelectedItem;

        public Fixture()
        {
            Main = new MainWindow(startQuietly: false, backgroundLayoutWriter: _ => { });
            Set("_layoutWriteProtected", true);
            Assert.IsFalse(Field<bool>("_desktopSnapshotInitialized"));
            Layout = Field<AppLayoutData>("_appLayout");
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
            Layout.InboxItems[ItemName] = new InboxItemInfo
            {
                Identity = Identity(),
                DetectedUtc = DateTime.UnixEpoch,
                UpdatedUtc = DateTime.UnixEpoch,
                ReviewState = InboxReviewState.Pending,
                Reliability = ClassificationReliability.Reliable,
                SuggestedCategoryKey = "documents",
                SuggestedCategoryName = "文档",
                SuggestedCategoryOrder = 40,
                MatchReason = "扩展名 .txt"
            };
            Layout.ItemIdentities[ItemName] = Identity();
            Layout.ItemTags[ItemName] = ["已保存"];
            Layout.FreeIcons[ItemName] = new IconPosition { X = 600, Y = 80 };
            Layout.Groups.Add(new GroupInfo
            {
                Id = "documents", Name = "文档", IsAutoCategory = true,
                AutoCategoryKey = "documents", IsSizeLocked = true
            });
            Layout.Groups.Add(new GroupInfo
            {
                Id = "manual", Name = "手工分组", IsSizeLocked = true
            });
            Window = new InboxWindow(Main);
            Assert.IsFalse(Field<bool>("_layoutDirty"));
        }

        public InboxListItemView Row(string name) => Window.InboxList.Items
            .Cast<InboxListItemView>().Single(row => row.DisplayName == name);

        public void ReplaceOriginalItem()
        {
            Layout.InboxItems[ItemName].Identity.FileId = ReplacementIdentity;
            Layout.ItemIdentities[ItemName].FileId = ReplacementIdentity;
            Assert.AreEqual(OriginalIdentity, Row(ItemName).ExpectedIdentity.FileId,
                "模型身份更新不能同时改写窗口的旧行快照。");
        }

        public InboxItemInfo AddInboxItem(string name, string fileId)
        {
            var entry = new InboxItemInfo
            {
                Identity = Identity(name, fileId),
                DetectedUtc = DateTime.UnixEpoch,
                UpdatedUtc = DateTime.UnixEpoch,
                ReviewState = InboxReviewState.Pending,
                Reliability = ClassificationReliability.Reliable,
                SuggestedCategoryKey = "documents",
                SuggestedCategoryName = "文档",
                SuggestedCategoryOrder = 40,
                MatchReason = "扩展名 .txt"
            };
            Layout.InboxItems[name] = entry;
            Layout.ItemIdentities[name] = Identity(name, fileId);
            Layout.ItemTags[name] = ["已保存"];
            Layout.FreeIcons[name] = new IconPosition { X = 600, Y = 80 + Layout.FreeIcons.Count * 90 };
            return entry;
        }

        public void RefreshRows() => typeof(InboxWindow).GetMethod("Refresh", PrivateInstance)!
            .Invoke(Window, [null, null, null]);

        private static DesktopItemIdentityInfo Identity(string name = ItemName, string fileId = OriginalIdentity) => new()
        {
            LastKnownPath = $@"C:\Desktop\{name}",
            FileId = fileId,
            CreationTimeUtcTicks = DateTime.UnixEpoch.Ticks
        };

        public T Field<T>(string name) =>
            (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Main)!;

        private void Set(string name, object value) =>
            typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Main, value);

        public void Dispose()
        {
            // 窗口始终不 Show/Close，避免触发真实加载、桌面宿主和退出持久化路径。
            Set("_isClosing", true);
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
        }
    }
}
