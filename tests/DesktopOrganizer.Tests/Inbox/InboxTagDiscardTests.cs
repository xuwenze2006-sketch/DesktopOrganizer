using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxTagDiscardTests
{
    [STATestMethod]
    [DataRow("临时标签")]
    [DataRow("")]
    public void DiscardDraft_RestoresSavedTagsAndAllowsNextItem(string draft)
    {
        var (main, layout, window) = Fixture();
        Button discard = DiscardButton(window);
        Assert.IsFalse(discard.IsEnabled);
        window.TagEditorBox.Text = draft;
        Assert.IsTrue(discard.IsEnabled);
        window.InboxList.SelectedIndex = 1;
        Assert.AreEqual("first.txt", Selected(window).DisplayName);

        discard.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.AreEqual("已保存", window.TagEditorBox.Text);
        Assert.IsFalse(discard.IsEnabled);
        CollectionAssert.AreEqual(new[] { "已保存" }, layout.ItemTags["first.txt"]);
        Assert.AreEqual(2, layout.InboxItems.Count);
        Assert.IsFalse(Field<bool>(main, "_layoutDirty"));
        window.InboxList.SelectedIndex = 1;
        Assert.AreEqual("second.txt", Selected(window).DisplayName);
        Assert.AreEqual("第二项", window.TagEditorBox.Text);
        Assert.IsFalse(discard.IsEnabled);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FailedSave_ThenDiscardRecoversCurrentItemOrNextItem(bool removed)
    {
        var (main, layout, window) = Fixture();
        window.TagEditorBox.Text = "保留到主动放弃的草稿";
        if (removed)
        {
            layout.InboxItems.Remove("first.txt");
            layout.ItemIdentities.Remove("first.txt");
            layout.ItemTags.Remove("first.txt");
        }
        else
        {
            layout.InboxItems["first.txt"].Identity.FileId = "replacement";
            layout.ItemIdentities["first.txt"].FileId = "replacement";
            layout.ItemTags["first.txt"] = ["最新标签"];
        }
        window.SaveTagsButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.AreEqual("保留到主动放弃的草稿", window.TagEditorBox.Text);
        StringAssert.Contains(window.StatusText.Text, "未修改标签");

        DiscardButton(window).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.AreEqual(removed ? "second.txt" : "first.txt", Selected(window).DisplayName);
        Assert.AreEqual(removed ? "第二项" : "最新标签", window.TagEditorBox.Text);
        if (!removed) Assert.AreEqual("replacement", Selected(window).ExpectedIdentity.FileId);
        Assert.AreEqual(removed ? 1 : 2, layout.InboxItems.Count);
        Assert.IsFalse(DiscardButton(window).IsEnabled);
        Assert.IsFalse(Field<bool>(main, "_layoutDirty"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void DiscardAfterMultipleItemsDisappear_SelectsNearestSurvivor(bool removedAllFollowing)
    {
        var (main, layout, window) = Fixture(itemCount: 4);
        window.InboxList.SelectedIndex = 1;
        window.TagEditorBox.Text = "未保存草稿";
        string[] removedNames = removedAllFollowing
            ? ["second.txt", "third.txt", "fourth.txt"]
            : ["first.txt", "second.txt"];
        foreach (string name in removedNames)
        {
            layout.InboxItems.Remove(name);
            layout.ItemIdentities.Remove(name);
            layout.ItemTags.Remove(name);
        }

        DiscardButton(window).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

        Assert.AreEqual(removedAllFollowing ? "first.txt" : "third.txt", Selected(window).DisplayName);
        Assert.AreEqual(removedAllFollowing ? "已保存" : "标签2", window.TagEditorBox.Text);
        Assert.AreEqual(4 - removedNames.Length, layout.InboxItems.Count);
        Assert.IsFalse(Field<bool>(main, "_layoutDirty"));
    }

    [STATestMethod]
    public void CleanOrEmptyEditor_DisablesDiscardAndIgnoresQueuedClick()
    {
        var (_, layout, window) = Fixture();
        object selected = window.InboxList.SelectedItem;
        window.StatusText.Text = "保留提示";
        Button discard = DiscardButton(window);
        Assert.IsFalse(discard.IsEnabled);
        discard.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.AreSame(selected, window.InboxList.SelectedItem);
        Assert.AreEqual("保留提示", window.StatusText.Text);

        window.TagEditorBox.Text = "修改";
        layout.InboxItems.Clear();
        discard.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.IsNull(window.InboxList.SelectedItem);
        Assert.AreEqual(string.Empty, window.TagEditorBox.Text);
        Assert.IsFalse(discard.IsEnabled);
        string message = window.StatusText.Text;
        discard.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.AreEqual(message, window.StatusText.Text);
    }

    [STATestMethod]
    [DataRow(640d)]
    [DataRow(760d)]
    public void TagRow_FitsAtSupportedWidths(double width)
    {
        var (_, _, window) = Fixture();
        Button discard = DiscardButton(window);
        var root = (Grid)window.Content;
        window.Content = null;
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        root.Measure(new Size(width - 16, 430));
        root.Arrange(new Rect(0, 0, width - 16, 430));
        root.UpdateLayout();
        var row = (Grid)discard.Parent;
        Rect editBounds = window.TagEditorBox.TransformToAncestor(row)
            .TransformBounds(new Rect(window.TagEditorBox.RenderSize));
        Rect saveBounds = window.SaveTagsButton.TransformToAncestor(row)
            .TransformBounds(new Rect(window.SaveTagsButton.RenderSize));
        Rect discardBounds = discard.TransformToAncestor(row)
            .TransformBounds(new Rect(discard.RenderSize));
        Assert.IsTrue(editBounds.Width >= 200, $"标签输入区过窄：{editBounds.Width}");
        Assert.IsTrue(editBounds.Right <= saveBounds.Left);
        Assert.IsTrue(saveBounds.Right <= discardBounds.Left);
        Assert.IsTrue(discardBounds.Right <= row.ActualWidth);
    }

    private static Button DiscardButton(InboxWindow window) =>
        window.FindName("DiscardTagsButton") as Button
        ?? throw new AssertFailedException("标签编辑缺少明确的放弃修改入口。");

    private static InboxListItemView Selected(InboxWindow window) =>
        (InboxListItemView)window.InboxList.SelectedItem;

    private static (MainWindow Main, AppLayoutData Layout, InboxWindow Window) Fixture(int itemCount = 2)
    {
        var main = new MainWindow(startQuietly: false);
        AppLayoutData layout = Field<AppLayoutData>(main, "_appLayout");
        layout.InboxItems.Clear();
        layout.ItemIdentities.Clear();
        layout.ItemTags.Clear();
        layout.Groups.Clear();
        string[] names = ["first.txt", "second.txt", "third.txt", "fourth.txt"];
        for (int index = 0; index < itemCount; index++)
        {
            string name = names[index];
            layout.InboxItems[name] = new InboxItemInfo
            {
                Identity = new DesktopItemIdentityInfo { LastKnownPath = $@"C:\Desktop\{name}", FileId = name },
                DetectedUtc = DateTime.UnixEpoch.AddSeconds(index),
                ReviewState = InboxReviewState.Pending
            };
            layout.ItemIdentities[name] = new DesktopItemIdentityInfo
            {
                LastKnownPath = $@"C:\Desktop\{name}", FileId = name
            };
            layout.ItemTags[name] = [index switch { 0 => "已保存", 1 => "第二项", _ => $"标签{index}" }];
        }
        return (main, layout, new InboxWindow(main));
    }

    private static T Field<T>(object instance, string name) =>
        (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
}
