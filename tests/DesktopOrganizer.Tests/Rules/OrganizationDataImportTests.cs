using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Text.Json;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class OrganizationDataImportTests
{
    [STATestMethod]
    public void Import_FileReplacedDuringConfirmation_SkipsOldTagsAndImportsUnchangedItem()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string replacedName = "report.txt";
        const string unchangedName = "keep.txt";
        string replacedPath = Path.Combine(fixture.UserA, replacedName);
        string unchangedPath = Path.Combine(fixture.UserA, unchangedName);
        string originalBackupPath = Path.Combine(fixture.Root, "original-report.txt");
        File.WriteAllText(replacedPath, "original report content");
        File.WriteAllText(unchangedPath, "unchanged file content");
        fixture.Refresh();
        string? originalIdentity = fixture.Layout.ItemIdentities[replacedName].FileId;
        string? unchangedIdentity = fixture.Layout.ItemIdentities[unchangedName].FileId;
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalIdentity));
        Assert.IsFalse(string.IsNullOrWhiteSpace(unchangedIdentity));
        fixture.Layout.ItemTags[replacedName] = ["原有标签"];
        var data = new OrganizationDataExport
        {
            Tags = new Dictionary<string, List<string>>
            {
                [replacedName] = ["旧报告导出标签"],
                [unchangedName] = ["正常导入标签"]
            },
            TagIdentities = new Dictionary<string, DesktopItemIdentityInfo>
            {
                [replacedName] = fixture.Layout.ItemIdentities[replacedName],
                [unchangedName] = fixture.Layout.ItemIdentities[unchangedName]
            }
        };
        (string importPath, string importJson) = WriteImport(fixture, data);
        int confirmations = 0;

        bool imported = fixture.Window.TryImportOrganizationDataFromFile(importPath, _ =>
        {
            confirmations++;
            // 保留原文件，避免删除后创建碰巧复用文件 ID；替换和刷新都走真实文件路径。
            File.Move(replacedPath, originalBackupPath);
            File.WriteAllText(replacedPath, "replacement report content");
            fixture.Refresh();
            Assert.AreNotEqual(originalIdentity, fixture.Layout.ItemIdentities[replacedName].FileId);
            Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(replacedName),
                "完整刷新应先清除原项标签，导入不能再把旧标签写回替代项。");
            return true;
        }, out string message);

        Assert.IsTrue(imported, message);
        Assert.AreEqual(1, confirmations);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(replacedName),
            "确认前匹配的旧身份已经失效，旧文件标签不得落到同名新文件。");
        CollectionAssert.AreEqual(new[] { "正常导入标签" }, fixture.Layout.ItemTags[unchangedName]);
        Assert.AreEqual(unchangedIdentity, fixture.Layout.ItemIdentities[unchangedName].FileId);
        Assert.AreEqual("original report content", File.ReadAllText(originalBackupPath));
        Assert.AreEqual("replacement report content", File.ReadAllText(replacedPath));
        Assert.AreEqual("unchanged file content", File.ReadAllText(unchangedPath));
        Assert.AreEqual(importJson, File.ReadAllText(importPath));
    }

    [STATestMethod]
    public void Import_Cancel_PreservesCurrentLayoutAndSourceFiles()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string itemName = "cancel.txt";
        string itemPath = Path.Combine(fixture.UserA, itemName);
        File.WriteAllText(itemPath, "keep real file after cancellation");
        fixture.Refresh();
        fixture.Layout.UserRules.Add(CreateRule("existing-rule", UserRuleLifecycle.Enabled));
        fixture.Layout.ItemTags[itemName] = ["保留当前标签"];
        _ = WorkspaceLayoutManager.CreateAndActivate(fixture.Layout, "当前工作区", DateTime.UnixEpoch);
        var data = new OrganizationDataExport
        {
            Rules = [CreateRule("imported-rule", UserRuleLifecycle.Enabled)],
            Tags = new Dictionary<string, List<string>> { [itemName] = ["取消的标签"] },
            TagIdentities = new Dictionary<string, DesktopItemIdentityInfo>
            {
                [itemName] = fixture.Layout.ItemIdentities[itemName]
            }
        };
        (string importPath, string importJson) = WriteImport(fixture, data);
        string before = JsonSerializer.Serialize(fixture.Layout);
        int confirmations = 0;

        bool imported = fixture.Window.TryImportOrganizationDataFromFile(importPath, _ =>
        {
            confirmations++;
            return false;
        }, out _);

        Assert.IsFalse(imported);
        Assert.AreEqual(1, confirmations);
        Assert.AreEqual(before, JsonSerializer.Serialize(fixture.Layout));
        Assert.AreEqual("keep real file after cancellation", File.ReadAllText(itemPath));
        Assert.AreEqual(importJson, File.ReadAllText(importPath));
    }

    [STATestMethod]
    public void Import_UnchangedIdentity_AppliesTagsAndResetsEveryRuleToDraft()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string itemName = "stable.txt";
        string itemPath = Path.Combine(fixture.UserA, itemName);
        File.WriteAllText(itemPath, "keep real file after import");
        fixture.Refresh();
        string? originalIdentity = fixture.Layout.ItemIdentities[itemName].FileId;
        Assert.IsFalse(string.IsNullOrWhiteSpace(originalIdentity));
        fixture.Layout.UserRules.Add(CreateRule("old-rule", UserRuleLifecycle.Enabled));
        fixture.Layout.ItemTags[itemName] = ["待替换标签"];
        var data = new OrganizationDataExport
        {
            Rules =
            [
                CreateRule("draft-rule", UserRuleLifecycle.Draft),
                CreateRule("previewed-rule", UserRuleLifecycle.Previewed),
                CreateRule("trial-rule", UserRuleLifecycle.TrialApplied),
                CreateRule("enabled-rule", UserRuleLifecycle.Enabled)
            ],
            Tags = new Dictionary<string, List<string>> { [itemName] = ["导入标签"] },
            TagIdentities = new Dictionary<string, DesktopItemIdentityInfo>
            {
                [itemName] = fixture.Layout.ItemIdentities[itemName]
            }
        };
        (string importPath, string importJson) = WriteImport(fixture, data);

        bool imported = fixture.Window.TryImportOrganizationDataFromFile(importPath, _ => true, out string message);

        Assert.IsTrue(imported, message);
        CollectionAssert.AreEqual(new[] { "导入标签" }, fixture.Layout.ItemTags[itemName]);
        CollectionAssert.AreEqual(
            new[] { "draft-rule", "previewed-rule", "trial-rule", "enabled-rule" },
            fixture.Layout.UserRules.Select(rule => rule.Id).ToArray());
        foreach (UserOrganizationRuleInfo rule in fixture.Layout.UserRules)
        {
            Assert.AreEqual(UserRuleLifecycle.Draft, rule.Lifecycle);
            Assert.IsNull(rule.LastPreviewUtc);
            Assert.IsNull(rule.LastTrialRunUtc);
        }
        Assert.AreEqual(originalIdentity, fixture.Layout.ItemIdentities[itemName].FileId);
        Assert.AreEqual("keep real file after import", File.ReadAllText(itemPath));
        Assert.AreEqual(importJson, File.ReadAllText(importPath));
    }

    [STATestMethod]
    public void Import_SameRuleId_DetachesEveryWorkspaceAndKeepsGroupsManualAfterSwitch()
    {
        using var fixture = new DesktopPathRefreshTests.Fixture();
        const string itemName = "grouped.txt";
        const string ruleId = "shared-rule";
        const string groupId = "existing-rule-group";
        string itemPath = Path.Combine(fixture.UserA, itemName);
        File.WriteAllText(itemPath, "keep grouped file content");
        fixture.Refresh();
        UserOrganizationRuleInfo originalRule = CreateRule(ruleId, UserRuleLifecycle.TrialApplied);
        originalRule.ActionKind = OrganizationRuleActionKind.AddToVirtualGroup;
        originalRule.ActionTargetName = "原规则分组";
        fixture.Layout.UserRules.Add(originalRule);
        fixture.Layout.Groups.Clear();
        fixture.Layout.Groups.Add(new GroupInfo
        {
            Id = groupId,
            Name = "原规则分组",
            UserRuleId = ruleId,
            ItemNames = [itemName],
            IsSizeLocked = true
        });
        fixture.Layout.FreeIcons.Remove(itemName);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        WorkspaceProfileInfo active = WorkspaceLayoutManager.CreateAndActivate(
            fixture.Layout, "当前", DateTime.UnixEpoch);
        WorkspaceProfileInfo inactive = WorkspaceLayoutManager.Duplicate(
            fixture.Layout, active.Id, "未激活一", DateTime.UnixEpoch)!;
        WorkspaceProfileInfo another = WorkspaceLayoutManager.Duplicate(
            fixture.Layout, active.Id, "未激活二", DateTime.UnixEpoch)!;
        UserOrganizationRuleInfo importedRule = CreateRule(ruleId, UserRuleLifecycle.Enabled);
        importedRule.ActionKind = OrganizationRuleActionKind.AddToVirtualGroup;
        importedRule.ActionTargetName = "导入后的规则目标";
        var data = new OrganizationDataExport { Rules = [importedRule] };
        (string importPath, string importJson) = WriteImport(fixture, data);

        bool imported = fixture.Window.TryImportOrganizationDataFromFile(importPath, _ => true, out string message);

        Assert.IsTrue(imported, message);
        Assert.AreEqual(ruleId, fixture.Layout.UserRules.Single().Id,
            "必须保留导入文件中的同一规则 ID，避免测试只覆盖孤立 ID 的常规清理。");
        Assert.AreEqual(UserRuleLifecycle.Draft, fixture.Layout.UserRules.Single().Lifecycle);
        AssertAllGroupsAreDetached(fixture.Layout, itemName);
        foreach (string workspaceId in new[] { inactive.Id, another.Id, active.Id })
        {
            Assert.IsTrue(fixture.Window.TryActivateWorkspace(workspaceId, out string error), error);
            fixture.WaitForRefreshIdle();
            Assert.AreEqual(workspaceId, fixture.Layout.ActiveWorkspaceId);
            AssertAllGroupsAreDetached(fixture.Layout, itemName);
            Assert.IsTrue(fixture.Window.GetManualInboxGroups().Any(group => group.Id == groupId),
                "切换后保留下来的旧分组必须仍可作为手工归组目标。");
        }
        Assert.AreEqual("keep grouped file content", File.ReadAllText(itemPath));
        Assert.AreEqual(importJson, File.ReadAllText(importPath));
    }

    private static void AssertAllGroupsAreDetached(AppLayoutData layout, string itemName)
    {
        GroupInfo current = layout.Groups.Single();
        Assert.IsNull(current.UserRuleId);
        Assert.AreEqual("原规则分组", current.Name);
        CollectionAssert.AreEqual(new[] { itemName }, current.ItemNames);
        Assert.HasCount(3, layout.Workspaces);
        foreach (WorkspaceProfileInfo workspace in layout.Workspaces)
        {
            GroupInfo saved = workspace.Layout.Groups.Single();
            Assert.IsNull(saved.UserRuleId, $"工作区 {workspace.Name} 的旧规则关联必须解除。");
            Assert.AreEqual("原规则分组", saved.Name);
            CollectionAssert.AreEqual(new[] { itemName }, saved.ItemNames);
        }
    }

    private static UserOrganizationRuleInfo CreateRule(string id, UserRuleLifecycle lifecycle) => new()
    {
        Id = id,
        Name = id,
        Extensions = [".txt"],
        ActionKind = OrganizationRuleActionKind.AddTag,
        ActionTargetName = "规则标签",
        Lifecycle = lifecycle,
        LastPreviewUtc = DateTime.UnixEpoch.AddMinutes(1),
        LastTrialRunUtc = DateTime.UnixEpoch.AddMinutes(2)
    };

    private static (string Path, string Json) WriteImport(
        DesktopPathRefreshTests.Fixture fixture, OrganizationDataExport data)
    {
        string path = Path.Combine(fixture.Root, "organization.json");
        string json = JsonSerializer.Serialize(data);
        File.WriteAllText(path, json);
        return (path, json);
    }
}
