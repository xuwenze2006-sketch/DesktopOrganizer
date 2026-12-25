using System.IO;
using System.Windows;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class AutoClassificationContinuityTests
{
    [STATestMethod]
    [DataRow("rename")]
    [DataRow("replace")]
    [DataRow("new")]
    [DataRow("first-scan")]
    public void Preview_SynchronizesTheDesktopBeforeOfferingCategories(string change)
    {
        using var f = new Fixture();
        f.WriteLayoutItems();
        f.SeedLayout();
        if (change != "first-scan") f.Refresh();
        const string original = "grouped.txt";
        const string next = "renamed.txt";
        f.Layout.ItemTags[original] = ["重要"];
        if (change == "rename")
            File.Move(Path.Combine(f.UserA, original), Path.Combine(f.UserA, next));
        if (change == "replace")
        {
            File.Move(Path.Combine(f.UserA, original), Path.Combine(f.Root, original));
            File.WriteAllText(Path.Combine(f.UserA, original), "替换");
        }
        if (change == "new") File.WriteAllText(Path.Combine(f.UserA, next), "new");
        int prompts = 0;
        string? prompt = null;
        f.Classify(message =>
        {
            prompts++;
            prompt = message;
            return MessageBoxResult.Yes;
        });
        f.WaitForRefreshIdle();
        Assert.AreEqual(1, prompts);
        Assert.IsTrue(f.Layout.InboxBaselineEstablished);
        Assert.AreEqual(f.Items.Count, f.Layout.ItemIdentities.Count);
        string manualName = change == "rename" ? next : original;
        var group = f.Layout.Groups.Single(g => !g.IsAutoCategory);
        CollectionAssert.AreEqual(new[] { manualName }, group.ItemNames);
        if (change == "replace") Assert.IsFalse(f.Layout.ItemTags.ContainsKey(original));
        else Assert.Contains("重要", f.Layout.ItemTags[manualName]);
        if (change == "new") Assert.IsTrue(f.Layout.InboxItems.ContainsKey(next));
        StringAssert.Contains(prompt, change == "new" ? "2 个可分类项目" : "1 个可分类项目");
        Assert.IsTrue(f.Layout.Groups.Any(g => g.IsAutoCategory && g.ItemNames.Contains("free.txt")));
    }

    [STATestMethod]
    [DataRow("workspace")]
    [DataRow("manual")]
    [DataRow("defer")]
    [DataRow("leave")]
    [DataRow("accept")]
    [DataRow("moved")]
    [DataRow("tags")]
    [DataRow("timestamp")]
    public void Preview_RechecksTheDestinationsAndReviewDecisions(string change)
    {
        using var f = new Fixture();
        f.Refresh();
        f.WriteLayoutItems();
        f.Refresh();
        var target = new GroupInfo { Name = "手动" };
        f.Layout.Groups.Add(target);
        const string name = "free.txt";
        var expected = f.Layout.ItemIdentities[name];
        string? accepted = null;
        string message = "";
        bool succeeded = true;
        f.Classify(_ =>
        {
            switch (change)
            {
                case "workspace": WorkspaceLayoutManager.CreateAndActivate(f.Layout, "另一个", DateTime.UtcNow); break;
                case "manual": succeeded = f.Window.TryMoveInboxItemToManualGroup(name, target.Id, expected, out message); break;
                case "defer": succeeded = f.Window.TryDeferInboxItem(name, expected, out message); break;
                case "leave": succeeded = f.Window.TryLeaveInboxItemOnDesktop(name, expected, out message); break;
                case "accept": succeeded = f.Window.TryAcceptInboxSuggestion(name, expected, out message); break;
                case "moved": f.Layout.FreeIcons[name].X += 120; break;
                case "tags": f.Layout.ItemTags[name] = ["新标签"]; break;
                case "timestamp": f.Layout.InboxItems[name].UpdatedUtc = DateTime.UtcNow.AddMinutes(1); break;
            }
            accepted = f.LayoutPositionsAndGroups();
            return MessageBoxResult.Yes;
        });
        f.WaitForRefreshIdle();
        Assert.IsTrue(succeeded, message);
        if (change is "tags" or "timestamp")
        {
            Assert.AreEqual(2, f.Layout.Groups.Single(g => g.IsAutoCategory).ItemNames.Count);
            if (change == "tags") Assert.Contains("新标签", f.Layout.ItemTags[name]);
        }
        else
        {
            Assert.AreEqual(accepted, f.LayoutPositionsAndGroups());
            StringAssert.Contains(f.Window.StatusText.Text, "重新预览");
        }
        Assert.IsFalse(f.Field<bool>("_autoClassifyInProgress"));
    }

    [STATestMethod]
    [DataRow("member")]
    [DataRow("position")]
    [DataRow("review")]
    [DataRow("other-workspace")]
    [DataRow("cancel")]
    [DataRow("accept")]
    public void Clear_OnlyDissolvesTheReviewedLayout(string change)
    {
        using var f = new Fixture();
        f.Refresh();
        f.WriteLayoutItems();
        f.Refresh();
        f.Classify(_ => MessageBoxResult.Yes);
        const string name = "free.txt";
        string? expected = null;
        int confirmations = 0;
        f.Invoke("ConfirmClearAutoClassification", (Func<string, MessageBoxResult>)(text =>
        {
            confirmations++;
            StringAssert.Contains(text, "2 个项目");
            switch (change)
            {
                case "member": f.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name); break;
                case "position": f.Layout.AutoClassificationOriginalPositions[name].X += 130; break;
                case "review": f.Layout.InboxItems[name].ReviewState = InboxReviewState.Deferred; break;
                case "other-workspace": WorkspaceLayoutManager.CreateAndActivate(f.Layout, "另一桌面", DateTime.UtcNow); break;
            }
            expected = f.LayoutPositionsAndGroups();
            return change == "cancel" ? MessageBoxResult.No : MessageBoxResult.Yes;
        }));
        Assert.AreEqual(1, confirmations);
        if (change == "accept")
        {
            Assert.IsEmpty(f.Layout.Groups);
            Assert.HasCount(2, f.Layout.FreeIcons);
        }
        else Assert.AreEqual(expected, f.LayoutPositionsAndGroups());
    }

    [STATestMethod]
    [DataRow("file")]
    [DataRow("classify")]
    [DataRow("closing")]
    [DataRow("unreadable")]
    [DataRow("drag")]
    [DataRow("new-group")]
    [DataRow("replaced-group")]
    public void Clear_RechecksBusyStateAndTheConfirmedGroupSet(string change)
    {
        using var f = new Fixture();
        f.WriteLayoutItems();
        f.Refresh();
        f.Classify(_ => MessageBoxResult.Yes);
        var reviewed = f.Layout.Groups.Where(g => g.IsAutoCategory).ToArray();
        Assert.HasCount(1, reviewed);
        switch (change)
        {
            case "file": f.Set("_fileOperationCount", 1); break;
            case "classify": f.Set("_autoClassifyInProgress", true); break;
            case "closing": f.Set("_isClosing", true); break;
            case "unreadable": f.Set("_desktopScanUnavailable", true); break;
            case "drag": f.Set("_isControlPanelDragging", true); break;
            case "new-group": f.Layout.Groups.Add(new() { IsAutoCategory = true, AutoCategoryKey = "other" }); break;
            case "replaced-group": f.Layout.Groups[0] = new() { IsAutoCategory = true, ItemNames = ["free.txt"] }; break;
        }
        string current = f.LayoutPositionsAndGroups();
        f.Invoke("ClearAutoClassificationAfterConfirmation", (object)reviewed);
        Assert.AreEqual(current, f.LayoutPositionsAndGroups());
    }
}
