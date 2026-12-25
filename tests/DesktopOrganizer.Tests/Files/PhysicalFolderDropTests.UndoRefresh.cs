using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Text.Json;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    [STATestMethod]
    [DataRow(false, false, -1, false)]
    [DataRow(false, false, 0, false)]
    [DataRow(false, false, 1, false)]
    [DataRow(false, true, 1, false)]
    [DataRow(true, false, -1, false)]
    [DataRow(true, false, 0, false)]
    [DataRow(true, false, 1, false)]
    [DataRow(true, true, 1, false)]
    [DataRow(true, false, -1, true)]
    [DataRow(true, false, 0, true)]
    [DataRow(true, false, 1, true)]
    [DataRow(true, true, 1, true)]
    public void Undo_RefreshPreservesOrganizationMetadata(bool refreshBeforeUndo, bool directory, int inboxState, bool recoveredUndo)
    {
        using var fixture = new CompletionFixture();
        if (directory)
        {
            File.Move(fixture.SourcePath, Path.Combine(fixture.Root, "original.txt"));
            Directory.CreateDirectory(fixture.SourcePath);
            File.WriteAllText(Path.Combine(fixture.SourcePath, "content.txt"), "source content");
        }
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        const string name = CompletionFixture.SourceName;
        DesktopItemIdentityInfo identity = fixture.Layout.ItemIdentities[name];
        Assert.IsFalse(string.IsNullOrWhiteSpace(identity.FileId));
        Assert.IsTrue(fixture.Layout.InboxBaselineEstablished);
        string[] tags = ["重要", "资料"];
        DateTime detected = DateTime.UtcNow.AddDays(-10);
        long firstSeen = detected.AddDays(-2).Ticks;
        long lastMoved = detected.AddDays(1).Ticks;
        fixture.Layout.ItemTags[name] = tags.ToList();
        if (inboxState >= 0)
        {
            fixture.Layout.ItemFirstSeenUtcTicks[name] = firstSeen;
            fixture.Layout.ItemLastMovedUtcTicks[name] = lastMoved;
            fixture.Layout.InboxItems[name] = new InboxItemInfo
            {
                Identity = identity, ReviewState = (InboxReviewState)inboxState,
                DetectedUtc = detected, UpdatedUtc = detected
            };
        }
        else
        {
            fixture.Layout.InboxItems.Remove(name);
            fixture.Layout.ItemFirstSeenUtcTicks.Remove(name);
            fixture.Layout.ItemLastMovedUtcTicks.Remove(name);
        }
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        Assert.IsTrue(fixture.Window.TryCreateWorkspace("A", out string error), error);
        string[] originalOrder = fixture.Layout.Groups.Single().ItemNames.ToArray();
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        if (refreshBeforeUndo)
        {
            fixture.WaitForOperationsAndRefresh();
            Assert.IsFalse(fixture.Layout.ItemIdentities.ContainsKey(name), "移动后的完整扫描应已接受源项离开桌面的事实。");
        }
        else
            fixture.PumpForegroundUntil(() => fixture.Field<int>("_fileOperationCount") == 0);
        if (recoveredUndo)
        {
            FileOperationJournalData journal = fixture.Field<FileOperationJournalData>("_fileOperationJournal");
            FileOperationJournalEntry move = journal.Entries.Single();
            var undo = new FileOperationJournalEntry
            {
                Kind = FileOperationJournalKind.UndoMove, State = FileOperationJournalState.Running,
                DisplayName = name, SourcePath = move.DestinationPath, DestinationPath = move.SourcePath,
                ExpectedIdentity = move.ResultIdentity, UndoOfEntryId = move.Id, StartedUtc = DateTime.UtcNow
            };
            journal.Entries.Add(undo);
            Assert.IsTrue(new FileOperationJournalStore(fixture.JournalPath).TrySave(journal, out string? saveError), saveError);
            // Reconstruct a crash after the disk move but before its final journal/layout write.
            if (directory) Directory.Move(move.DestinationPath!, fixture.SourcePath);
            else File.Move(move.DestinationPath!, fixture.SourcePath);
            fixture.Invoke("InitializeFileOperationJournal");
            Assert.AreEqual(FileOperationJournalState.Succeeded,
                fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries.Single(entry => entry.Id == undo.Id).State);
        }
        else
        {
            Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
            fixture.WaitForOperationsAndRefresh();
        }
        fixture.Synchronize(); // An ordinary refresh must not undo the restored organization either.

        Assert.AreEqual("source content", File.ReadAllText(directory ? Path.Combine(fixture.SourcePath, "content.txt") : fixture.SourcePath));
        CollectionAssert.AreEqual(originalOrder, fixture.Layout.Groups.Single().ItemNames);
        Assert.Contains(name, fixture.Layout.Groups.Single().ManuallyAssignedItemNames);
        Assert.IsTrue(fixture.Layout.ItemTags.TryGetValue(name, out List<string>? restoredTags), "撤销后的刷新不能清掉原标签。");
        // A full refresh normalizes tag order using the current culture.
        CollectionAssert.AreEqual(tags.Order(StringComparer.CurrentCultureIgnoreCase).ToArray(), restoredTags);
        if (inboxState >= 0)
        {
            Assert.AreEqual(firstSeen, fixture.Layout.ItemFirstSeenUtcTicks[name]);
            Assert.AreEqual(lastMoved, fixture.Layout.ItemLastMovedUtcTicks[name]);
            Assert.IsTrue(fixture.Layout.InboxItems.TryGetValue(name, out InboxItemInfo? restoredInbox));
            Assert.AreEqual((InboxReviewState)inboxState, restoredInbox.ReviewState);
            Assert.AreEqual(detected, restoredInbox.DetectedUtc);
        }
        else
        {
            Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey(name), "原本已审阅的项目不应重新进入收件箱。");
            Assert.IsFalse(fixture.Layout.ItemFirstSeenUtcTicks.ContainsKey(name));
            Assert.IsFalse(fixture.Layout.ItemLastMovedUtcTicks.ContainsKey(name));
        }
        Assert.AreEqual(identity.FileId, fixture.Layout.ItemIdentities[name].FileId);
        Assert.AreEqual(directory, fixture.Layout.ItemIdentities[name].IsDirectory);
    }

    [STATestMethod]
    [DataRow("replace")]
    [DataRow("unreadable")]
    [DataRow("rename")]
    [DataRow("ordinary-save")]
    public void Undo_FirstScanChecksRestoredPlacementOnlyOnce(string change)
    {
        using var fixture = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        var undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, 1, namedWorkspace: true);
        fixture.Invoke("InitializeFileOperationJournal");
        AssertCrashUndoOrganizationRestored(fixture);
        if (change == "ordinary-save")
        {
            fixture.Synchronize();
            AssertCrashUndoOrganizationRestored(fixture);
        }

        if (change == "unreadable")
        {
            using var held = new DesktopIdentityContinuityTests.IdentityReadGap(fixture.SourcePath);
            Assert.IsFalse(NativeMethods.TryGetFileIdentity(fixture.SourcePath, out _));
            fixture.Synchronize();
            Assert.IsTrue(fixture.Field<bool>("_desktopScanUnavailable"));
            Assert.Contains(name, fixture.Layout.Groups.Single().ManuallyAssignedItemNames);
        }

        bool rename = change == "rename";
        string next = rename ? "renamed.txt" : name;
        string original = rename ? Path.Combine(fixture.DesktopPath, next) : Path.Combine(fixture.Root, "original.txt");
        File.Move(fixture.SourcePath, original);
        File.WriteAllText(fixture.SourcePath, "new content");
        fixture.Synchronize();
        fixture.PersistLayout();
        fixture.ReloadSavedLayout();
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
        Assert.AreEqual("source content", File.ReadAllText(original));
        Assert.AreEqual("new content", File.ReadAllText(fixture.SourcePath));
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name));
        Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[name].ReviewState);
        if (change is "replace" or "unreadable")
        {
            AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: false);
            return;
        }

        // 首次核验之后沿用既有空间布局规则。重命名时，旧位置跟随原文件。
        var group = fixture.Layout.Groups.Single(g => g.Id == "nonempty");
        CollectionAssert.AreEqual(new[] { "before.txt", next, "after.txt" }, group.ItemNames);
        Assert.Contains(next, group.ManuallyAssignedItemNames);
        if (rename)
        {
            Assert.Contains("崩溃前标签", fixture.Layout.ItemTags[next]);
            Assert.AreEqual(InboxReviewState.Deferred, fixture.Layout.InboxItems[next].ReviewState);
        }
    }

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Undo_ReplacementCannotInheritRestoredMetadata(bool replaceBeforeUiCompletion, bool namedWorkspaces)
    {
        using var readGate = new ManualResetEventSlim(true);
        using var fixture = new CompletionFixture(() =>
        {
            if (!readGate.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Replacement scan gate was not released.");
        });
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        const string name = CompletionFixture.SourceName;
        DesktopItemIdentityInfo originalIdentity = fixture.Layout.ItemIdentities[name];
        DateTime detected = DateTime.UtcNow.AddDays(-10);
        fixture.Layout.ItemTags[name] = ["原文件标签"];
        fixture.Layout.ItemLastMovedUtcTicks[name] = detected.Ticks;
        fixture.Layout.InboxItems[name] = new InboxItemInfo
        {
            Identity = originalIdentity, ReviewState = InboxReviewState.Deferred,
            DetectedUtc = detected, UpdatedUtc = detected
        };
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        if (namedWorkspaces)
        {
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("原分组工作区", out string createError), createError);
            fixture.Layout.Workspaces.Add(new WorkspaceProfileInfo
            {
                Id = "saved-free-position", Name = "其他工作区的原位置",
                Layout = new WorkspaceLayoutState
                {
                    FreeIcons = new Dictionary<string, IconPosition> { [name] = new() { X = 173, Y = 287 } },
                    AutoClassificationOriginalPositions = new Dictionary<string, IconPosition>
                    {
                        [name] = new() { X = 193, Y = 307 }
                    }
                }
            });
        }
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        if (namedWorkspaces)
        {
            FileOperationLayoutSnapshot snapshot = fixture.Field<FileOperationJournalData>("_fileOperationJournal")
                .Entries.Single(entry => entry.Kind == FileOperationJournalKind.MoveIntoFolder).LayoutSnapshot!;
            Assert.HasCount(2, snapshot.WorkspacePlacements, "必须实际捕获活动分组和另一个工作区的自由位置。");
            Assert.AreEqual(173d, snapshot.WorkspacePlacements.Single(placement =>
                placement.WorkspaceId == "saved-free-position").FreePosition!.X);
        }
        readGate.Reset();
        try
        {
            Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
            if (replaceBeforeUiCompletion)
            {
                // Await the serial worker without pumping its UI completion callback.
                Task<int> afterUndo = fixture.Field<FileOperationService>("_fileOperationService").Enqueue(_ => 0);
                Assert.IsTrue(SpinWait.SpinUntil(() => afterUndo.IsCompleted, TimeSpan.FromSeconds(8)));
                afterUndo.GetAwaiter().GetResult();
            }
            else
            {
                fixture.PumpForegroundUntil(() => fixture.Field<int>("_fileOperationCount") == 0);
                Assert.Contains("原文件标签", fixture.Layout.ItemTags[name]);
                Assert.AreEqual(originalIdentity.FileId, fixture.Layout.ItemIdentities[name].FileId);
            }
            File.Move(fixture.SourcePath, Path.Combine(fixture.Root, "returned-original.txt"));
            File.WriteAllText(fixture.SourcePath, "replacement content");
            fixture.PumpForegroundUntil(() => fixture.Field<int>("_fileOperationCount") == 0);
            Assert.AreEqual("replacement content", File.ReadAllText(fixture.SourcePath));
            Assert.AreEqual("source content", File.ReadAllText(Path.Combine(fixture.Root, "returned-original.txt")));
            if (replaceBeforeUiCompletion)
            {
                Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name), "身份不匹配时，回填阶段就不能恢复旧标签。");
                Assert.IsFalse(fixture.Layout.ItemIdentities.ContainsKey(name), "不能把替换文件认领为已撤销原项。");
                AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
            }
        }
        finally
        {
            readGate.Set();
            fixture.WaitForOperationsAndRefresh();
        }
        fixture.Synchronize();

        Assert.AreEqual("replacement content", File.ReadAllText(fixture.SourcePath));
        Assert.AreEqual("source content", File.ReadAllText(Path.Combine(fixture.Root, "returned-original.txt")));
        Assert.AreNotEqual(originalIdentity.FileId, fixture.Layout.ItemIdentities[name].FileId);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name),
            $"替换后残留标签：{JsonSerializer.Serialize(fixture.Layout.ItemTags)}；首次基线={fixture.Layout.InboxBaselineEstablished}");
        Assert.IsFalse(fixture.Layout.ItemLastMovedUtcTicks.ContainsKey(name));
        Assert.AreEqual(InboxReviewState.Pending, fixture.Layout.InboxItems[name].ReviewState);
        Assert.IsTrue(fixture.Layout.InboxItems[name].DetectedUtc > detected);
        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: false);
    }

    private static void AssertReplacementHasNoRestoredPlacement(CompletionFixture fixture, bool beforeRefresh)
    {
        const string name = CompletionFixture.SourceName;
        GroupInfo originalGroup = fixture.Layout.Groups.Single(group => group.Id == "nonempty");
        CollectionAssert.AreEqual(new[] { "before.txt", "after.txt" }, originalGroup.ItemNames,
            "撤销身份核验失败时，替换文件不得插回原手工分组。");
        Assert.IsFalse(originalGroup.ManuallyAssignedItemNames.Contains(name));
        Assert.IsFalse(fixture.Layout.AutoClassificationOriginalPositions.ContainsKey(name),
            "拒绝回填必须同时保留旧自动分类原位已移除的状态。");
        if (beforeRefresh)
            Assert.IsFalse(fixture.Layout.FreeIcons.ContainsKey(name), "回填阶段不得给替换文件还原旧自由位置。");
        foreach (WorkspaceProfileInfo workspace in fixture.Layout.Workspaces)
        {
            Assert.IsTrue(workspace.Layout.Groups.All(group =>
                !group.ItemNames.Contains(name) && !group.ManuallyAssignedItemNames.Contains(name)),
                "其他工作区也不能重新继承旧文件的分组归属。");
            Assert.IsFalse(workspace.Layout.AutoClassificationOriginalPositions.ContainsKey(name));
            if (workspace.Id == "saved-free-position")
                Assert.IsFalse(workspace.Layout.FreeIcons.ContainsKey(name),
                    "非活动工作区的旧自由坐标不得恢复给替换文件。");
        }
    }
}
