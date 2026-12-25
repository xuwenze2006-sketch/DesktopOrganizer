using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RuleExecutionContinuityWindowTests
{
    [STATestMethod]
    [DataRow("undo")]
    [DataRow("requeued")]
    public void Execute_RejectsPendingUndoOrNewInboxEntryUnderSameName(string change)
    {
        using var f = new Fixture();
        const string name = "sample.txt";
        f.Refresh();
        File.WriteAllText(Path.Combine(f.UserA, name), "original");
        f.Refresh();
        var rule = AddRule(f);
        rule.ActionKind = OrganizationRuleActionKind.AddToVirtualGroup;
        rule.Lifecycle = UserRuleLifecycle.Previewed;
        Assert.IsTrue(f.Window.TryBuildUserRulePreview(rule.Id, out var preview, out string error), error);
        Assert.IsNotNull(preview);
        Assert.HasCount(1, preview.ExecutionPlan.Actions);
        if (change == "undo") f.Layout.UndoItemsAwaitingScan.Add(name);
        else f.Layout.InboxItems[name].DetectedUtc = f.Layout.InboxItems[name].DetectedUtc.AddMinutes(1);
        string before = JsonSerializer.Serialize(f.Layout);
        Assert.IsFalse(f.Window.TryExecuteUserRuleOnce(rule.Id, preview, out error));
        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        if (change != "undo") return;
        rule.Lifecycle = UserRuleLifecycle.Enabled;
        f.Set("_isSafeModeActive", false);
        Assert.IsFalse((bool)f.Invoke("ApplyEnabledOrganizationRules")!);
        Assert.AreEqual(UserRuleLifecycle.Enabled, rule.Lifecycle);
        f.Refresh();
        Assert.Contains(name, f.Layout.Groups.Single(g => g.UserRuleId == rule.Id).ItemNames);
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("missing")]
    [DataRow("shadow")]
    [DataRow("identity-gap")]
    [DataRow("path")]
    [DataRow("close")]
    [DataRow("editor")]
    [DataRow("busy")]
    [DataRow("same-file")]
    public void Execute_RechecksPlannedFilesWithoutWaitingForWatcher(string change)
    {
        using var f = new Fixture();
        const string name = "z.txt";
        string path = Path.Combine(change == "shadow" ? f.Common : f.UserA, name);
        File.WriteAllText(path, "original");
        File.WriteAllText(Path.Combine(f.UserA, "a.txt"), "retained");
        f.Refresh();
        var rule = AddRule(f);
        rule.Lifecycle = UserRuleLifecycle.Previewed;
        string before = JsonSerializer.Serialize(f.Layout);
        DesktopIdentityContinuityTests.IdentityReadGap? gap = null;
        RuleManagerWindow? manager = null;
        int prompts = 0;
        manager = new RuleManagerWindow(f.Window, showPreview: (preview, purpose) =>
        {
            prompts++;
            Assert.AreEqual(RulePreviewPurpose.ExecuteOnce, purpose);
            Assert.HasCount(2, preview.ExecutionPlan.Actions);
            switch (change)
            {
                case "replace":
                    File.Move(path, Path.Combine(f.Root, "original.txt"));
                    File.WriteAllText(path, "replacement");
                    break;
                case "missing": File.Move(path, Path.Combine(f.Root, "outside.txt")); break;
                case "shadow": File.WriteAllText(Path.Combine(f.UserA, name), "user"); break;
                case "identity-gap": gap = new DesktopIdentityContinuityTests.IdentityReadGap(path); break;
                case "path": f.UserPath = f.UserB; break;
                case "close": manager!.Close(); break;
                case "editor": manager!.RuleNameBox.Text = "未保存修改"; break;
                case "busy": f.Set("_fileOperationCount", 1); break;
                case "same-file": File.AppendAllText(path, " edited"); break;
            }
            return true;
        });
        try { Review(manager, RulePreviewPurpose.ExecuteOnce); }
        finally { gap?.Dispose(); }
        Assert.AreEqual(1, prompts);
        if (change == "same-file")
        {
            Assert.AreEqual(UserRuleLifecycle.TrialApplied, rule.Lifecycle);
            Assert.Contains("资料", f.Layout.ItemTags[name]);
            Assert.Contains("资料", f.Layout.ItemTags["a.txt"]);
            return;
        }
        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        Assert.AreEqual(UserRuleLifecycle.Previewed, rule.Lifecycle);
        if (change == "editor") Assert.AreEqual("未保存修改", manager.RuleNameBox.Text);
        if (change is not ("editor" or "close")) Assert.IsTrue(manager.ExecuteOnceButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow("accept")]
    [DataRow("cancel")]
    [DataRow("rule")]
    [DataRow("selection")]
    [DataRow("workspace")]
    public void ConfirmDraft_OnlyRecordsReviewedRule(string change)
    {
        using var f = new Fixture();
        File.WriteAllText(Path.Combine(f.UserA, "a.txt"), "retained");
        f.Refresh();
        var rule = AddRule(f);
        f.Layout.UserRules.Add(new() { Name = "B", Extensions = [".pdf"] });
        RuleManagerWindow? manager = null;
        manager = new RuleManagerWindow(f.Window, showPreview: (preview, purpose) =>
        {
            Assert.AreEqual(rule.Id, preview.RuleId);
            Assert.AreEqual(RulePreviewPurpose.ConfirmPreview, purpose);
            switch (change)
            {
                case "cancel": return false;
                case "selection": manager!.RuleList.SelectedIndex = 1; break;
                case "workspace": WorkspaceLayoutManager.CreateAndActivate(f.Layout, "新工作区", DateTime.UtcNow); break;
                case "rule": rule.NameContains = "a"; break;
            }
            return true;
        });
        Review(manager, RulePreviewPurpose.ConfirmPreview);
        Assert.AreEqual(change == "accept" ? UserRuleLifecycle.Previewed : UserRuleLifecycle.Draft, rule.Lifecycle);
        Assert.IsEmpty(f.Layout.ItemTags);
        if (change == "selection") Assert.AreEqual("B", manager.RuleNameBox.Text);
    }

    private static UserOrganizationRuleInfo AddRule(Fixture f)
    {
        var rule = new UserOrganizationRuleInfo
        {
            Name = "A", Extensions = [".txt"], ActionKind = OrganizationRuleActionKind.AddTag,
            ActionTargetName = "资料"
        };
        f.Layout.UserRules.Add(rule);
        return rule;
    }

    private static void Review(RuleManagerWindow window, RulePreviewPurpose purpose)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        try
        {
            var task = window.ReviewRuleAsync(purpose);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (!task.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(10))
            {
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                Thread.Sleep(1);
            }
            Assert.IsTrue(task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}
