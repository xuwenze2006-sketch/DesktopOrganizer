using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    [STATestMethod]
    public void Undo_StartupReplaysSucceededJournalWhenCrashPrecededLayoutSave()
    {
        using var fixture = new CompletionFixture();
        PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);

        fixture.Invoke("InitializeFileOperationJournal");
        fixture.Synchronize();

        AssertCrashUndoOrganizationRestored(fixture);
    }

    [STATestMethod]
    public void Undo_SavedReplayReceiptPreservesLaterTagsAndGroupEditsAfterReload()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);
        fixture.Invoke("InitializeFileOperationJournal");
        AssertCrashUndoOrganizationRestored(fixture);
        fixture.ReloadSavedLayout();
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);

        const string name = CompletionFixture.SourceName;
        fixture.Layout.Groups.Single().ItemNames.Remove(name);
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Remove(name);
        fixture.Layout.Groups.Add(new GroupInfo
        {
            Id = "later-group", Name = "恢复后的新分组", X = 450, Y = 40,
            Width = 360, Height = 240, ItemNames = [name], ManuallyAssignedItemNames = [name]
        });
        fixture.Layout.ItemTags[name] = ["恢复后修改"];
        fixture.PersistLayout();
        fixture.ReloadSavedLayout();
        fixture.Invoke("InitializeFileOperationJournal");
        fixture.Synchronize();

        CollectionAssert.AreEqual(new[] { "恢复后修改" }, fixture.Layout.ItemTags[name]);
        Assert.IsFalse(fixture.Layout.Groups.Single(group => group.Id == "nonempty").ItemNames.Contains(name));
        CollectionAssert.AreEqual(new[] { name }, fixture.Layout.Groups.Single(group => group.Id == "later-group").ItemNames);
        Assert.AreEqual(1, fixture.Layout.ProcessedUndoLayoutEntryIds.Count(id => id == undo.Id));
    }

    [STATestMethod]
    public void Undo_StartupDoesNotReplayLegacySucceededEntry()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 0);

        fixture.Invoke("InitializeFileOperationJournal");

        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(CompletionFixture.SourceName));
        Assert.IsFalse(fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(undo.Id));
        Assert.AreEqual(0, fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries
            .Single(entry => entry.Id == undo.Id).UndoLayoutReplayVersion);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }

    [STATestMethod]
    public void Undo_StartupRecordsReplacementSkipAndDoesNotReplayWhenOriginalReturns()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);
        string originalPath = Path.Combine(fixture.Root, "original-awaiting-return.txt");
        File.Move(fixture.SourcePath, originalPath);
        File.WriteAllText(fixture.SourcePath, "replacement content");

        fixture.Invoke("InitializeFileOperationJournal");

        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(CompletionFixture.SourceName));
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
        File.Delete(fixture.SourcePath);
        File.Move(originalPath, fixture.SourcePath);
        fixture.ReloadSavedLayout();
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
        fixture.Invoke("InitializeFileOperationJournal");

        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(CompletionFixture.SourceName));
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }

    [STATestMethod]
    public void Undo_StartupRetriesTemporarilyMissingSourceWhenOriginalReturns()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);
        string originalPath = Path.Combine(fixture.Root, "temporarily-unavailable.txt");
        File.Move(fixture.SourcePath, originalPath);

        fixture.Invoke("InitializeFileOperationJournal");

        Assert.IsFalse(fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(undo.Id));
        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        File.Move(originalPath, fixture.SourcePath);
        fixture.Invoke("InitializeFileOperationJournal");
        fixture.Synchronize();

        AssertCrashUndoOrganizationRestored(fixture);
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
    }

    [STATestMethod]
    public void Undo_RecoveredLegacyRunningEntrySurvivesSecondCrashBeforeLayoutSave()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Running, replayVersion: 0);
        fixture.PersistLayout();
        string beforeReplay = File.ReadAllText(fixture.LayoutPath);
        using (var heldTemporaryLayout = new FileStream(fixture.LayoutPath + ".tmp",
                   FileMode.Create, FileAccess.ReadWrite, FileShare.None))
        {
            fixture.Invoke("InitializeFileOperationJournal");

            FileOperationJournalEntry savedUndo = new FileOperationJournalStore(fixture.JournalPath).Load()
                .Journal!.Entries.Single(entry => entry.Id == undo.Id);
            Assert.AreEqual(FileOperationJournalState.Succeeded, savedUndo.State);
            Assert.AreEqual(1, savedUndo.UndoLayoutReplayVersion,
                "恢复的终态必须和重放契约一起先保存到账本。");
            Assert.IsTrue(fixture.Field<bool>("_layoutDirty"), "独占锁必须确实阻止布局保存。");
            Assert.AreEqual(beforeReplay, File.ReadAllText(fixture.LayoutPath));
        }
        // 丢弃仅内存中的回填和回执，模拟终态账本已保存后再次崩溃。
        fixture.ReloadSavedLayout();
        Assert.IsFalse(fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(undo.Id));
        fixture.Invoke("InitializeFileOperationJournal");
        fixture.Synchronize();

        AssertCrashUndoOrganizationRestored(fixture);
        fixture.ReloadSavedLayout();
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
    }

    [STATestMethod]
    public void Undo_StartupPersistsReceiptWhenOnlyInactiveWorkspacePlacementIsRestored()
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded,
            replayVersion: 1, namedWorkspace: true);
        string sourceWorkspaceId = fixture.Layout.ActiveWorkspaceId!;
        Assert.IsTrue(fixture.Window.TryCreateWorkspace("当前其他工作区", out string createError), createError);
        string currentWorkspaceId = fixture.Layout.ActiveWorkspaceId!;

        fixture.Invoke("InitializeFileOperationJournal");

        const string name = CompletionFixture.SourceName;
        Assert.AreEqual(currentWorkspaceId, fixture.Layout.ActiveWorkspaceId);
        Assert.IsTrue(fixture.Layout.Groups.All(group => !group.ItemNames.Contains(name)),
            "仅原工作区有快照时，不应把分组位置导入后来创建的工作区。");
        GroupInfo restored = fixture.Layout.Workspaces.Single(workspace => workspace.Id == sourceWorkspaceId)
            .Layout.Groups.Single();
        CollectionAssert.AreEqual(new[] { "before.txt", name, "after.txt" }, restored.ItemNames);
        Assert.Contains(name, restored.ManuallyAssignedItemNames);
        fixture.ReloadSavedLayout();
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds,
            "当前工作区未恢复位置，也必须保存非活动工作区已恢复的回执。");

        GroupInfo edited = fixture.Layout.Workspaces.Single(workspace => workspace.Id == sourceWorkspaceId)
            .Layout.Groups.Single();
        edited.ItemNames.Remove(name);
        edited.ManuallyAssignedItemNames.Remove(name);
        fixture.PersistLayout();
        fixture.ReloadSavedLayout();
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.IsFalse(fixture.Layout.Workspaces.Single(workspace => workspace.Id == sourceWorkspaceId)
            .Layout.Groups.Single().ItemNames.Contains(name));
    }

    [STATestMethod]
    [DataRow("saved")]
    [DataRow("pending")]
    [DataRow("unrelated")]
    [DataRow("other-identity")]
    [DataRow("invalid")]
    public void Undo_LaterMoveOfSameFileSupersedesPendingReplay(string newer)
    {
        using var fixture = new CompletionFixture();
        var first = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);
        const string name = CompletionFixture.SourceName;
        string aside = Path.Combine(fixture.Root, "absent.txt");
        File.Move(fixture.SourcePath, aside);
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.IsFalse(fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(first.Id));
        File.Move(aside, fixture.SourcePath);

        var store = new FileOperationJournalStore(fixture.JournalPath);
        var journal = store.Load().Journal!;
        // 同一文件第二次移出再撤销。模拟系统时钟回拨，仍按真实操作的追加顺序判断。
        var second = store.Load().Journal!;
        var move = second.Entries.First();
        var undo = second.Entries.Last();
        move.Id = Guid.NewGuid().ToString("N");
        undo.Id = Guid.NewGuid().ToString("N");
        undo.UndoOfEntryId = move.Id;
        move.LayoutSnapshot!.ItemTags = ["第二次"];
        undo.CompletedUtc = first.CompletedUtc!.Value.AddDays(-1);
        if (newer == "invalid") undo.SourcePath = Path.Combine(fixture.TargetPath, "other.txt");
        if (newer == "unrelated")
            move.SourcePath = undo.DestinationPath = Path.Combine(fixture.Root, "other", name);
        if (newer == "other-identity")
            move.ResultIdentity = move.ExpectedIdentity = undo.ExpectedIdentity = undo.ResultIdentity = "different-file";
        journal.Entries.AddRange(second.Entries);
        Assert.IsTrue(store.TrySave(journal, out string? error), error);
        if (newer == "saved")
        {
            fixture.Layout.ProcessedUndoLayoutEntryIds.Add(undo.Id);
            fixture.Layout.ItemTags[name] = ["第二次之后编辑"];
            fixture.Layout.InboxItems.Remove(name);
        }

        fixture.Invoke("InitializeFileOperationJournal");
        fixture.ReloadSavedLayout();
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.Contains(first.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
        Assert.AreEqual(newer is "saved" or "pending" or "other-identity",
            fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(undo.Id));
        if (newer == "saved")
        {
            CollectionAssert.AreEqual(new[] { "第二次之后编辑" }, fixture.Layout.ItemTags[name]);
            Assert.IsFalse(fixture.Layout.InboxItems.ContainsKey(name));
            Assert.IsFalse(fixture.Layout.Groups.Single().ItemNames.Contains(name));
        }
        else if (newer == "pending")
            CollectionAssert.AreEqual(new[] { "第二次" }, fixture.Layout.ItemTags[name]);
        else
            AssertCrashUndoOrganizationRestored(fixture);
    }

    [STATestMethod]
    [DataRow("reference")]
    [DataRow("source")]
    [DataRow("destination")]
    [DataRow("identity")]
    [DataRow("display-name")]
    [DataRow("move-identity")]
    [DataRow("result-identity")]
    public void Undo_StartupRejectsMismatchedOriginalMoveEvidence(string mismatch)
    {
        using var fixture = new CompletionFixture();
        FileOperationJournalEntry undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, replayVersion: 1);
        var store = new FileOperationJournalStore(fixture.JournalPath);
        FileOperationJournalData journal = store.Load().Journal!;
        FileOperationJournalEntry invalidUndo = journal.Entries.Single(entry => entry.Id == undo.Id);
        switch (mismatch)
        {
            case "reference": invalidUndo.UndoOfEntryId = "missing-original-move"; break;
            case "source": invalidUndo.SourcePath = Path.Combine(fixture.TargetPath, "other.txt"); break;
            case "destination": invalidUndo.DestinationPath = Path.Combine(fixture.DesktopPath, "other.txt"); break;
            case "identity": invalidUndo.ExpectedIdentity = "other-file-identity"; break;
            case "display-name": journal.Entries.First().DisplayName = "before.txt"; break;
            case "move-identity": journal.Entries.First().ExpectedIdentity = "other-file-identity"; break;
            case "result-identity": invalidUndo.ResultIdentity = "other-file-identity"; break;
        }
        Assert.IsTrue(store.TrySave(journal, out string? saveError), saveError);

        fixture.Invoke("InitializeFileOperationJournal");

        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(CompletionFixture.SourceName));
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey("before.txt"));
        Assert.IsFalse(fixture.Layout.ProcessedUndoLayoutEntryIds.Contains(undo.Id));
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }

    private static FileOperationJournalEntry PrepareUndoCrash(
        CompletionFixture fixture, FileOperationJournalState state, int replayVersion, bool namedWorkspace = false)
    {
        const string name = CompletionFixture.SourceName;
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        DesktopItemIdentityInfo identity = fixture.Layout.ItemIdentities[name];
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name);
        fixture.Layout.ItemTags[name] = ["崩溃前标签", "资料"];
        fixture.Layout.ItemFirstSeenUtcTicks[name] = CrashInboxDetectedUtc.AddDays(-2).Ticks;
        fixture.Layout.ItemLastMovedUtcTicks[name] = CrashInboxDetectedUtc.AddDays(1).Ticks;
        fixture.Layout.InboxItems[name] = new InboxItemInfo
        {
            Identity = identity, ReviewState = InboxReviewState.Deferred,
            DetectedUtc = CrashInboxDetectedUtc, UpdatedUtc = CrashInboxDetectedUtc
        };
        if (namedWorkspace)
        {
            fixture.Layout.Workspaces.Clear();
            fixture.Layout.ActiveWorkspaceId = null;
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("移动来源工作区", out string createError), createError);
        }
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        AssertReplacementHasNoRestoredPlacement(fixture, beforeRefresh: true);
        Assert.IsFalse(fixture.Layout.ItemTags.ContainsKey(name));

        FileOperationJournalData journal = fixture.Field<FileOperationJournalData>("_fileOperationJournal");
        FileOperationJournalEntry move = journal.Entries.Single();
        var undo = new FileOperationJournalEntry
        {
            Kind = FileOperationJournalKind.UndoMove, State = state,
            DisplayName = name, SourcePath = move.DestinationPath, DestinationPath = move.SourcePath,
            ExpectedIdentity = move.ResultIdentity, ResultIdentity = move.ResultIdentity,
            UndoOfEntryId = move.Id, StartedUtc = DateTime.UtcNow,
            UndoLayoutReplayVersion = replayVersion,
            CompletedUtc = state == FileOperationJournalState.Succeeded ? DateTime.UtcNow : null
        };
        journal.Entries.Add(undo);
        Assert.IsTrue(new FileOperationJournalStore(fixture.JournalPath).TrySave(journal, out string? error), error);
        File.Move(move.DestinationPath!, fixture.SourcePath);
        return undo;
    }

    private static readonly DateTime CrashInboxDetectedUtc = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    private static void AssertCrashUndoOrganizationRestored(CompletionFixture fixture)
    {
        const string name = CompletionFixture.SourceName;
        CollectionAssert.AreEqual(new[] { "before.txt", name, "after.txt" }, fixture.Layout.Groups.Single().ItemNames);
        Assert.Contains(name, fixture.Layout.Groups.Single().ManuallyAssignedItemNames);
        CollectionAssert.AreEqual(new[] { "崩溃前标签", "资料" }, fixture.Layout.ItemTags[name]);
        Assert.AreEqual(CrashInboxDetectedUtc.AddDays(-2).Ticks, fixture.Layout.ItemFirstSeenUtcTicks[name]);
        Assert.AreEqual(CrashInboxDetectedUtc.AddDays(1).Ticks, fixture.Layout.ItemLastMovedUtcTicks[name]);
        Assert.AreEqual(InboxReviewState.Deferred, fixture.Layout.InboxItems[name].ReviewState);
        Assert.AreEqual(CrashInboxDetectedUtc, fixture.Layout.InboxItems[name].DetectedUtc);
        Assert.AreEqual(40d, fixture.Layout.AutoClassificationOriginalPositions[name].X);
        Assert.AreEqual(50d, fixture.Layout.AutoClassificationOriginalPositions[name].Y);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }
}
