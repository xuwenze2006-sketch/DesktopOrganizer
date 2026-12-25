using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RuleExecutionContinuityTests
{
    private const string Name = "sample.txt";

    [STATestMethod]
    [DataRow("workspace")]
    [DataRow("rule-filter")]
    [DataRow("target-name")]
    [DataRow("target-id")]
    [DataRow("assigned-elsewhere")]
    [DataRow("defer")]
    [DataRow("leave")]
    [DataRow("manual")]
    [DataRow("files")]
    [DataRow("classify")]
    [DataRow("drag")]
    [DataRow("closing")]
    [DataRow("unavailable")]
    [DataRow("path-revision")]
    public void ExecuteOnce_RejectsInvalidReviewBeforeAnyMutation(string change)
    {
        using var f = new Fixture();
        var rule = Prepare(f);
        var target = new GroupInfo { Name = "资料", UserRuleId = rule.Id, ItemNames = ["keep.pdf"] };
        f.Layout.Groups.Add(target);
        var preview = Preview(f, rule);
        var identity = f.Layout.ItemIdentities[Name];
        switch (change)
        {
            case "workspace": WorkspaceLayoutManager.CreateAndActivate(f.Layout, "复制来的工作区", DateTime.UtcNow); break;
            case "rule-filter": rule.NameContains = "sample"; break;
            case "target-name": target.Name = "保留用户改名"; break;
            case "target-id": target.Id = "another"; break;
            case "assigned-elsewhere":
                f.Layout.Groups.Add(new GroupInfo { Name = "文档", IsAutoCategory = true, ItemNames = [Name] });
                break;
            case "defer": Assert.IsTrue(f.Window.TryDeferInboxItem(Name, identity, out _)); break;
            case "leave": Assert.IsTrue(f.Window.TryLeaveInboxItemOnDesktop(Name, identity, out _)); break;
            case "manual":
                f.Layout.Groups.Add(new GroupInfo { Id = "manual", Name = "手动整理" });
                Assert.IsTrue(f.Window.TryMoveInboxItemToManualGroup(Name, "manual", identity, out _));
                break;
            case "files": f.Set("_fileOperationCount", 1); break;
            case "classify": f.Set("_autoClassifyInProgress", true); break;
            case "drag": f.Set("_isControlPanelDragging", true); break;
            case "closing": f.Set("_isClosing", true); break;
            case "unavailable": f.Set("_desktopScanUnavailable", true); break;
            case "path-revision": f.UserPath = f.UserB; f.Resolver.Refresh(); break;
        }
        string before = JsonSerializer.Serialize(f.Layout);
        Assert.IsFalse(f.Window.TryExecuteUserRuleOnce(rule.Id, preview, out string error), change);
        Assert.IsFalse(string.IsNullOrWhiteSpace(error));
        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        Assert.AreEqual(UserRuleLifecycle.Previewed, rule.Lifecycle);
        Assert.AreEqual("original", File.ReadAllText(Path.Combine(f.UserA, Name)));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void ExecuteOnce_AllowsUnrelatedChangesAndTagOnlyOnManualItem(bool tagOnly)
    {
        using var f = new Fixture();
        var rule = Prepare(f);
        if (tagOnly) rule.ActionKind = OrganizationRuleActionKind.AddTag;
        var preview = Preview(f, rule);
        f.Layout.Groups.Add(new GroupInfo { Id = "manual", Name = "手动整理", ItemNames = ["keep.pdf"] });
        f.Layout.ItemTags[Name] = ["已有标签"];
        rule.UpdatedUtc = rule.UpdatedUtc.AddSeconds(1);
        if (tagOnly)
            Assert.IsTrue(f.Window.TryMoveInboxItemToManualGroup(Name, "manual", f.Layout.ItemIdentities[Name], out _));
        Assert.IsTrue(f.Window.TryExecuteUserRuleOnce(rule.Id, preview, out string error), error);
        Assert.Contains("已有标签", f.Layout.ItemTags[Name]);
        if (tagOnly) Assert.Contains("资料", f.Layout.ItemTags[Name]);
        Assert.Contains(Name, f.Layout.Groups.Single(g => tagOnly ? g.Id == "manual" : g.UserRuleId == rule.Id).ItemNames);
    }

    [STATestMethod]
    public void Delete_DetachesOnlyMatchingRuleInActiveAndSavedWorkspaces()
    {
        using var f = new Fixture();
        var rule = Prepare(f);
        f.Layout.UserRules.Add(new() { Id = "keep", Name = "另一规则", Extensions = [".pdf"] });
        f.Layout.Groups.Add(new() { UserRuleId = rule.Id, Name = "资料", ItemNames = [Name] });
        f.Layout.Groups.Add(new() { UserRuleId = "keep", Name = "保留", ItemNames = ["keep.pdf"] });
        var active = WorkspaceLayoutManager.CreateAndActivate(f.Layout, "当前", DateTime.UtcNow);
        WorkspaceLayoutManager.Duplicate(f.Layout, active.Id, "副本", DateTime.UtcNow);
        Assert.IsTrue(f.Window.TryDeleteUserRule(rule.Id, out string error), error);
        foreach (var groups in f.Layout.Workspaces.Select(w => w.Layout.Groups).Append(f.Layout.Groups))
        {
            Assert.IsNull(groups.Single(g => g.ItemNames.Contains(Name)).UserRuleId);
            Assert.AreEqual("keep", groups.Single(g => g.ItemNames.Contains("keep.pdf")).UserRuleId);
        }
    }

    [STATestMethod]
    [DataRow("selection")]
    [DataRow("definition")]
    [DataRow("editor")]
    [DataRow("closed")]
    public void Delete_ChecksConsentStillAppliesAfterConfirmation(string change)
    {
        using var f = new Fixture();
        var rule = Prepare(f);
        f.Layout.UserRules.Add(new() { Id = "other", Name = "B", Extensions = [".pdf"] });
        var manager = new RuleManagerWindow(f.Window, showConfirmation: (owner, _, _, _, _, _) =>
        {
            var window = (RuleManagerWindow)owner;
            switch (change)
            {
                case "selection": window.RuleList.SelectedIndex = 1; break;
                case "definition": rule.NameContains = "new"; break;
                case "editor": window.RuleNameBox.Text = "新增草稿"; break;
                case "closed": window.Close(); break;
            }
            return MessageBoxResult.OK;
        });
        Assert.AreEqual("A", manager.RuleNameBox.Text);
        manager.DeleteButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.HasCount(2, f.Layout.UserRules);
        if (change == "editor") Assert.AreEqual("新增草稿", manager.RuleNameBox.Text);
        if (change == "selection") Assert.AreEqual("B", manager.RuleNameBox.Text);
    }

    private static UserOrganizationRuleInfo Prepare(Fixture f)
    {
        File.WriteAllText(Path.Combine(f.UserA, "keep.pdf"), "keep");
        f.Refresh();
        File.WriteAllText(Path.Combine(f.UserA, Name), "original");
        f.Refresh();
        var rule = new UserOrganizationRuleInfo
        {
            Name = "A", Extensions = [".txt"], ActionKind = OrganizationRuleActionKind.AddToVirtualGroup,
            ActionTargetName = "资料"
        };
        f.Layout.UserRules.Add(rule);
        return rule;
    }

    private static UserRulePreviewView Preview(Fixture f, UserOrganizationRuleInfo rule)
    {
        Assert.IsTrue(f.Window.TryBuildUserRulePreview(rule.Id, out var preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.HasCount(1, preview.ExecutionPlan.Actions);
        Assert.IsTrue(f.Window.ConfirmUserRulePreview(rule.Id, out error), error);
        return preview;
    }
}
