using System.Reflection;
using System.Text.Json;
using System.Windows;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class WorkspaceTransitionTests
{
    [STATestMethod]
    [DataRow("duplicate", "_fileOperationCount")]
    [DataRow("overwrite", "_fileOperationCount")]
    [DataRow("delete", "_fileOperationCount")]
    [DataRow("create", "_autoClassifyInProgress")]
    [DataRow("overwrite", "_autoClassifyInProgress")]
    [DataRow("create", "_isControlPanelDragging")]
    [DataRow("activate", "_isRecycleBinWidgetDragging")]
    [DataRow("activate", "_folderPortalDragCaptureElement")]
    [DataRow("overwrite", "_pendingIconDragElement")]
    [DataRow("create", "_isClosing")]
    [DataRow("activate", "_isClosing")]
    public void BusyLayout_DoesNotCaptureDeleteOrSwitch(string operation, string field)
    {
        using var f = new Fixture();
        Prepare(f);
        var snapshot = f.Field<object>("_lastSmartLayoutSnapshot");
        var before = JsonSerializer.Serialize(f.Layout);
        f.Set(field, field switch
        {
            "_fileOperationCount" => 1,
            "_folderPortalDragCaptureElement" or "_pendingIconDragElement" => new System.Windows.Controls.Border(),
            _ => true
        });
        string error;
        bool applied = operation switch
        {
            "create" => f.Window.TryCreateWorkspace("新增", out error),
            "duplicate" => f.Window.TryDuplicateWorkspace("a", "副本", out _, out error),
            "overwrite" => f.Window.TryOverwriteWorkspace("b", out error),
            "delete" => f.Window.TryDeleteWorkspace("a", out error),
            _ => f.Window.TryActivateWorkspace("b", out error)
        };
        Assert.IsFalse(applied);
        Assert.IsFalse(string.IsNullOrWhiteSpace(error));
        Assert.AreEqual(before, JsonSerializer.Serialize(f.Layout));
        Assert.IsFalse(f.Field<bool>("_layoutDirty"));
        Assert.AreSame(snapshot, f.Field<object>("_lastSmartLayoutSnapshot"));
        Assert.IsTrue(f.Window.UndoSmartLayoutButton.IsEnabled);
    }

    [STATestMethod]
    [DataRow("create", false)]
    [DataRow("delete-current", false)]
    [DataRow("delete-other", true)]
    [DataRow("rename", true)]
    [DataRow("duplicate", true)]
    [DataRow("overwrite", true)]
    public void Undo_BelongsToTheActiveWorkspaceOnly(string operation, bool keep)
    {
        using var f = new Fixture();
        Prepare(f);
        var snapshot = f.Field<object>("_lastSmartLayoutSnapshot");
        string error;
        bool applied = operation switch
        {
            "create" => f.Window.TryCreateWorkspace("新增", out error),
            "delete-current" => f.Window.TryDeleteWorkspace("a", out error),
            "delete-other" => f.Window.TryDeleteWorkspace("b", out error),
            "rename" => f.Window.TryRenameWorkspace("a", "新名称", out error),
            "duplicate" => f.Window.TryDuplicateWorkspace("a", "副本", out _, out error),
            _ => f.Window.TryOverwriteWorkspace("b", out error)
        };
        Assert.IsTrue(applied, error);
        Assert.AreEqual(keep, f.Window.UndoSmartLayoutButton.IsEnabled);
        Assert.AreSame(keep ? snapshot : null, f.Field<object?>("_lastSmartLayoutSnapshot"));
        Assert.AreEqual("当前", f.Layout.Groups.Single().Name);
    }

    [STATestMethod]
    public void Switch_DiscardsOldSelectionAnchorsEvenWhenGroupIdsMatch()
    {
        using var f = new Fixture();
        Prepare(f);
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.Add("旧项.txt");
        f.Set("_lastIconMenuAnchor", "旧项.txt");
        f.Set("_groupRangeSelectionAnchor", new GroupRangeSelectionAnchor("same", "旧项.txt"));
        Assert.IsTrue(f.Window.TryActivateWorkspace("b", out var error), error);
        Assert.AreEqual("b", f.Layout.ActiveWorkspaceId);
        Assert.IsEmpty(selected);
        Assert.IsNull(f.Field<object?>("_groupRangeSelectionAnchor"));
        Assert.IsNull(f.Field<object?>("_lastIconMenuAnchor"));
        Assert.IsFalse(f.Window.UndoSmartLayoutButton.IsEnabled);
        f.WaitForRefreshIdle();
    }

    [STATestMethod]
    [DataRow("Overwrite", "target")]
    [DataRow("Overwrite", "source")]
    [DataRow("Overwrite", "auto")]
    [DataRow("Overwrite", "selection")]
    [DataRow("Delete", "target")]
    [DataRow("Delete", "selection")]
    [DataRow("Delete", "timestamp")]
    [DataRow("Overwrite", "timestamp")]
    public void Confirm_OnlyAppliesToReviewedContentsAndSelection(string operation, string change)
    {
        using var f = new Fixture();
        Prepare(f);
        WorkspaceManagerWindow? manager = null;
        var other = f.Layout.Workspaces.Single(w => w.Id == "b");
        int prompts = 0;
        string? expected = null;
        manager = new WorkspaceManagerWindow(f.Window, showConfirmation: (_, _, _, _, _, fallback) =>
        {
            prompts++;
            Assert.AreEqual(MessageBoxResult.Cancel, fallback);
            switch (change)
            {
                case "target": other.Layout.Groups[0].X += 20; break;
                case "source": f.Layout.Groups[0].X += 20; break;
                case "auto": other.Layout.AutoClassificationOriginalPositions["x.txt"] = new() { X = 120 }; break;
                case "selection": manager!.WorkspaceList.SelectedIndex = 0; break;
                case "timestamp": other.UpdatedUtc = other.UpdatedUtc.AddSeconds(1); break;
            }
            expected = JsonSerializer.Serialize(f.Layout);
            return MessageBoxResult.OK;
        });
        Invoke(manager, operation);
        Assert.AreEqual(1, prompts);
        if (change != "timestamp")
        {
            Assert.AreEqual(expected, JsonSerializer.Serialize(f.Layout));
            Assert.IsFalse(f.Field<bool>("_layoutDirty"));
            Assert.AreEqual(change == "selection" ? 0 : 1, manager.WorkspaceList.SelectedIndex);
            StringAssert.Contains(manager.SwitchImpactText.Text, "变化");
        }
        else if (operation == "Delete") Assert.HasCount(1, f.Layout.Workspaces);
        else Assert.AreEqual("当前", other.Layout.Groups.Single().Name);
    }

    internal static void Prepare(Fixture f)
    {
        f.Set("_layoutWriteProtected", true);
        f.Layout.Groups.Clear();
        f.Layout.Groups.Add(new GroupInfo { Id = "same", Name = "当前", X = 100 });
        f.Layout.Workspaces.Clear();
        f.Layout.Workspaces.Add(new() { Id = "a", Name = "A", Layout = WorkspaceLayoutManager.Capture(f.Layout) });
        f.Layout.Workspaces.Add(new() { Id = "b", Name = "B", Layout = WorkspaceLayoutManager.Capture(f.Layout) });
        f.Layout.Workspaces[1].Layout.Groups.Single().Name = "目标";
        f.Layout.ActiveWorkspaceId = "a";
        f.Invoke("SetSmartLayoutUndoSnapshot", f.Invoke("CaptureGroupLayoutSnapshot")!);
    }

    internal static void Invoke(WorkspaceManagerWindow window, string action)
    {
        window.WorkspaceList.SelectedIndex = 1;
        typeof(WorkspaceManagerWindow).GetMethod(action + "_Click", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(window, [window, new RoutedEventArgs()]);
    }
}

[TestClass]
public sealed class WorkspaceSwitchConfirmationTests
{
    [STATestMethod]
    [DataRow("cancel")]
    [DataRow("busy-before")]
    [DataRow("busy-during")]
    [DataRow("source")]
    [DataRow("target")]
    [DataRow("closed")]
    [DataRow("accept")]
    public void Activate_RefreshesReviewAndKeepsOriginalOnStaleConfirmation(string change)
    {
        using var f = new Fixture();
        WorkspaceTransitionTests.Prepare(f);
        if (change == "busy-before") f.Set("_fileOperationCount", 1);
        int prompts = 0;
        var manager = new WorkspaceManagerWindow(f.Window, showConfirmation: (owner, message, title, buttons, icon, fallback) =>
        {
            prompts++;
            Assert.AreEqual(MessageBoxResult.Cancel, fallback);
            Assert.AreEqual("切换工作区", title);
            Assert.AreEqual(MessageBoxButton.OKCancel, buttons);
            StringAssert.Contains(message, "分组 2 个");
            switch (change)
            {
                case "cancel": return MessageBoxResult.Cancel;
                case "busy-during": f.Set("_fileOperationCount", 1); break;
                case "source": f.Layout.Groups.Single().X += 20; break;
                case "target": f.Layout.Workspaces[1].Layout.Groups[0].X += 20; break;
                case "closed": owner.Close(); break;
            }
            return MessageBoxResult.OK;
        });
        // 列表打开后，另一项文件操作已完成回填。确认中应使用最新数量。
        f.Layout.Workspaces[1].Layout.Groups.Add(new() { Id = "restored", Name = "已恢复" });
        WorkspaceTransitionTests.Invoke(manager, "Activate");
        Assert.AreEqual(change == "busy-before" ? 0 : 1, prompts);
        bool switched = change == "accept";
        Assert.AreEqual(switched ? "b" : "a", f.Layout.ActiveWorkspaceId);
        Assert.AreEqual(switched, f.Field<bool>("_layoutDirty"));
        Assert.AreEqual(!switched, f.Window.UndoSmartLayoutButton.IsEnabled);
        if (change.StartsWith("busy", StringComparison.Ordinal))
            StringAssert.Contains(manager.SwitchImpactText.Text, "真实文件任务");
        f.WaitForRefreshIdle();
    }
}
