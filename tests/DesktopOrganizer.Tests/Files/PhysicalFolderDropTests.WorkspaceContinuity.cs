using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    // 在 STA 完成和 Background 扫描回填之间执行真实的重建、工作区切换和布局保存。
    [STATestMethod]
    [DataRow("rebuild")]
    [DataRow("switch-group")]
    [DataRow("switch-free")]
    [DataRow("duplicate")]
    public void WorkspaceContinuity_UndoBeforeScanKeepsPlacementDuringRebuildOrSwitch(string action)
    {
        using var f = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        f.PrepareGroupedDrag();
        f.Invoke("ResetAllInteractionState", true);
        f.Synchronize();
        f.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name);
        f.Layout.ItemTags[name] = ["工作区标签"];
        Assert.IsTrue(f.Window.TryCreateWorkspace("原分组", out string error), error);
        var first = f.Layout.ActiveWorkspaceId!;
        Assert.IsTrue(f.Window.TryCreateWorkspace("另一位置", out error), error);
        var second = f.Layout.ActiveWorkspaceId!;
        if (action == "switch-free")
        {
            var alternative = f.Layout.Workspaces.Single(w => w.Id == first).Layout;
            WorkspaceLayoutManager.RemovePlacement(alternative, name);
            alternative.FreeIcons[name] = new IconPosition { X = 830, Y = 230 };
        }
        f.DetachGroupedSource();
        f.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        f.WaitForOperationsAndRefresh();
        Assert.IsFalse(f.Field<Dictionary<string, string>>("_desktopItems").ContainsKey(name));
        Assert.IsTrue((bool)f.Invoke("QueueUndoLastFileMove")!);
        f.PumpForegroundUntil(() => f.Field<int>("_fileOperationCount") == 0);
        Assert.IsTrue(f.Window.IsDesktopRefreshRunning);
        Assert.Contains(name, f.Layout.Groups.Single().ManuallyAssignedItemNames);
        if (action == "duplicate")
        {
            Assert.IsTrue(f.Window.TryDuplicateWorkspace(second, "副本", out var copy, out error), error);
            Assert.IsTrue(f.Window.TryActivateWorkspace(copy, out error), error);
        }
        else if (action == "rebuild") f.Rebuild();
        else Assert.IsTrue(f.Window.TryActivateWorkspace(first, out error), error);
        f.PersistLayout();
        var beforeScan = LayoutJsonSerializer.Deserialize(File.ReadAllText(f.LayoutPath)).Layout;
        f.WaitForOperationsAndRefresh();
        f.PersistLayout();
        f.ReloadSavedLayout();
        foreach (var layout in new[] { beforeScan, f.Layout })
        {
            Assert.Contains("工作区标签", layout.ItemTags[name]);
            var current = layout.Workspaces.Single(w => w.Id == layout.ActiveWorkspaceId).Layout;
            if (action == "switch-free")
            {
                Assert.AreEqual(830, layout.FreeIcons[name].X);
                Assert.AreEqual(230, current.FreeIcons[name].Y);
                Assert.IsFalse(current.Groups.Any(g => g.ItemNames.Contains(name)));
            }
            else
            {
                CollectionAssert.AreEqual(new[] { "before.txt", name, "after.txt" }, layout.Groups.Single().ItemNames);
                Assert.Contains(name, current.Groups.Single().ManuallyAssignedItemNames);
                Assert.AreEqual(40, current.AutoClassificationOriginalPositions[name].X);
            }
            Assert.Contains(name, layout.Workspaces.Single(w => w.Id == second).Layout.Groups.Single().ManuallyAssignedItemNames);
        }
        Assert.AreEqual("source content", File.ReadAllText(f.SourcePath));
    }

    [STATestMethod]
    [DataRow("missing")]
    [DataRow("shadow")]
    [DataRow("restart-replace")]
    [DataRow("restart-missing")]
    [DataRow("restart-rename")]
    [DataRow("restart-ordinary-save")]
    public void WorkspaceContinuity_FirstReliableScanChecksInactivePlacementEvenAcrossReload(string change)
    {
        using var f = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        var receipt = PrepareUndoCrash(f, FileOperationJournalState.Succeeded, 1, namedWorkspace: true);
        string source = f.Layout.ActiveWorkspaceId!;
        Assert.IsTrue(f.Window.TryCreateWorkspace("其它桌面", out string error), error);
        f.Invoke("InitializeFileOperationJournal");
        Assert.Contains(receipt.Id, f.Layout.ProcessedUndoLayoutEntryIds);
        Assert.Contains(name, SavedGroup().ManuallyAssignedItemNames);
        if (change.StartsWith("restart-", StringComparison.Ordinal))
        {
            // 丢弃内存标记，必须由刚落盘的根布局恢复。已写回执的撤销不能重复执行。
            f.Layout.UndoItemsAwaitingScan.Clear();
            f.ReloadSavedLayout();
            Assert.Contains(name, f.Layout.UndoItemsAwaitingScan);
            f.Invoke("InitializeFileOperationJournal");
        }
        if (change == "restart-ordinary-save")
        {
            f.Synchronize();
            f.PersistLayout();
            f.ReloadSavedLayout();
            Assert.IsEmpty(f.Layout.UndoItemsAwaitingScan);
        }
        string next = "renamed.txt";
        if (change == "shadow")
        {
            string user = Directory.CreateDirectory(Path.Combine(f.Root, "private")).FullName;
            File.WriteAllText(Path.Combine(user, name), "shadow");
            SetDragField(f, "_desktopPathResolver", new DesktopPathResolver(folder =>
                folder == Environment.SpecialFolder.DesktopDirectory ? user : f.DesktopPath));
        }
        else
        {
            File.Move(f.SourcePath, change == "restart-rename"
                ? Path.Combine(f.DesktopPath, next) : Path.Combine(f.Root, "outside.txt"));
            if (!change.EndsWith("missing", StringComparison.Ordinal))
                File.WriteAllText(f.SourcePath, "replacement");
        }

        f.Synchronize();
        f.PersistLayout();
        f.ReloadSavedLayout();
        Assert.IsEmpty(f.Layout.UndoItemsAwaitingScan);
        Assert.Contains(receipt.Id, f.Layout.ProcessedUndoLayoutEntryIds);
        if (change == "restart-rename")
        {
            Assert.Contains(next, SavedGroup().ManuallyAssignedItemNames);
            Assert.Contains("崩溃前标签", f.Layout.ItemTags[next]);
        }
        if (change == "restart-ordinary-save")
        {
            Assert.Contains(name, SavedGroup().ManuallyAssignedItemNames);
            return;
        }
        Assert.IsFalse(SavedGroup().ManuallyAssignedItemNames.Contains(name));
        Assert.IsFalse(SavedGroup().ItemNames.Contains(name));
        Assert.IsFalse(f.Layout.Workspaces.Single(w => w.Id == source).Layout.AutoClassificationOriginalPositions.ContainsKey(name));
        Assert.IsFalse(f.Layout.ItemTags.ContainsKey(name));
        if (change.EndsWith("missing", StringComparison.Ordinal))
        {
            File.WriteAllText(f.SourcePath, "new contents");
            f.Synchronize();
        }
        Assert.IsTrue(f.Window.TryActivateWorkspace(source, out error), error);
        f.WaitForOperationsAndRefresh();
        Assert.IsFalse(f.Layout.Groups.Any(g => g.ItemNames.Contains(name)));

        GroupInfo SavedGroup() => f.Layout.Workspaces.Single(w => w.Id == source).Layout.Groups.Single(g => g.Id == "nonempty");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WorkspaceContinuity_WatcherRenameWaitsForRestoredItemIdentity(bool replacement)
    {
        using var f = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        const string next = "renamed.txt";
        PrepareUndoCrash(f, FileOperationJournalState.Succeeded, 1, namedWorkspace: true);
        f.Invoke("InitializeFileOperationJournal");
        string destination = Path.Combine(f.DesktopPath, next);
        File.Move(f.SourcePath, destination);
        f.Invoke("QueueDesktopRename", f.SourcePath, destination);
        if (replacement)
        {
            File.Move(destination, Path.Combine(f.Root, "outside.txt"));
            File.WriteAllText(destination, "replacement");
        }
        using (var gap = new DesktopIdentityContinuityTests.IdentityReadGap(destination))
        {
            Assert.IsFalse(NativeMethods.TryGetFileIdentity(destination, out _));
            f.Synchronize();
            Assert.IsTrue(f.Field<bool>("_desktopScanUnavailable"));
            Assert.Contains(name, f.Layout.Groups.Single().ManuallyAssignedItemNames);
            Assert.IsFalse(f.Layout.ItemTags.ContainsKey(next));
        }

        f.Synchronize();
        Assert.IsFalse(f.Field<bool>("_desktopScanUnavailable"));
        f.PersistLayout();
        f.ReloadSavedLayout();
        Assert.IsFalse(f.Layout.ItemTags.ContainsKey(name));
        Assert.AreEqual(!replacement, f.Layout.ItemTags.ContainsKey(next));
        Assert.AreEqual(!replacement, f.Layout.Workspaces.Single().Layout.Groups.Single().ManuallyAssignedItemNames.Contains(next));
        Assert.AreEqual(!replacement, f.Layout.InboxItems.TryGetValue(next, out var inbox) &&
            inbox.ReviewState == InboxReviewState.Deferred && inbox.DetectedUtc == CrashInboxDetectedUtc);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void WorkspaceContinuity_FileCompletionClearsOnlyTheRemovedItemsSelectionAnchors(bool related)
    {
        using var f = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        f.PrepareGroupedDrag();
        f.Invoke("ResetAllInteractionState", true);
        f.Synchronize();
        f.DetachGroupedSource();
        string anchor = related ? name : "before.txt";
        SetDragField(f, "_groupRangeSelectionAnchor", new GroupRangeSelectionAnchor("nonempty", anchor));
        SetDragField(f, "_lastIconMenuAnchor", anchor);
        var selected = f.Field<HashSet<string>>("_selectedItemNames");
        selected.UnionWith([name, "before.txt"]);
        f.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        f.PumpForegroundUntil(() => f.Field<int>("_fileOperationCount") == 0);
        var range = f.Field<GroupRangeSelectionAnchor?>("_groupRangeSelectionAnchor");
        string? menu = f.Field<string?>("_lastIconMenuAnchor");
        bool staleIdentity = f.Layout.ItemIdentities.ContainsKey(name);
        f.WaitForOperationsAndRefresh();
        Assert.AreEqual(related ? null : anchor, range?.ItemName);
        Assert.AreEqual(related ? null : anchor, menu);
        Assert.IsFalse(staleIdentity);
        Assert.IsTrue(selected.SetEquals(["before.txt"]));
    }

    [STATestMethod]
    [DataRow("move", false)]
    [DataRow("move", true)]
    [DataRow("paste", false)]
    [DataRow("paste", true)]
    public void WorkspaceContinuity_DiscardsPreOperationScanAndKeepsCacheRequest(string operation, bool clear)
    {
        using var f = new CompletionFixture();
        f.PrepareGroupedDrag();
        f.Invoke("ResetAllInteractionState", true);
        f.Synchronize();
        int generation = f.Field<int>("_iconVisualGeneration");
        var recorder = new DesktopRefreshPerformanceRecorder();
        f.Window.RefreshPerformanceRecorder = recorder;
        f.Invoke("RequestDesktopRefresh", clear, "先前刷新");
        Assert.IsTrue(SpinWait.SpinUntil(() => recorder.Samples.Any(sample => sample.Stage == "scan"),
            TimeSpan.FromSeconds(8)));
        Assert.IsTrue(f.Window.IsDesktopRefreshRunning);
        if (operation == "move")
        {
            f.DetachGroupedSource();
            f.Complete((_, _, _, _, _) => MessageBoxResult.OK);
            f.PumpForegroundUntil(() => f.Field<int>("_fileOperationCount") == 0);
            Assert.IsFalse(File.Exists(f.SourcePath));
        }
        else
        {
            // 只模拟 Shell 已经写入后的 UI 回调，不访问系统剪贴板。
            File.WriteAllText(Path.Combine(f.DesktopPath, "pasted.txt"), "new");
            f.Invoke("FinishFileCommand", "粘贴已完成", true, false);
        }

        f.WaitForOperationsAndRefresh();
        Assert.AreEqual(2, recorder.Samples.Count(sample => sample.Stage == "scan"));
        Assert.AreEqual(1, recorder.Samples.Count(sample => sample.Stage == "compare"),
            "旧扫描不能短暂还原移出的项目，或覆盖文件任务刚完成时的工作区状态。");
        Assert.AreEqual(generation + (clear ? 1 : 0), f.Field<int>("_iconVisualGeneration"));
        Assert.AreEqual(operation != "move", f.Layout.ItemIdentities.ContainsKey(CompletionFixture.SourceName));
        Assert.AreEqual(operation == "paste", f.Layout.ItemIdentities.ContainsKey("pasted.txt"));
        Assert.AreNotEqual("先前刷新", f.Window.StatusText.Text);
    }
}
