using System.IO;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RulePreviewIdentityTests
{
    [STATestMethod]
    [DataRow((int)OrganizationRuleActionKind.AddTag)]
    [DataRow((int)OrganizationRuleActionKind.AddToVirtualGroup)]
    [DataRow((int)OrganizationRuleActionKind.SendToInbox)]
    public void ExecuteOnce_RejectsEntirePreviewAfterSameNameReplacement(int actionKind)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string retained = "a-retained.txt";
        const string replaced = "z-replaced.txt";
        string path = Path.Combine(fixture.UserA, replaced);
        string replacement = Path.Combine(fixture.Root, "replacement.txt");
        File.WriteAllText(Path.Combine(fixture.UserA, retained), "retained");
        File.WriteAllText(path, "original");
        File.WriteAllText(replacement, "replacement");
        fixture.Refresh();
        string? originalId = fixture.Layout.ItemIdentities[replaced].FileId;
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalId));
        var rule = AddRule(fixture, (OrganizationRuleActionKind)actionKind);
        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(rule.Id, out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.AreEqual(2, preview.ExecutionPlan.Actions.Count);
        Assert.IsTrue(fixture.Window.ConfirmUserRulePreview(rule.Id, out error), error);

        // Keep both original files alive so this is a distinct entity, not an NTFS ID reuse.
        File.Move(path, Path.Combine(fixture.Root, "original.txt"));
        File.Move(replacement, path);
        fixture.Refresh();
        Assert.AreNotEqual(originalId, fixture.Layout.ItemIdentities[replaced].FileId);
        string before = JsonSerializer.Serialize(fixture.Layout);

        bool applied = fixture.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error);

        Assert.IsFalse(applied, "同名新文件不能接收旧预览的授权，整批应拒绝执行。");
        StringAssert.Contains(error, "重新预览");
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout), "包括排在前面的未替换项目，也不能部分执行。");
        Assert.AreEqual(UserRuleLifecycle.Previewed, rule.Lifecycle);
        Assert.AreEqual("replacement", File.ReadAllText(path));

        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(rule.Id, out UserRulePreviewView? renewed, out error), error);
        Assert.IsNotNull(renewed);
        Assert.IsTrue(fixture.Window.TryExecuteUserRuleOnce(rule.Id, renewed, out error), error);
        Assert.AreEqual(UserRuleLifecycle.TrialApplied, rule.Lifecycle);
        AssertActionApplied(fixture, rule, retained);
        AssertActionApplied(fixture, rule, replaced);
    }

    [STATestMethod]
    [DataRow("changed-file-id")]
    [DataRow("missing-file-id")]
    [DataRow("restored-file-id")]
    [DataRow("missing-identity")]
    [DataRow("missing-both-identities")]
    [DataRow("changed-creation-without-file-id")]
    [DataRow("changed-kind")]
    [DataRow("changed-directory")]
    public void ExecuteOnce_RejectsChangedOrMissingIdentityWithoutMutatingLayout(string change)
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "sample.txt";
        File.WriteAllText(Path.Combine(fixture.UserA, name), "original");
        fixture.Refresh();
        DesktopItemIdentityInfo identity = fixture.Layout.ItemIdentities[name];
        string? originalId = identity.FileId;
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalId));
        Assert.IsNotNull(identity.CreationTimeUtcTicks);
        if (change is "restored-file-id" or "changed-creation-without-file-id")
        {
            identity.FileId = null;
        }
        if (change == "missing-both-identities")
        {
            fixture.Layout.ItemIdentities.Remove(name);
        }
        var rule = AddRule(fixture, OrganizationRuleActionKind.AddTag);
        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(rule.Id, out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.AreEqual(1, preview.ExecutionPlan.Actions.Count);
        Assert.IsTrue(fixture.Window.ConfirmUserRulePreview(rule.Id, out error), error);

        // Mutate the accepted model in place to also detect an aliased preview snapshot.
        switch (change)
        {
            case "changed-file-id": identity.FileId = "replacement-id"; break;
            case "missing-file-id": identity.FileId = null; break;
            case "restored-file-id": identity.FileId = originalId; break;
            case "missing-identity":
            case "missing-both-identities": fixture.Layout.ItemIdentities.Remove(name); break;
            case "changed-creation-without-file-id": identity.CreationTimeUtcTicks += TimeSpan.TicksPerSecond; break;
            case "changed-kind": identity.Kind = DesktopItemKind.ShellNamespace; break;
            case "changed-directory": identity.IsDirectory = true; break;
        }
        string before = JsonSerializer.Serialize(fixture.Layout);

        Assert.IsFalse(fixture.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error), change);
        StringAssert.Contains(error, "重新预览");
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.AreEqual(UserRuleLifecycle.Previewed, rule.Lifecycle);
    }

    [STATestMethod]
    public void ExecuteOnce_AllowsContentEditOfTheSameFileWhenPlanIsUnchanged()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "sample.txt";
        string path = Path.Combine(fixture.UserA, name);
        File.WriteAllText(path, "original");
        fixture.Refresh();
        string? originalId = fixture.Layout.ItemIdentities[name].FileId;
        long? originalWriteTime = fixture.Layout.ItemIdentities[name].LastWriteTimeUtcTicks;
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalId));
        Assert.IsNotNull(originalWriteTime);
        var rule = AddRule(fixture, OrganizationRuleActionKind.AddTag);
        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(rule.Id, out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.IsTrue(fixture.Window.ConfirmUserRulePreview(rule.Id, out error), error);

        File.AppendAllText(path, " edited");
        File.SetLastWriteTimeUtc(path, new DateTime(originalWriteTime.Value, DateTimeKind.Utc).AddMinutes(1));
        fixture.Refresh();
        Assert.AreEqual(originalId, fixture.Layout.ItemIdentities[name].FileId);
        Assert.AreNotEqual(originalWriteTime, fixture.Layout.ItemIdentities[name].LastWriteTimeUtcTicks);

        Assert.IsTrue(fixture.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error), error);
        AssertActionApplied(fixture, rule, name);
        Assert.AreEqual("original edited", File.ReadAllText(path));
    }

    [STATestMethod]
    public void ExecuteOnce_AllowsUnchangedPathWhenFileIdWasNeverAvailable()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "sample.txt";
        File.WriteAllText(Path.Combine(fixture.UserA, name), "original");
        fixture.Refresh();
        fixture.Layout.ItemIdentities[name].FileId = null;
        var rule = AddRule(fixture, OrganizationRuleActionKind.AddTag);
        Assert.IsTrue(fixture.Window.TryBuildUserRulePreview(rule.Id, out UserRulePreviewView? preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.IsTrue(fixture.Window.ConfirmUserRulePreview(rule.Id, out error), error);

        Assert.IsTrue(fixture.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error), error);
        AssertActionApplied(fixture, rule, name);
    }

    [STATestMethod]
    public void EnabledRule_BuildsFreshPlanForReplacementFile()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string name = "sample.txt";
        string path = Path.Combine(fixture.UserA, name);
        string replacement = Path.Combine(fixture.Root, "replacement.txt");
        File.WriteAllText(path, "original");
        File.WriteAllText(replacement, "replacement");
        fixture.Refresh();
        string? originalId = fixture.Layout.ItemIdentities[name].FileId;
        var rule = AddRule(fixture, OrganizationRuleActionKind.AddTag);
        rule.Lifecycle = UserRuleLifecycle.Enabled;
        fixture.Set("_isSafeModeActive", false);
        Assert.IsTrue((bool)fixture.Invoke("ApplyEnabledOrganizationRules")!);
        AssertActionApplied(fixture, rule, name);
        fixture.Set("_isSafeModeActive", true);

        File.Move(path, Path.Combine(fixture.Root, "original.txt"));
        File.Move(replacement, path);
        fixture.Refresh();
        Assert.AreNotEqual(originalId, fixture.Layout.ItemIdentities[name].FileId);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name));

        fixture.Set("_isSafeModeActive", false);
        Assert.IsTrue((bool)fixture.Invoke("ApplyEnabledOrganizationRules")!);
        AssertActionApplied(fixture, rule, name);
        Assert.AreEqual(UserRuleLifecycle.Enabled, rule.Lifecycle);
        Assert.AreEqual("replacement", File.ReadAllText(path));
    }

    private static UserOrganizationRuleInfo AddRule(
        DesktopPathRefreshTests.Fixture fixture, OrganizationRuleActionKind action)
    {
        var rule = new UserOrganizationRuleInfo
        {
            Name = "预览身份规则", Extensions = [".txt"], ActionKind = action,
            ActionTargetName = action == OrganizationRuleActionKind.SendToInbox ? string.Empty : "规则目标"
        };
        fixture.Layout.UserRules.Add(rule);
        return rule;
    }

    private static void AssertActionApplied(
        DesktopPathRefreshTests.Fixture fixture, UserOrganizationRuleInfo rule, string name)
    {
        switch (rule.ActionKind)
        {
            case OrganizationRuleActionKind.AddTag:
                CollectionAssert.Contains(fixture.Layout.ItemTags[name], "规则目标");
                break;
            case OrganizationRuleActionKind.AddToVirtualGroup:
                Assert.IsTrue(fixture.Layout.Groups.Any(group => group.UserRuleId == rule.Id && group.ItemNames.Contains(name)));
                break;
            case OrganizationRuleActionKind.SendToInbox:
                Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[name].ReviewState);
                break;
        }
    }
}
