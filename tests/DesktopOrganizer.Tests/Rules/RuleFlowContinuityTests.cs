using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RuleFlowContinuityTests
{
    [STATestMethod]
    [DataRow(0, true)]
    [DataRow(1, true)]
    [DataRow(2, true)]
    [DataRow(1, false)]
    public void Preview_DistinguishesMatchingProtectedAndExecutableItems(int protectedCount, bool matches)
    {
        var (main, layout) = Fixture(protectedCount, matches);
        string before = JsonSerializer.Serialize(layout);
        Assert.IsTrue(main.TryBuildUserRulePreview("rule", out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        int expectedMatches = matches ? 2 : 0;
        int expectedConflicts = matches ? protectedCount : 0;
        int expectedActions = expectedMatches - expectedConflicts;
        Assert.AreEqual(expectedMatches, preview.MatchCount);
        Assert.AreEqual(expectedConflicts, preview.ConflictCount);
        Assert.AreEqual(expectedActions, preview.ExecutionPlan.Actions.Count);
        Assert.HasCount(3, preview.Items);
        Assert.AreEqual(before, JsonSerializer.Serialize(layout), "预览不得修改规则或布局。");

        foreach (RulePreviewPurpose purpose in Enum.GetValues<RulePreviewPurpose>())
        {
            var window = new RulePreviewWindow(preview, purpose);
            Assert.AreEqual($"当前桌面 3 项 · 条件命中 {expectedMatches} 项 · 冲突 {expectedConflicts} 项",
                window.SummaryText.Text);
            Assert.AreEqual($"执行计划：{expectedActions} 项", window.PlanCountText.Text);
            Assert.AreEqual(purpose == RulePreviewPurpose.ConfirmPreview || expectedActions > 0,
                window.PrimaryButton.IsEnabled);
        }
    }

    [STATestMethod]
    public void ConfirmThenExecute_ReportsOnlyAppliedItemsAndPreservesProtectedItems()
    {
        var (main, layout) = Fixture();
        Assert.IsTrue(main.TryBuildUserRulePreview("rule", out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.IsTrue(main.ConfirmUserRulePreview("rule", out error), error);
        Assert.IsTrue(main.TryExecuteUserRuleOnce("rule", preview, out error), error);

        StringAssert.Contains(main.StatusText.Text, "应用 1 项");
        CollectionAssert.AreEqual(new[] { "free.txt" }, layout.InboxItems.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { "protected.txt" }, layout.Groups.Single().ItemNames);
        CollectionAssert.AreEqual(new[] { "protected.txt" }, layout.Groups.Single().ManuallyAssignedItemNames);
        Assert.AreEqual(UserRuleLifecycle.TrialApplied, layout.UserRules.Single().Lifecycle);
        Assert.HasCount(3, Field<Dictionary<string, string>>(main, "_desktopItems"));
    }

    [STATestMethod]
    [DataRow((int)OrganizationRuleActionKind.AddToVirtualGroup)]
    [DataRow((int)OrganizationRuleActionKind.AddTag)]
    public void TemporaryInboxAction_PreservesTargetForReturnAndSave(int actionValue)
    {
        var (main, layout) = Fixture();
        var window = new RuleManagerWindow(main);
        var action = (OrganizationRuleActionKind)actionValue;
        SelectAction(window, action);
        window.ActionTargetBox.Text = "课程资料";

        SelectAction(window, OrganizationRuleActionKind.SendToInbox);

        Assert.IsFalse(window.ActionTargetBox.IsEnabled);
        Assert.AreEqual("课程资料", window.ActionTargetBox.Text);
        object?[] arguments = [null, null];
        Assert.AreEqual(true, typeof(RuleManagerWindow)
            .GetMethod("TryBuildEditor", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, arguments));
        Assert.AreEqual(string.Empty, ((UserRuleEditorData)arguments[0]!).ActionTargetName);
        SelectAction(window, action);
        Assert.IsTrue(window.ActionTargetBox.IsEnabled);
        Assert.AreEqual("课程资料", window.ActionTargetBox.Text);
        window.SaveDraftButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(action, layout.UserRules.Single().ActionKind);
        Assert.AreEqual("课程资料", layout.UserRules.Single().ActionTargetName);
        Assert.IsFalse(window.SaveDraftButton.IsEnabled);
    }

    [STATestMethod]
    public void SavingInboxAction_DoesNotPersistInapplicableTarget()
    {
        var (main, layout) = Fixture();
        var window = new RuleManagerWindow(main);
        SelectAction(window, OrganizationRuleActionKind.AddTag);
        window.ActionTargetBox.Text = "仅在编辑中保留";
        SelectAction(window, OrganizationRuleActionKind.SendToInbox);
        Assert.AreEqual("仅在编辑中保留", window.ActionTargetBox.Text);

        window.SaveDraftButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        Assert.AreEqual(OrganizationRuleActionKind.SendToInbox, layout.UserRules.Single().ActionKind);
        Assert.IsTrue(string.IsNullOrEmpty(layout.UserRules.Single().ActionTargetName));
        Assert.AreEqual(string.Empty, window.ActionTargetBox.Text);
        Assert.IsFalse(window.ActionTargetBox.IsEnabled);
        Assert.IsFalse(window.SaveDraftButton.IsEnabled);
    }

    [STATestMethod]
    public void SwitchingRulesOrStartingNew_DoesNotCarryPreviousTargetDraft()
    {
        var (main, layout) = Fixture();
        layout.UserRules.Add(new UserOrganizationRuleInfo
        {
            Id = "other", Name = "B 规则", Extensions = [".txt"],
            ActionKind = OrganizationRuleActionKind.AddTag, ActionTargetName = "另一规则标签"
        });
        int confirmations = 0;
        var window = new RuleManagerWindow(main, () => { confirmations++; return MessageBoxResult.OK; });
        SelectAction(window, OrganizationRuleActionKind.AddToVirtualGroup);
        window.ActionTargetBox.Text = "待放弃的目标";
        SelectAction(window, OrganizationRuleActionKind.SendToInbox);

        window.RuleList.SelectedIndex = 1;

        Assert.AreEqual(1, confirmations);
        Assert.AreEqual("另一规则标签", window.ActionTargetBox.Text);
        Assert.IsTrue(window.ActionTargetBox.IsEnabled);
        Assert.IsFalse(window.SaveDraftButton.IsEnabled);
        window.NewRuleButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(string.Empty, window.ActionTargetBox.Text);
        Assert.IsFalse(window.ActionTargetBox.IsEnabled);
        SelectAction(window, OrganizationRuleActionKind.AddToVirtualGroup);
        Assert.AreEqual(string.Empty, window.ActionTargetBox.Text);
    }

    private static void SelectAction(RuleManagerWindow window, OrganizationRuleActionKind action) =>
        window.ActionSelector.SelectedItem = window.ActionSelector.Items.Cast<object>().Single(item =>
            (OrganizationRuleActionKind)item.GetType().GetProperty("Value")!.GetValue(item)! == action);

    private static (MainWindow Main, AppLayoutData Layout) Fixture(int protectedCount = 1, bool matches = true)
    {
        var main = new MainWindow(startQuietly: false, backgroundLayoutWriter: _ => { });
        typeof(MainWindow).GetField("_layoutWriteProtected", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(main, true);
        // No loaded desktop snapshot: visual rebuilding remains disabled in this isolated fixture.
        Assert.IsFalse(Field<bool>(main, "_desktopSnapshotInitialized"));
        AppLayoutData layout = Field<AppLayoutData>(main, "_appLayout");
        layout.UserRules.Clear();
        layout.Groups.Clear();
        layout.ItemIdentities.Clear();
        layout.InboxItems.Clear();
        layout.UserRules.Add(new UserOrganizationRuleInfo
        {
            Id = "rule", Name = "A 文档规则", Extensions = [matches ? ".txt" : ".pdf"],
            ActionKind = OrganizationRuleActionKind.SendToInbox
        });
        var items = Field<Dictionary<string, string>>(main, "_desktopItems");
        items.Clear();
        string[] names = ["protected.txt", "free.txt", "ignore.png"];
        foreach (string name in names)
        {
            string path = $@"C:\OfflineRuleFixtures\{name}";
            items[name] = path;
            layout.ItemIdentities[name] = new DesktopItemIdentityInfo { LastKnownPath = path, FileId = name };
        }
        if (protectedCount > 0)
        {
            layout.Groups.Add(new GroupInfo
            {
                Id = "manual", Name = "手工资料", ItemNames = names.Take(protectedCount).ToList(),
                ManuallyAssignedItemNames = names.Take(protectedCount).ToList()
            });
        }
        return (main, layout);
    }

    private static T Field<T>(MainWindow main, string name) =>
        (T)typeof(MainWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(main)!;
}
