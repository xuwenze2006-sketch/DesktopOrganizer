using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class InboxActionContinuityTests
{
    private const string First = "first.txt";
    private const string Second = "second.txt";

    [STATestMethod]
    [DataRow("category")]
    [DataRow("reason")]
    [DataRow("review")]
    [DataRow("requeued")]
    [DataRow("rule-group")]
    [DataRow("timestamp")]
    public void SingleAcceptance_ReviewsCurrentSuggestionAndSourceBeforeApplying(string change)
    {
        using var f = new Fixture();
        var dialog = Open(f);
        var entry = f.Layout.InboxItems[First];
        switch (change)
        {
            case "category": entry.SuggestedCategoryKey = "other"; entry.SuggestedCategoryName = "其他"; break;
            case "reason": entry.MatchReason = "用户规则已重新匹配"; break;
            case "review": entry.ReviewState = InboxReviewState.Deferred; break;
            case "requeued": entry.DetectedUtc = entry.DetectedUtc.AddMinutes(2); break;
            case "rule-group": AddRuleGroup(f, manual: false); break;
            case "timestamp": entry.UpdatedUtc = entry.UpdatedUtc.AddSeconds(5); break;
        }
        string before = JsonSerializer.Serialize(f.Layout);
        Click(dialog, "AcceptButton");
        if (change != "timestamp")
        {
            AssertUnchanged(f, before);
            Assert.AreEqual(First, ((InboxListItemView)dialog.InboxList.SelectedItem).DisplayName);
            Click(dialog, "AcceptButton");
        }
        Assert.IsFalse(f.Layout.InboxItems.ContainsKey(First));
        Assert.Contains(First, f.Layout.Groups.Single(group => group.AutoCategoryKey == entry.SuggestedCategoryKey).ItemNames);
    }

    [STATestMethod]
    [DataRow("category")]
    [DataRow("unreliable")]
    [DataRow("deferred")]
    [DataRow("protected")]
    public void BulkAcceptance_SkipsRowsThatWereNotEligibleOrNowHaveDifferentAdvice(string change)
    {
        using var f = new Fixture();
        Seed(f, First, Second);
        var entry = f.Layout.InboxItems[First];
        if (change == "unreliable") entry.Reliability = ClassificationReliability.Conservative;
        if (change == "deferred") entry.ReviewState = InboxReviewState.Deferred;
        if (change == "protected") AddRuleGroup(f, manual: true);
        var dialog = new InboxWindow(f.Window);
        dialog.InboxList.SelectAll();
        entry.Reliability = ClassificationReliability.Reliable;
        entry.ReviewState = InboxReviewState.Pending;
        if (change == "category") entry.SuggestedCategoryKey = "other";
        if (change == "protected") f.Layout.Groups.Single(group => group.UserRuleId != null).ManuallyAssignedItemNames.Clear();

        Click(dialog, "AcceptAllReliableButton");

        Assert.Contains(First, f.Layout.InboxItems.Keys);
        Assert.IsFalse(f.Layout.InboxItems.ContainsKey(Second));
        Assert.AreEqual(First, ((InboxListItemView)dialog.InboxList.SelectedItem).DisplayName);
        Assert.Contains(Second, f.Layout.Groups.Single(group => group.AutoCategoryKey == "documents").ItemNames);
    }

    [STATestMethod]
    [DataRow(false, "rename")]
    [DataRow(true, "rename")]
    [DataRow(false, "workspace")]
    [DataRow(true, "workspace")]
    public void ManualMove_RejectsOldTargetAndKeepsSelection(bool batch, string change)
    {
        using var f = new Fixture();
        var dialog = Open(f, batch);
        if (change == "rename") f.Layout.Groups.Single().Name = "另一用途";
        else f.Layout.ActiveWorkspaceId = "copy";
        string before = JsonSerializer.Serialize(f.Layout);

        Click(dialog, "MoveToManualGroupButton");

        AssertUnchanged(f, before);
        Assert.AreEqual(batch ? 2 : 1, dialog.InboxList.SelectedItems.Count);
        Assert.AreEqual(f.Layout.Groups.Single().Name, ((ManualGroupChoice)dialog.ManualGroupSelector.SelectedItem).Name);
        Click(dialog, "MoveToManualGroupButton");
        Assert.IsEmpty(f.Layout.InboxItems);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void ManualMove_KeepsNewlyAssignedRuleMemberAndMovesOnlyUnchangedSelection(bool batch)
    {
        using var f = new Fixture();
        var dialog = Open(f, batch);
        AddRuleGroup(f, manual: true);

        Click(dialog, "MoveToManualGroupButton");

        Assert.Contains(First, f.Layout.InboxItems.Keys);
        Assert.Contains(First, f.Layout.Groups.Single(g => g.UserRuleId != null).ManuallyAssignedItemNames);
        Assert.AreEqual(batch, f.Layout.Groups.Single(g => g.Id == "manual").ItemNames.Contains(Second));
        Assert.AreEqual(First, ((InboxListItemView)dialog.InboxList.SelectedItem).DisplayName);
        Click(dialog, "MoveToManualGroupButton");
        Assert.IsEmpty(f.Layout.InboxItems);
    }

    [STATestMethod]
    [DataRow("AcceptButton", "busy")]
    [DataRow("AcceptAllReliableButton", "busy")]
    [DataRow("MoveToManualGroupButton", "busy")]
    [DataRow("LeaveButton", "busy")]
    [DataRow("DeferButton", "busy")]
    [DataRow("SaveTagsButton", "busy")]
    [DataRow("MoveToManualGroupButton", "scan")]
    [DataRow("LeaveButton", "identity")]
    [DataRow("AcceptButton", "undo")]
    [DataRow("SaveTagsButton", "tags")]
    public void UnverifiedAction_KeepsLayoutAndUnsavedTags(string button, string change)
    {
        using var f = new Fixture();
        var dialog = Open(f, batch: button == "MoveToManualGroupButton");
        if (button == "SaveTagsButton") dialog.TagEditorBox.Text = "本地草稿";
        switch (change)
        {
            case "busy": f.Set("_fileOperationCount", 1); break;
            case "scan": f.Set("_desktopScanUnavailable", true); break;
            case "identity": f.Layout.ItemIdentities[First].FileId = null; break;
            case "undo": f.Layout.UndoItemsAwaitingScan.Add(First); break;
            case "tags": f.Layout.ItemTags[First] = ["原标签", "规则新加"]; break;
        }
        string before = JsonSerializer.Serialize(f.Layout);
        Click(dialog, button);
        AssertUnchanged(f, before);
        if (button == "SaveTagsButton") Assert.AreEqual("本地草稿", dialog.TagEditorBox.Text);
        if (change == "tags")
        {
            Click(dialog, "DiscardTagsButton");
            StringAssert.Contains(dialog.TagEditorBox.Text, "规则新加");
        }
    }

    [STATestMethod]
    [DataRow("DeferButton")]
    [DataRow("AcceptAllReliableButton")]
    public void PathChange_ReloadingRowsDoesNotValidateTheOldDesktopBeforeRescan(string button)
    {
        using var f = new Fixture();
        f.Refresh();
        File.WriteAllText(Path.Combine(f.UserA, First), "original");
        File.WriteAllText(Path.Combine(f.UserB, First), "replacement");
        f.Refresh();
        var dialog = new InboxWindow(f.Window);
        f.UserPath = f.UserB;
        Assert.IsTrue(f.Apply(f.Resolver.Refresh()));
        string before = JsonSerializer.Serialize(f.Layout);

        Click(dialog, button);
        Click(dialog, button);

        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        f.Refresh();
        Assert.AreEqual(Path.Combine(f.UserB, First), f.Layout.InboxItems[First].Identity.LastKnownPath);
        Click(dialog, button);
        Assert.AreEqual(InboxReviewState.Pending, f.Layout.InboxItems[First].ReviewState);
        Click(dialog, button);
        if (button == "DeferButton") Assert.AreEqual(InboxReviewState.Deferred, f.Layout.InboxItems[First].ReviewState);
        else Assert.IsFalse(f.Layout.InboxItems.ContainsKey(First));
    }

    private static void AssertUnchanged(Fixture f, string before)
    {
        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
    }

    private static InboxWindow Open(Fixture f, bool batch = false)
    {
        Seed(f, batch ? [First, Second] : [First]);
        var dialog = new InboxWindow(f.Window);
        if (batch) dialog.InboxList.SelectAll();
        return dialog;
    }

    private static void Seed(Fixture f, params string[] names)
    {
        f.Set("_layoutWriteProtected", true);
        f.Layout.Groups.Clear();
        f.Layout.Groups.Add(new GroupInfo { Id = "manual", Name = "手工分组", IsSizeLocked = true });
        foreach (string name in names)
        {
            var identity = new DesktopItemIdentityInfo { LastKnownPath = Path.Combine(f.UserA, name), FileId = name };
            f.Layout.ItemIdentities[name] = identity;
            f.Layout.InboxItems[name] = new InboxItemInfo
            {
                Identity = identity.Copy(), Reliability = ClassificationReliability.Reliable,
                DetectedUtc = DateTime.UnixEpoch, SuggestedCategoryKey = "documents",
                SuggestedCategoryName = "文档", MatchReason = "扩展名 .txt"
            };
            f.Layout.ItemTags[name] = ["原标签"];
        }
    }

    private static void AddRuleGroup(Fixture f, bool manual) =>
        f.Layout.Groups.Add(new GroupInfo
        {
            Id = "rule", UserRuleId = "test", ItemNames = [First],
            ManuallyAssignedItemNames = manual ? [First] : []
        });

    private static void Click(InboxWindow dialog, string button) =>
        ((Button)dialog.FindName(button)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
}
