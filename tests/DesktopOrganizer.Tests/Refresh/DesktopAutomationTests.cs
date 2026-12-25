using System.IO;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAutomationTests
{
    private const string Old = "待审.txt";
    private const string New = "新增.txt";

    [STATestMethod]
    [DataRow("pending")]
    [DataRow("rule")]
    [DataRow("deferred")]
    [DataRow("manual")]
    public void NewItems_NeverConsumesTheBacklog(string origin)
    {
        using var f = new Fixture();
        f.Refresh();
        Write(f, Old);
        f.Refresh();
        var entry = f.Layout.InboxItems[Old];
        if (origin == "rule")
        {
            var rule = AddRule(f, OrganizationRuleActionKind.SendToInbox);
            rule.Lifecycle = UserRuleLifecycle.Draft;
            f.Layout.InboxItems.Clear();
            Assert.IsTrue(f.Window.TryBuildUserRulePreview(rule.Id, out var preview, out var error), error);
            Assert.IsNotNull(preview);
            Assert.IsTrue(f.Window.ConfirmUserRulePreview(rule.Id, out error), error);
            Assert.IsTrue(f.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error), error);
            entry = f.Layout.InboxItems[Old];
        }
        if (origin == "deferred") entry.ReviewState = InboxReviewState.Deferred;
        if (origin == "manual") f.Layout.Groups.Add(new() { Name = "保护", ItemNames = [Old] });
        Activate(f);
        Write(f, New);
        f.Refresh();
        Assert.IsTrue(f.Layout.InboxItems.TryGetValue(Old, out var remaining));
        Assert.AreEqual(entry.DetectedUtc, remaining.DetectedUtc);
        Assert.AreEqual(entry.ReviewState, remaining.ReviewState);
        Assert.IsFalse(f.Layout.InboxItems.ContainsKey(New));
        CollectionAssert.AreEqual(new[] { New }, f.Layout.Groups.Single(g => g.IsAutoCategory).ItemNames);
        if (origin == "pending")
        {
            Assert.IsTrue(f.Window.TryAcceptPendingReliableInboxSuggestions(out var message), message);
            Assert.IsEmpty(f.Layout.InboxItems);
        }
    }

    [STATestMethod]
    [DataRow((int)OrganizationRuleActionKind.SendToInbox)]
    [DataRow((int)OrganizationRuleActionKind.AddToVirtualGroup)]
    [DataRow((int)OrganizationRuleActionKind.AddTag)]
    public void Rules_ChooseTheDestinationBeforeDefaultClassification(int kind)
    {
        using var f = new Fixture();
        f.Refresh();
        Activate(f);
        var action = (OrganizationRuleActionKind)kind;
        var rule = AddRule(f, action);
        Write(f, New);
        f.Refresh();
        Assert.AreEqual(UserRuleLifecycle.Enabled, rule.Lifecycle);
        Assert.AreEqual(action != OrganizationRuleActionKind.AddTag, f.Layout.InboxItems.ContainsKey(New));
        Assert.AreEqual(action == OrganizationRuleActionKind.AddTag, f.Layout.ItemTags.ContainsKey(New));
        Assert.AreEqual(action == OrganizationRuleActionKind.AddTag, f.Layout.Groups.Any(g => g.IsAutoCategory));
        Assert.AreEqual(action == OrganizationRuleActionKind.AddToVirtualGroup,
            f.Layout.Groups.Any(g => g.UserRuleId == rule.Id && g.ItemNames.Contains(New)));
        if (action == OrganizationRuleActionKind.SendToInbox)
        {
            Assert.IsFalse(f.Layout.ItemLastMovedUtcTicks.ContainsKey(New));
            Assert.IsTrue(f.Layout.FreeIcons.ContainsKey(New));
        }
    }

    [STATestMethod]
    [DataRow("normal")]
    [DataRow("rename")]
    [DataRow("defer")]
    [DataRow("manual")]
    [DataRow("off")]
    [DataRow("rules-only")]
    [DataRow("replaced")]
    public void FileQueue_ReconcilesOnlyAfterLastRelease(string action)
    {
        using var f = new Fixture();
        f.Refresh();
        Write(f, Old);
        f.Refresh();
        Activate(f);
        if (action == "rules-only") f.Layout.AutoClassifyNewItems = false;
        AddRule(f, OrganizationRuleActionKind.AddTag);
        var first = Reserve(f, "task-a");
        var second = Reserve(f, "task-b");
        Write(f, New);
        f.Refresh();
        Assert.IsTrue(f.Layout.InboxItems.ContainsKey(New));
        Assert.IsFalse(f.Layout.ItemTags.ContainsKey(New));
        f.Invoke("ReleaseFileOperation", first);
        f.WaitForRefreshIdle();
        Assert.IsTrue(f.Layout.InboxItems.ContainsKey(New));
        Assert.IsFalse(f.Layout.ItemTags.ContainsKey(New));

        string name = New;
        if (action == "rename")
        {
            name = "改名.txt";
            File.Move(Path.Combine(f.UserA, New), Path.Combine(f.UserA, name));
            f.Refresh();
        }
        if (action == "off") f.Layout.AutoClassifyNewItems = false;
        if (action == "defer") f.Layout.InboxItems[New].ReviewState = InboxReviewState.Deferred;
        if (action == "manual") f.Layout.Groups.Add(new() { Name = "手动", ItemNames = [New] });
        if (action == "replaced")
        {
            File.Move(Path.Combine(f.UserA, New), Path.Combine(f.Root, New));
            Write(f, New);
            f.Layout.AutoClassifyNewItems = false;
            f.Refresh();
            f.Layout.AutoClassifyNewItems = true;
        }
        f.Invoke("ReleaseFileOperation", second);
        f.WaitForRefreshIdle();
        Assert.IsTrue(f.Layout.InboxItems.ContainsKey(Old));
        Assert.Contains("跟进", f.Layout.ItemTags[name]);
        bool accepted = action is "normal" or "rename";
        Assert.AreEqual(!accepted, f.Layout.InboxItems.ContainsKey(name));
        Assert.AreEqual(accepted, f.Layout.Groups.Any(g => g.IsAutoCategory && g.ItemNames.Contains(name)));
        if (action == "manual") Assert.Contains(name, f.Layout.Groups.Single().ItemNames);
    }

    [STATestMethod]
    [DataRow("switch")]
    [DataRow("create")]
    [DataRow("delete")]
    public void FileQueue_ProtectsTheSourceWorkspaceUntilThePendingRulesRun(string change)
    {
        using var f = new Fixture();
        f.Refresh();
        var other = WorkspaceLayoutManager.CreateAndActivate(f.Layout, "原桌面", DateTime.UtcNow);
        var current = WorkspaceLayoutManager.CreateAndActivate(f.Layout, "当前", DateTime.UtcNow);
        Activate(f);
        AddRule(f, OrganizationRuleActionKind.AddTag);
        var keys = Reserve(f, "task");
        Write(f, New);
        f.Refresh();
        f.Invoke("ReleaseFileOperation", keys);
        bool updated = change switch
        {
            "switch" => f.Window.TryActivateWorkspace(other.Id, out _),
            "create" => f.Window.TryCreateWorkspace("新桌面", out _),
            _ => f.Window.TryDeleteWorkspace(current.Id, out _)
        };
        f.WaitForRefreshIdle();
        Assert.IsFalse(updated);
        Assert.AreEqual(current.Id, f.Layout.ActiveWorkspaceId);
        Assert.Contains("跟进", f.Layout.ItemTags[New]);
        Assert.Contains(New, f.Layout.Groups.Single(g => g.IsAutoCategory).ItemNames);
        Assert.IsTrue(f.Window.TryActivateWorkspace(other.Id, out var error), error);
        f.WaitForRefreshIdle();
        Assert.IsFalse(f.Layout.Groups.Any(g => g.ItemNames.Contains(New)));
    }

    [STATestMethod]
    [DataRow("leave")]
    [DataRow("accept")]
    [DataRow("manual")]
    [DataRow("group-accept")]
    [DataRow("group-batch")]
    public void AutomaticRule_UnrelatedRefreshDoesNotUndoExplicitReview(string decision)
    {
        using var f = new Fixture();
        f.Refresh();
        Activate(f);
        AddRule(f, decision.StartsWith("group-", StringComparison.Ordinal)
            ? OrganizationRuleActionKind.AddToVirtualGroup : OrganizationRuleActionKind.SendToInbox);
        Write(f, Old);
        f.Refresh();
        var id = f.Layout.ItemIdentities[Old];
        var manual = new GroupInfo { Name = "手工分类" };
        f.Layout.Groups.Add(manual);
        string error;
        bool reviewed = decision switch
        {
            "manual" => f.Window.TryMoveInboxItemToManualGroup(Old, manual.Id, id, out error),
            "leave" => f.Window.TryLeaveInboxItemOnDesktop(Old, id, out error),
            "group-batch" => f.Window.TryAcceptPendingReliableInboxSuggestions(out error),
            _ => f.Window.TryAcceptInboxSuggestion(Old, id, out error)
        };
        Assert.IsTrue(reviewed, error);
        Write(f, "unrelated.pdf");
        f.Refresh();
        Assert.IsFalse(f.Layout.InboxItems.ContainsKey(Old));
        if (decision == "manual") Assert.Contains(Old, manual.ItemNames);
        else if (decision == "leave") Assert.IsTrue(f.Layout.FreeIcons.ContainsKey(Old));
        else Assert.IsTrue(f.Layout.Groups.Single(g => g.ItemNames.Contains(Old)).IsAutoCategory);
    }

    private static void Activate(Fixture f)
    {
        f.Layout.AutoClassifyNewItems = true;
        f.Set("_isSafeModeActive", false);
    }

    private static UserOrganizationRuleInfo AddRule(Fixture f, OrganizationRuleActionKind action)
    {
        var rule = new UserOrganizationRuleInfo
        {
            Name = "测试规则", Lifecycle = UserRuleLifecycle.Enabled, Extensions = [".txt"],
            ActionKind = action, ActionTargetName = action == OrganizationRuleActionKind.SendToInbox ? null : "跟进"
        };
        f.Layout.UserRules.Add(rule);
        return rule;
    }

    private static void Write(Fixture f, string name) => File.WriteAllText(Path.Combine(f.UserA, name), name);

    private static HashSet<string> Reserve(Fixture f, string name)
    {
        object?[] args = [new[] { Path.Combine(f.UserA, name) }, "占用", null];
        Assert.IsTrue((bool)f.Invoke("TryReserveFileOperation", args)!);
        return (HashSet<string>)args[2]!;
    }
}
