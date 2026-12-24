using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxBatchSelectionTests
{
    [STATestMethod]
    public void MultipleSelection_ExposesBatchTargetAndDisablesSingleItemActions()
    {
        using var fixture = new Fixture();
        Assert.AreEqual(SelectionMode.Extended, fixture.Window.InboxList.SelectionMode);
        fixture.Select(0, 1);
        Assert.IsFalse(fixture.Window.TagEditorBox.IsEnabled);
        Assert.IsFalse(fixture.Window.SaveTagsButton.IsEnabled);
        Assert.IsFalse(fixture.Window.AcceptButton.IsEnabled);
        Assert.IsFalse(fixture.Button("LeaveButton").IsEnabled);
        Assert.IsFalse(fixture.Button("DeferButton").IsEnabled);
        Assert.IsTrue(fixture.Button("MoveToManualGroupButton").IsEnabled);
        StringAssert.Contains(fixture.Button("MoveToManualGroupButton").Content.ToString()!, "2");
    }

    [STATestMethod]
    public void BatchMove_OnlySelectedRowsAreGroupedAndNextRowRemainsReady()
    {
        using var fixture = new Fixture();
        Assert.AreEqual(SelectionMode.Extended, fixture.Window.InboxList.SelectionMode);
        fixture.Select(0, 1);
        fixture.Click("MoveToManualGroupButton");
        CollectionAssert.AreEqual(new[] { "first.txt", "second.txt" }, fixture.Group.ItemNames);
        CollectionAssert.AreEqual(new[] { "third.txt", "fourth.txt" }, fixture.Layout.InboxItems.Keys.ToArray());
        Assert.AreEqual("third.txt", ((InboxListItemView)fixture.Window.InboxList.SelectedItem).DisplayName);
        Assert.AreEqual(1, fixture.Window.InboxList.SelectedItems.Count);
        Assert.IsTrue(fixture.Window.TagEditorBox.IsEnabled);
    }

    [STATestMethod]
    [DataRow("Add")]
    [DataRow("Clear")]
    [DataRow("SelectAll")]
    public void UnsavedTags_BlockEverySelectionChangeWithoutLosingDraft(string change)
    {
        using var fixture = new Fixture();
        Assert.AreEqual(SelectionMode.Extended, fixture.Window.InboxList.SelectionMode);
        fixture.Window.TagEditorBox.Text = "未保存草稿";
        if (change == "Add") fixture.Window.InboxList.SelectedItems.Add(fixture.Window.InboxList.Items[1]);
        else if (change == "Clear") fixture.Window.InboxList.SelectedItems.Clear();
        else fixture.Window.InboxList.SelectAll();
        Assert.AreEqual(1, fixture.Window.InboxList.SelectedItems.Count);
        Assert.AreEqual("first.txt", ((InboxListItemView)fixture.Window.InboxList.SelectedItem).DisplayName);
        Assert.AreEqual("未保存草稿", fixture.Window.TagEditorBox.Text);
        StringAssert.Contains(fixture.Window.StatusText.Text, "标签尚未保存");
        Assert.AreEqual(4, fixture.Layout.InboxItems.Count);
    }

    [STATestMethod]
    public void BatchMove_UsesDisplayedOrderInsteadOfControlClickOrder()
    {
        using var fixture = new Fixture();
        fixture.Select(2, 0);
        fixture.Click("MoveToManualGroupButton");
        CollectionAssert.AreEqual(new[] { "first.txt", "third.txt" }, fixture.Group.ItemNames);
    }

    [STATestMethod]
    public void PartialBatch_KeepsSkippedSelectionWithRefreshedIdentityAndChosenGroup()
    {
        using var fixture = new Fixture();
        fixture.Select(0, 1);
        fixture.Layout.InboxItems["first.txt"].Identity.FileId = "replacement";
        fixture.Layout.ItemIdentities["first.txt"].FileId = "replacement";
        fixture.Click("MoveToManualGroupButton");
        CollectionAssert.AreEqual(new[] { "second.txt" }, fixture.Group.ItemNames);
        Assert.AreEqual(1, fixture.Window.InboxList.SelectedItems.Count);
        var selected = (InboxListItemView)fixture.Window.InboxList.SelectedItem;
        Assert.AreEqual("first.txt", selected.DisplayName);
        Assert.AreEqual("replacement", selected.ExpectedIdentity.FileId);
        Assert.AreEqual("manual", ((ManualGroupChoice)fixture.Window.ManualGroupSelector.SelectedItem).Id);
        StringAssert.Contains(fixture.Window.StatusText.Text, "跳过 1");
        foreach (string name in new[] { "first.txt", "second.txt", "third.txt", "fourth.txt" })
            Assert.AreEqual(1, fixture.Layout.ItemTags[name].Count);
    }

    [STATestMethod]
    public void DeletedTarget_KeepsMultipleSelectionAndDoesNotModifyLayout()
    {
        using var fixture = new Fixture();
        fixture.Select(0, 2);
        fixture.Layout.Groups.Clear();
        string before = JsonSerializer.Serialize(fixture.Layout);
        fixture.Click("MoveToManualGroupButton");
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.AreEqual(2, fixture.Window.InboxList.SelectedItems.Count);
        Assert.IsFalse(fixture.Button("MoveToManualGroupButton").IsEnabled);
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
    }

    [STATestMethod]
    public void MultiSelection_QueuedSingleActionsCannotAffectOneArbitraryItem()
    {
        using var fixture = new Fixture();
        fixture.Select(0, 1);
        string before = JsonSerializer.Serialize(fixture.Layout);
        foreach (string name in new[] { "AcceptButton", "LeaveButton", "DeferButton", "SaveTagsButton" })
            fixture.Click(name);
        foreach (InboxKeyboardAction action in new[] { InboxKeyboardAction.AcceptSuggestion, InboxKeyboardAction.LeaveOnDesktop, InboxKeyboardAction.Defer })
        {
            bool handled = (bool)typeof(InboxWindow).GetMethod("TryExecuteKeyboardAction", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(fixture.Window, [action])!;
            Assert.IsFalse(handled);
        }
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.AreEqual(2, fixture.Window.InboxList.SelectedItems.Count);
    }

    [STATestMethod]
    public void ReturningToSingleSelection_LoadsItsOwnTagsAndReenablesActions()
    {
        using var fixture = new Fixture();
        fixture.Select(0, 1);
        fixture.Window.InboxList.SelectedItems.Remove(fixture.Window.InboxList.Items[0]);
        Assert.AreEqual("标签1", fixture.Window.TagEditorBox.Text);
        Assert.IsTrue(fixture.Window.TagEditorBox.IsEnabled);
        Assert.IsTrue(fixture.Button("LeaveButton").IsEnabled);
        fixture.Window.TagEditorBox.Text = "修改标签";
        fixture.Click("MoveToManualGroupButton");
        Assert.AreEqual(4, fixture.Layout.InboxItems.Count);
        Assert.AreEqual("修改标签", fixture.Window.TagEditorBox.Text);
        fixture.Click("DiscardTagsButton");
        Assert.AreEqual("标签1", fixture.Window.TagEditorBox.Text);
        fixture.Select(1, 2);
        Assert.AreEqual(2, fixture.Window.InboxList.SelectedItems.Count);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AcceptAllReliable_PreservesEveryUnprocessedSelectedRow(bool noneCanBeAccepted)
    {
        using var fixture = new Fixture();
        foreach (InboxItemInfo item in fixture.Layout.InboxItems.Values)
        {
            item.SuggestedCategoryKey = "documents";
            item.SuggestedCategoryName = "文档";
        }
        fixture.Layout.InboxItems["first.txt"].ReviewState = InboxReviewState.Deferred;
        fixture.Layout.InboxItems["second.txt"].ReviewState = InboxReviewState.Deferred;
        fixture.Refresh();
        fixture.Select(2, 3); // 延后项目排在待处理之后。
        Assert.IsTrue(fixture.Window.AcceptAllReliableButton.IsEnabled);
        if (noneCanBeAccepted)
        {
            foreach (string name in new[] { "third.txt", "fourth.txt" })
            {
                fixture.Layout.InboxItems[name].Identity.FileId = "replacement";
                fixture.Layout.ItemIdentities[name].FileId = "replacement";
            }
        }
        fixture.Click("AcceptAllReliableButton");
        CollectionAssert.AreEquivalent(new[] { "first.txt", "second.txt" },
            fixture.Window.InboxList.SelectedItems.Cast<InboxListItemView>().Select(item => item.DisplayName).ToArray());
        Assert.AreEqual(noneCanBeAccepted ? 4 : 2, fixture.Layout.InboxItems.Count);
        Assert.IsFalse(fixture.Window.TagEditorBox.IsEnabled);
    }

    [STATestMethod]
    public void EmptySelection_DisablesAllSelectedItemActions()
    {
        using var fixture = new Fixture();
        fixture.Select();
        foreach (string name in new[] { "AcceptButton", "LeaveButton", "DeferButton", "SaveTagsButton", "MoveToManualGroupButton" })
            Assert.IsFalse(fixture.Button(name).IsEnabled, name);
        Assert.IsFalse(fixture.Window.TagEditorBox.IsEnabled);
    }

    [STATestMethod]
    [DataRow(640d)]
    [DataRow(760d)]
    public void BatchControlsAndList_RemainUsableAtSupportedMinimumSize(double width)
    {
        using var fixture = new Fixture();
        fixture.Window.InboxList.SelectAll();
        var root = (Grid)fixture.Window.Content;
        fixture.Window.Content = null;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        root.Measure(new Size(width - 16, 430));
        root.Arrange(new Rect(0, 0, width - 16, 430));
        root.UpdateLayout();
        Button button = fixture.Button("MoveToManualGroupButton");
        Rect bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize));
        Assert.IsTrue(new Rect(root.RenderSize).Contains(bounds), $"{width}: {bounds}");
        Assert.IsTrue(fixture.Window.InboxList.ActualHeight >= 80, $"列表过矮：{fixture.Window.InboxList.ActualHeight}");
        Assert.IsTrue(button.ActualWidth >= button.DesiredSize.Width);
    }

    private sealed class Fixture : IDisposable
    {
        public MainWindow Main { get; }
        public AppLayoutData Layout { get; }
        public InboxWindow Window { get; }
        public GroupInfo Group { get; }
        private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;

        public Fixture()
        {
            Main = new MainWindow(false, backgroundLayoutWriter: _ => { });
            Layout = Field<AppLayoutData>("_appLayout");
            Layout.InboxItems.Clear();
            Layout.Groups.Clear();
            Group = new GroupInfo { Id = "manual", Name = "课程资料", IsSizeLocked = true };
            Layout.Groups.Add(Group);
            string[] names = ["first.txt", "second.txt", "third.txt", "fourth.txt"];
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                Layout.InboxItems[name] = new InboxItemInfo
                {
                    Identity = Identity(name), DetectedUtc = DateTime.UnixEpoch.AddSeconds(i),
                    Reliability = ClassificationReliability.Reliable, ReviewState = InboxReviewState.Pending
                };
                Layout.ItemIdentities[name] = Identity(name);
                Layout.ItemTags[name] = [$"标签{i}"];
                Layout.FreeIcons[name] = new IconPosition { X = i * 80, Y = 20 };
            }
            Window = new InboxWindow(Main);
        }

        private static DesktopItemIdentityInfo Identity(string name) => new() { LastKnownPath = $@"C:\OfflineFixture\{name}", FileId = name };
        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Main)!;
        public Button Button(string name) => Window.FindName(name) as Button ?? throw new AssertFailedException($"缺少按钮 {name}");
        public void Refresh() => typeof(InboxWindow).GetMethod("Refresh", PrivateInstance)!.Invoke(Window, [null, null, null]);
        public void Click(string name) => Button(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        public void Select(params int[] indexes)
        {
            Window.InboxList.SelectedItems.Clear();
            foreach (int index in indexes) Window.InboxList.SelectedItems.Add(Window.InboxList.Items[index]);
        }
        public void Dispose()
        {
            typeof(MainWindow).GetField("_isClosing", PrivateInstance)!.SetValue(Main, true);
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
        }
    }
}
