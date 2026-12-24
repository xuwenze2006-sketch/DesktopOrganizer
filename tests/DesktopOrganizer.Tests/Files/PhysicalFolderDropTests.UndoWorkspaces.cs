using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Windows;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
    [STATestMethod]
    [DataRow("deleted")]
    [DataRow("inactive")]
    [DataRow("active")]
    public void Undo_LegacyPlacementRestoresOnlyTheSourceWorkspace(string target)
    {
        using var fixture = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        var undo = PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, 1, namedWorkspace: true);
        string sourceId = fixture.Layout.ActiveWorkspaceId!;
        var store = new FileOperationJournalStore(fixture.JournalPath);
        var journal = store.Load().Journal!;
        var snapshot = journal.Entries.First().LayoutSnapshot!;
        snapshot.WorkspacePlacements.Clear();
        snapshot.AutoClassificationOriginalPosition = null;
        Assert.IsTrue(store.TrySave(journal, out string? error), error);
        if (target != "active")
        {
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("后来创建", out error), error);
            if (target == "deleted")
                Assert.IsTrue(fixture.Window.TryDeleteWorkspace(sourceId, out error), error);
        }
        if (target != "deleted")
        {
            var layout = fixture.Layout.Workspaces.Single(w => w.Id == sourceId).Layout;
            var groups = target == "active" ? fixture.Layout.Groups : layout.Groups;
            groups.Add(new GroupInfo { Id = "stale", ItemNames = [name], ManuallyAssignedItemNames = [name] });
            var positions = target == "active" ? fixture.Layout.AutoClassificationOriginalPositions :
                layout.AutoClassificationOriginalPositions;
            positions[name] = new IconPosition { X = 991, Y = 902 };
        }

        fixture.Invoke("InitializeFileOperationJournal");
        Assert.AreEqual(target == "active", fixture.Layout.Groups.Any(g => g.ItemNames.Contains(name)));
        Assert.IsFalse(fixture.Layout.AutoClassificationOriginalPositions.ContainsKey(name));
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
        Assert.AreEqual(InboxReviewState.Deferred, fixture.Layout.InboxItems[name].ReviewState);
        Assert.Contains("崩溃前标签", fixture.Layout.ItemTags[name]);
        fixture.ReloadSavedLayout();
        if (target == "deleted")
        {
            Assert.IsFalse(fixture.Layout.Groups.Any(g => g.ItemNames.Contains(name)));
            Assert.IsFalse(fixture.Layout.Workspaces.Any(w => w.Id == sourceId));
            return;
        }

        var saved = fixture.Layout.Workspaces.Single(w => w.Id == sourceId).Layout;
        var restored = saved.Groups.Single(g => g.ItemNames.Contains(name));
        Assert.AreEqual("nonempty", restored.Id);
        CollectionAssert.AreEqual(new[] { "before.txt", name, "after.txt" }, restored.ItemNames);
        Assert.Contains(name, restored.ManuallyAssignedItemNames);
        Assert.IsFalse(saved.Groups.Any(g => g.Id != restored.Id && g.ManuallyAssignedItemNames.Contains(name)));
        Assert.IsFalse(saved.AutoClassificationOriginalPositions.ContainsKey(name));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Undo_ClearAutomaticGroupsOnlyAffectsTheWorkspaceBeingEdited(bool sourceIsActive)
    {
        using var fixture = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        PrepareUndoCrash(fixture, FileOperationJournalState.Succeeded, 1, namedWorkspace: true);
        string sourceId = fixture.Layout.ActiveWorkspaceId!;
        var store = new FileOperationJournalStore(fixture.JournalPath);
        var journal = store.Load().Journal!;
        var snapshot = journal.Entries.First().LayoutSnapshot!;
        snapshot.SourceGroup!.IsAutoCategory = true;
        snapshot.WorkspacePlacements.Single().SourceGroup!.IsAutoCategory = true;
        Assert.IsTrue(store.TrySave(journal, out string? error), error);
        if (!sourceIsActive)
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("复制相同分组", out error), error);
        var group = fixture.Layout.Groups.Single();
        group.IsAutoCategory = true;
        fixture.Invoke("CommitClearAutoClassification", new[] { group }, new Dictionary<string, IconPosition>());
        fixture.Invoke("InitializeFileOperationJournal");

        Assert.IsFalse(fixture.Layout.Groups.Any(g => g.ItemNames.Contains(name)));
        if (sourceIsActive)
        {
            Assert.IsTrue(fixture.Layout.FreeIcons.ContainsKey(name));
            Assert.IsFalse(fixture.Layout.AutoClassificationOriginalPositions.ContainsKey(name));
        }
        else
        {
            var original = fixture.Layout.Workspaces.Single(w => w.Id == sourceId).Layout;
            Assert.Contains(name, original.Groups.Single(g => g.Id == group.Id).ItemNames);
            Assert.IsFalse(original.FreeIcons.ContainsKey(name));
        }
    }

    [STATestMethod]
    [DataRow("unnamed", true)]
    [DataRow("saved", true)]
    [DataRow("new", true)]
    [DataRow("new", false)]
    public void Undo_UnnamedSourceRestoresEachWorkspaceWithoutImportingItsGroup(
        string restoreTarget, bool includeSavedWorkspace)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        GroupInfo sourceGroup = fixture.Layout.Groups.Single();
        sourceGroup.ManuallyAssignedItemNames.Add(CompletionFixture.SourceName);
        string savedGroupId = sourceGroup.Id;
        string[] originalOrder = sourceGroup.ItemNames.ToArray();
        string? savedWorkspaceId = null;
        if (includeSavedWorkspace)
        {
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("已保存", out string savedError), savedError);
            savedWorkspaceId = fixture.Layout.ActiveWorkspaceId;
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("临时", out string temporaryError), temporaryError);
            Assert.IsTrue(fixture.Window.TryDeleteWorkspace(fixture.Layout.ActiveWorkspaceId!, out string deleteError), deleteError);
        }
        Assert.IsNull(fixture.Layout.ActiveWorkspaceId);
        sourceGroup.Id = "unnamed-source-group";
        sourceGroup.Name = "未命名来源分组";
        fixture.Rebuild();
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 &&
            fixture.Field<int>("_refreshWorkerRunning") == 0);
        FileOperationLayoutSnapshot snapshot = fixture.Field<FileOperationJournalData>("_fileOperationJournal")
            .Entries.Single(entry => entry.Kind == FileOperationJournalKind.MoveIntoFolder).LayoutSnapshot!;
        Assert.IsNull(snapshot.SourceWorkspaceId);
        Assert.HasCount(includeSavedWorkspace ? 1 : 0, snapshot.WorkspacePlacements);

        string expectedGroupId = sourceGroup.Id;
        if (restoreTarget == "saved")
        {
            Assert.IsTrue(fixture.Window.TryActivateWorkspace(savedWorkspaceId!, out string switchError), switchError);
            expectedGroupId = savedGroupId;
        }
        else if (restoreTarget == "new")
        {
            sourceGroup.Id = "new-workspace-group";
            sourceGroup.Name = "新工作区分组";
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("新工作区", out string createError), createError);
            expectedGroupId = sourceGroup.Id;
        }
        fixture.PumpUntil(() => fixture.Field<int>("_refreshWorkerRunning") == 0);
        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 &&
            fixture.Field<int>("_refreshWorkerRunning") == 0);

        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        CollectionAssert.AreEqual(new[] { expectedGroupId }, fixture.Layout.Groups.Select(group => group.Id).ToArray(),
            "撤销不得将未命名来源分组追加到另一个工作区。");
        GroupInfo current = fixture.Layout.Groups.Single();
        CollectionAssert.AreEqual(restoreTarget == "new" ? new[] { "before.txt", "after.txt" } : originalOrder, current.ItemNames);
        Assert.AreEqual(restoreTarget != "new", current.ManuallyAssignedItemNames.Contains(CompletionFixture.SourceName));
        Assert.AreEqual(restoreTarget == "new", fixture.Layout.FreeIcons.ContainsKey(CompletionFixture.SourceName));
        if (savedWorkspaceId != null)
        {
            WorkspaceLayoutState saved = fixture.Layout.Workspaces.Single(workspace => workspace.Id == savedWorkspaceId).Layout;
            CollectionAssert.AreEqual(new[] { savedGroupId }, saved.Groups.Select(group => group.Id).ToArray());
            CollectionAssert.AreEqual(originalOrder, saved.Groups.Single().ItemNames);
            Assert.Contains(CompletionFixture.SourceName, saved.Groups.Single().ManuallyAssignedItemNames);
        }
    }
}
