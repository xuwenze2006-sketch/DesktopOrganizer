using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PhysicalFolderDropTests
{
    [TestMethod]
    [DataRow(10, true, false, false)]
    [DataRow(29.9, true, false, false)]
    [DataRow(30, true, false, true)]
    [DataRow(50, true, false, true)]
    [DataRow(69.9, true, false, true)]
    [DataRow(70, true, false, false)]
    [DataRow(89, true, false, false)]
    [DataRow(10, true, true, true)]
    [DataRow(89, true, true, true)]
    [DataRow(10, false, false, true)]
    [DataRow(89, false, false, true)]
    [DataRow(91, false, true, false)]
    public void HitTest_SeparatesFolderCenterFromInsertionEdges(
        double x, bool insideGroup, bool shift, bool expected)
    {
        Assert.AreEqual(expected, MainWindow.IsPhysicalFolderDropHit(
            new Rect(10, 20, 80, 70), new Point(x, 40), insideGroup, shift));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Preview_CenterEdgesAndRepeatedUpdatesRemainMutuallyExclusive(bool sameGroup)
    {
        using var fixture = new PreviewFixture();
        fixture.Source.Tag = new IconTag
        {
            DisplayName = "source.txt", FullPath = @"C:\Test\source.txt",
            Group = sameGroup ? fixture.Group : new GroupInfo { Id = "other" }
        };

        fixture.Preview(new Point(50, 30));
        fixture.AssertFolderSelected();
        fixture.Preview(new Point(50, 30));
        fixture.AssertFolderSelected();

        fixture.Preview(new Point(5, 30));
        fixture.AssertInsertionSelected();
        fixture.Preview(new Point(95, 30));
        fixture.AssertInsertionSelected();
        fixture.Preview(new Point(150, 30)); // 普通文件中央仍是插入。
        fixture.AssertInsertionSelected();
        fixture.Preview(new Point(50, 30));
        fixture.AssertFolderSelected();

        fixture.Preview(new Point(350, 230));
        Assert.IsNull(fixture.Field("_activePhysicalFolderDropPath"));
        Assert.IsNull(fixture.Field("_activeGroupDropTarget"));
    }

    [STATestMethod]
    public void Preview_ClippedFolderCannotReceiveDropOutsideViewport()
    {
        using var fixture = new PreviewFixture();
        // 模拟缓存行位于裁剪视口以外，但其控件仍已实现。
        fixture.Panel.Height = 20;
        fixture.Panel.Measure(new Size(300, 20));
        fixture.Panel.Arrange(new Rect(0, 0, 300, 20));
        Assert.AreEqual(20, fixture.Panel.ActualHeight);
        fixture.Preview(new Point(50, 50));
        Assert.IsNull(fixture.Field("_activePhysicalFolderDropPath"));
    }

    [STATestMethod]
    public void Preview_SourceFolderAndShellItemsCannotBecomePhysicalMoves()
    {
        using var fixture = new PreviewFixture();
        fixture.Source.Tag = new IconTag { FullPath = PreviewFixture.FolderPath };
        fixture.Preview(new Point(50, 30));
        fixture.AssertInsertionSelected();
        fixture.Source.Tag = new IconTag { Kind = DesktopItemKind.ShellNamespace };
        fixture.Preview(new Point(50, 30));
        fixture.AssertInsertionSelected();
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Complete_FreeIconCancelRestoresPreviewBeforeOneDefaultCancelPrompt(bool collision)
    {
        using var fixture = new CompletionFixture();
        fixture.SeedCollision(collision);
        fixture.PrepareFreeDragWithNeighborPreview();
        string before = fixture.LayoutJson;
        object undo = fixture.CaptureUndo();
        int prompts = 0;

        fixture.Complete((message, title, buttons, image, defaultResult) =>
        {
            prompts++;
            fixture.AssertPrompt(message, buttons, image, defaultResult, collision);
            fixture.AssertInteractionRestored();
            fixture.AssertFreeVisualsRestored();
            fixture.AssertNoOperationOrSave();
            return MessageBoxResult.Cancel;
        });

        Assert.AreEqual(1, prompts);
        Assert.AreEqual(before, fixture.LayoutJson);
        fixture.AssertUndo(undo);
        fixture.AssertNoOperationOrSave();
        fixture.AssertSourceAndCollisionUnchanged(collision);
    }

    [STATestMethod]
    public void Complete_NonemptyGroupedIconCancelRestoresRealPanelAndKeepsOrderAndUndo()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        string before = fixture.LayoutJson;
        object undo = fixture.CaptureUndo();
        int prompts = 0;

        fixture.Complete((message, title, buttons, image, defaultResult) =>
        {
            prompts++;
            fixture.AssertInteractionRestored();
            fixture.AssertGroupedVisualRestored();
            fixture.AssertNoOperationOrSave();
            return MessageBoxResult.Cancel;
        });

        Assert.AreEqual(1, prompts);
        Assert.AreEqual(before, fixture.LayoutJson);
        fixture.AssertGroupedVisualRestored();
        fixture.AssertUndo(undo);
        fixture.AssertNoOperationOrSave();
        fixture.AssertSourceAndCollisionUnchanged(false);
    }

    [STATestMethod]
    public void Complete_CancelPreservesRefreshChangesMadeDuringConfirmation()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Complete((message, title, buttons, image, defaultResult) =>
        {
            fixture.AssertInteractionRestored();
            fixture.Layout.FreeIcons[CompletionFixture.NeighborName].X = 700;
            fixture.Rebuild();
            return MessageBoxResult.Cancel;
        });

        Assert.AreEqual(700, fixture.Layout.FreeIcons[CompletionFixture.NeighborName].X);
        fixture.AssertNoOperationOrSave();
        fixture.AssertSourceAndCollisionUnchanged(false);
    }

    [STATestMethod]
    public void Complete_CancelDoesNotStopAnUnrelatedPendingLayoutSave()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Invoke("SaveLayout");
        Assert.IsTrue(fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        fixture.Complete((message, title, buttons, image, defaultResult) => MessageBoxResult.Cancel);
        Assert.IsTrue(fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.IsTrue(fixture.Field<bool>("_layoutDirty"));
        Assert.AreEqual(0, fixture.BackgroundWrites);
        fixture.AssertSourceAndCollisionUnchanged(false);
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Complete_IdentityChangedDuringConfirmationRejectsQueue(bool replaceSource)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        string before = fixture.LayoutJson;
        fixture.Complete((message, title, buttons, image, defaultResult) =>
        {
            if (replaceSource)
            {
                File.Move(fixture.SourcePath, fixture.SourcePath + ".original");
                File.WriteAllText(fixture.SourcePath, "replacement source");
            }
            else
            {
                Directory.Move(fixture.TargetPath, fixture.TargetPath + ".original");
                Directory.CreateDirectory(fixture.TargetPath);
            }
            return MessageBoxResult.OK;
        });

        Assert.AreEqual(before, fixture.LayoutJson);
        fixture.AssertNoOperationOrSave();
        Assert.IsTrue(File.Exists(fixture.SourcePath));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        StringAssert.Contains(fixture.Window.StatusText.Text, replaceSource ? "未排队移动" : "未执行移动");
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Complete_ConfirmQueuesTemporaryMoveOnceWithoutOverwriting(bool collision)
    {
        using var fixture = new CompletionFixture();
        fixture.SeedCollision(collision);
        fixture.PrepareFreeDragWithNeighborPreview();
        int prompts = 0;
        fixture.Complete((message, title, buttons, image, defaultResult) =>
        {
            prompts++;
            fixture.AssertPrompt(message, buttons, image, defaultResult, collision);
            fixture.AssertInteractionRestored();
            fixture.AssertNoOperationOrSave();
            return MessageBoxResult.OK;
        });
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0);

        Assert.AreEqual(1, prompts);
        Assert.IsFalse(File.Exists(fixture.SourcePath));
        string moved = Path.Combine(fixture.TargetPath, collision ? "source (2).txt" : CompletionFixture.SourceName);
        Assert.AreEqual("source content", File.ReadAllText(moved));
        if (collision)
            Assert.AreEqual("existing content", File.ReadAllText(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        Assert.IsTrue(File.Exists(fixture.JournalPath));
        Assert.AreEqual(1, fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries.Count);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Complete_PendingMoveRejectsWorkspaceCreationAndPreservesSaveState(bool saveAlreadyScheduled)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        Assert.IsTrue(fixture.Window.TryCreateWorkspace("A", out string initialError), initialError);
        string originalWorkspace = fixture.Layout.ActiveWorkspaceId!;
        string[] originalOrder = fixture.Layout.Groups.Single().ItemNames.ToArray();
        IconPosition originalAutoPosition = fixture.Layout.AutoClassificationOriginalPositions[CompletionFixture.SourceName];
        fixture.DetachGroupedSource();
        if (saveAlreadyScheduled)
            fixture.Invoke("SaveLayout");
        else
        {
            fixture.Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            typeof(MainWindow).GetField("_layoutDirty", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(fixture.Window, false);
        }

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<int> barrier = fixture.Field<FileOperationService>("_fileOperationService")
            .Enqueue<int>(token => { entered.Set(); release.Wait(token); return 0; });
        bool created = false;
        string createError = string.Empty;
        string switchError = string.Empty;
        string layoutBefore = string.Empty;
        string layoutAfter = string.Empty;
        string? activeBefore = null;
        string? activeAfter = null;
        int countBefore = 0, countAfter = 0, writesBefore = 0, writesAfter = 0;
        bool dirtyBefore = false, dirtyAfter = false, timerBefore = false, timerAfter = false;
        try
        {
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)), "临时队列应进入受控等待。");
            fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
            Assert.AreEqual(1, fixture.Field<int>("_fileOperationCount"), "使用实际排队的临时移动。");
            Assert.IsTrue(File.Exists(fixture.SourcePath));
            Assert.IsFalse(fixture.Window.TryActivateWorkspace(originalWorkspace, out switchError));
            layoutBefore = fixture.LayoutJson;
            activeBefore = fixture.Layout.ActiveWorkspaceId;
            countBefore = fixture.Layout.Workspaces.Count;
            dirtyBefore = fixture.Field<bool>("_layoutDirty");
            timerBefore = fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled;
            writesBefore = fixture.BackgroundWrites;
            created = fixture.Window.TryCreateWorkspace("B", out createError);
            layoutAfter = fixture.LayoutJson;
            activeAfter = fixture.Layout.ActiveWorkspaceId;
            countAfter = fixture.Layout.Workspaces.Count;
            dirtyAfter = fixture.Field<bool>("_layoutDirty");
            timerAfter = fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled;
            writesAfter = fixture.BackgroundWrites;
        }
        finally
        {
            release.Set();
        }

        // Drain real operations before asserting the rejected action, including on RED.
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 && barrier.IsCompleted);
        Assert.AreEqual("source content", File.ReadAllText(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        Assert.IsFalse(File.Exists(fixture.SourcePath));
        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 && File.Exists(fixture.SourcePath));
        string[] orderAfterUndo = fixture.Layout.Groups.Single().ItemNames.ToArray();
        bool hasAutoPosition = fixture.Layout.AutoClassificationOriginalPositions.TryGetValue(CompletionFixture.SourceName, out IconPosition? autoPositionAfterUndo);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        Assert.IsTrue(fixture.Window.TryCreateWorkspace("after-task", out string completedError), completedError);
        Assert.AreNotEqual(originalWorkspace, fixture.Layout.ActiveWorkspaceId);
        Assert.AreEqual("after-task", fixture.Layout.Workspaces.Single(workspace => workspace.Id == fixture.Layout.ActiveWorkspaceId).Name);
        Assert.IsTrue(fixture.Window.TryActivateWorkspace(originalWorkspace, out string completedSwitchError), completedSwitchError);

        Assert.IsFalse(created, "文件任务未完成时，新建并激活不得绕过工作区切换保护。");
        Assert.AreEqual(switchError, createError);
        Assert.AreEqual(layoutBefore, layoutAfter, "拒绝不得修改任何工作区快照或根布局。");
        Assert.AreEqual(activeBefore, activeAfter);
        Assert.AreEqual(countBefore, countAfter);
        Assert.AreEqual(dirtyBefore, dirtyAfter);
        Assert.AreEqual(timerBefore, timerAfter, "包括保留原先已有的待保存任务。");
        Assert.AreEqual(saveAlreadyScheduled, timerBefore);
        Assert.AreEqual(writesBefore, writesAfter);
        CollectionAssert.AreEqual(originalOrder, orderAfterUndo);
        Assert.IsTrue(hasAutoPosition);
        Assert.AreEqual(originalAutoPosition.X, autoPositionAfterUndo!.X);
        Assert.AreEqual(originalAutoPosition.Y, autoPositionAfterUndo.Y);
    }

    [STATestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void Undo_HistoryUsesAppendOrderDespiteClockChanges(int minuteOffset)
    {
        using var fixture = new CompletionFixture();
        var first = HistoryMove(fixture, 1);
        var last = HistoryMove(fixture, 2);
        last.RequestedUtc = first.RequestedUtc.AddMinutes(minuteOffset);
        last.StartedUtc = last.CompletedUtc = last.RequestedUtc;
        LoadHistory(fixture, [first, last]);

        StringAssert.Contains(fixture.Window.UndoFileMoveButton.ToolTip.ToString(), last.DisplayName);
    }

    [STATestMethod]
    [DataRow("expired", 19)]
    [DataRow("invalid", 20)]
    [DataRow("reused", 18)]
    public void Undo_HistoryLimitsValidMovesBeforeExcludingConsumedEntries(string scenario, int expected)
    {
        using var fixture = new CompletionFixture();
        var entries = Enumerable.Range(1, 21).Select(i => HistoryMove(fixture, i)).ToList();
        if (scenario == "invalid")
            entries[^1].ResultIdentity = "unrelated";
        else
        {
            if (scenario == "reused")
                entries[^1].DestinationPath = entries[^2].DestinationPath!.ToUpperInvariant();
            entries.Add(HistoryUndo(entries[^1]));
        }

        LoadHistory(fixture, entries);

        Assert.AreEqual(expected, fixture.HistoryCount);
    }

    [STATestMethod]
    [DataRow("conflict", false)]
    [DataRow("reverse", false)]
    [DataRow("unverified", false)]
    [DataRow("DestinationMissing", false)]
    [DataRow("DestinationChanged", false)]
    [DataRow("SourceOccupied", true)]
    [DataRow("canceled", true)]
    [DataRow("interrupted", true)]
    public void Undo_HistoryDistinguishesUnsafeAndRetryableAttempts(string scenario, bool canRetry)
    {
        using var fixture = new CompletionFixture();
        var move = HistoryMove(fixture, 1);
        var undo = HistoryUndo(move);
        switch (scenario)
        {
            case "conflict": undo.ExpectedIdentity = "other"; break;
            case "reverse": break;
            case "canceled": undo.State = FileOperationJournalState.Canceled; break;
            case "interrupted": undo.State = FileOperationJournalState.Interrupted; break;
            case "unverified": undo.State = FileOperationJournalState.Uncertain; break;
            default:
                undo.State = FileOperationJournalState.Failed;
                undo.ErrorCode = scenario;
                break;
        }

        LoadHistory(fixture, scenario == "reverse" ? [undo, move] : [move, undo]);

        Assert.AreEqual(canRetry, fixture.Window.UndoFileMoveButton.IsEnabled);
        Assert.AreEqual(canRetry ? 1 : 0, fixture.HistoryCount);
    }

    private static FileOperationJournalEntry HistoryMove(CompletionFixture fixture, int index)
    {
        DateTime time = DateTime.UtcNow.AddMinutes(index);
        string name = $"history-{index}.txt";
        return new()
        {
            Kind = FileOperationJournalKind.MoveIntoFolder, State = FileOperationJournalState.Succeeded,
            DisplayName = name, SourcePath = Path.Combine(fixture.DesktopPath, name),
            DestinationPath = Path.Combine(fixture.TargetPath, name), ExpectedIdentity = $"identity-{index}",
            RequestedUtc = time, StartedUtc = time, CompletedUtc = time
        };
    }

    private static FileOperationJournalEntry HistoryUndo(FileOperationJournalEntry move) => new()
    {
        Kind = FileOperationJournalKind.UndoMove, State = FileOperationJournalState.Succeeded,
        UndoOfEntryId = move.Id, ExpectedIdentity = move.ExpectedIdentity, DisplayName = move.DisplayName,
        SourcePath = move.DestinationPath, DestinationPath = move.SourcePath,
        StartedUtc = DateTime.UtcNow, CompletedUtc = DateTime.UtcNow
    };

    private static void LoadHistory(CompletionFixture fixture, List<FileOperationJournalEntry> entries)
    {
        var store = new FileOperationJournalStore(fixture.JournalPath);
        var journal = store.Load().Journal!;
        journal.Entries = entries;
        Assert.IsTrue(store.TrySave(journal, out string? error), error);
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.IsFalse(fixture.Field<bool>("_fileOperationJournalProtected"));
    }

    [STATestMethod]
    public void Undo_ProtectionDisablesButtonAndPassesThroughKeyboard()
    {
        using var fixture = new CompletionFixture();
        LoadHistory(fixture, [HistoryMove(fixture, 1)]);
        var key = NativeMethods.DesktopKeyboardCommand.UndoFileMove;
        Assert.IsTrue((bool)fixture.Invoke("CanExecuteDesktopKeyboardCommand", key)!);

        fixture.Invoke("ProtectFileOperationJournal", "只读测试");
        Assert.IsFalse(fixture.Window.UndoFileMoveButton.IsEnabled);
        StringAssert.Contains(fixture.Window.UndoFileMoveButton.ToolTip.ToString(), "保护");
        Assert.IsFalse((bool)fixture.Invoke("DesktopKeyboardCommandReceived", key)!);
        Assert.IsFalse((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        Assert.AreEqual(1, fixture.HistoryCount);
        Assert.HasCount(1, new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries);
    }

    [STATestMethod]
    public void Undo_QueuedShortcutCannotUndoAnotherMoveAfterHistoryChanges()
    {
        using var fixture = new CompletionFixture();
        var first = HistoryMove(fixture, 1);
        LoadHistory(fixture, [first]);
        Assert.IsTrue((bool)fixture.Invoke("DesktopKeyboardCommandReceived",
            NativeMethods.DesktopKeyboardCommand.UndoFileMove)!);
        var second = HistoryMove(fixture, 2);
        LoadHistory(fixture, [first, second]);
        bool dispatched = false;
        fixture.Window.Dispatcher.BeginInvoke(DispatcherPriority.Background, (Action)(() => dispatched = true));
        fixture.PumpUntil(() => dispatched);
        fixture.WaitForOperationsAndRefresh();

        Assert.AreEqual(2, fixture.HistoryCount);
        Assert.HasCount(2, new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries);
        StringAssert.Contains(fixture.Window.UndoFileMoveButton.ToolTip.ToString(), second.DisplayName);
    }

    [STATestMethod]
    [DataRow("identity")]
    [DataRow("parent")]
    [DataRow("locked")]
    public void Undo_TemporaryFailurePreservesCandidateAndAllowsExplicitRetry(string failure)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        string destination = Path.Combine(fixture.TargetPath, CompletionFixture.SourceName);
        string original = fixture.SourcePath;
        if (failure == "parent")
        {
            var move = new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries.Single();
            original = Path.Combine(fixture.Root, "former-directory", CompletionFixture.SourceName);
            move.SourcePath = original;
            LoadHistory(fixture, [move]);
        }
        using (IDisposable? blocked = failure switch
        {
            "identity" => new DesktopIdentityContinuityTests.IdentityReadGap(destination),
            "locked" => File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.Read),
            _ => null
        })
        {
            Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
            fixture.WaitForOperationsAndRefresh();
            Assert.IsFalse(File.Exists(original));
            if (failure == "parent") Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(original)));
            Assert.AreEqual(1, fixture.HistoryCount);
            StringAssert.Contains(fixture.Window.StatusText.Text, "重试");
            var attempt = new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries.Last();
            Assert.AreEqual(FileOperationJournalState.Failed, attempt.State);
            Assert.AreEqual(failure == "parent" ? "SourceParentUnavailable" : "DestinationUnverified", attempt.ErrorCode);
        }

        Assert.AreEqual("source content", File.ReadAllText(destination));
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.IsTrue(fixture.Window.UndoFileMoveButton.IsEnabled);
        if (failure == "parent") Directory.CreateDirectory(Path.GetDirectoryName(original)!);
        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.WaitForOperationsAndRefresh();

        Assert.AreEqual("source content", File.ReadAllText(original));
        Assert.IsFalse(File.Exists(destination));
        Assert.AreEqual(0, fixture.HistoryCount);
        Assert.HasCount(3, new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Undo_HandleMovesOnlyVerifiedItemWithoutOverwritingOriginal(bool directory)
    {
        using var fixture = new CompletionFixture();
        string moved = Path.Combine(fixture.TargetPath, "moved");
        if (directory) Directory.CreateDirectory(moved);
        string content = directory ? Path.Combine(moved, "内容.txt") : moved;
        File.WriteAllText(content, "retained");
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(moved, out string identity));

        Assert.AreEqual(UndoMoveCompletionKind.SourceOccupied,
            FileMoveUndoExecutor.Execute(moved, fixture.SourcePath, identity, default).Kind);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        string restored = Path.Combine(fixture.DesktopPath, "restored");
        Assert.AreEqual(UndoMoveCompletionKind.DestinationChanged,
            FileMoveUndoExecutor.Execute(moved, restored, "other-identity", default).Kind);
        Assert.Throws<OperationCanceledException>(() =>
            FileMoveUndoExecutor.Execute(moved, restored, identity, new CancellationToken(true)));
        Assert.AreEqual("retained", File.ReadAllText(content));
        Assert.AreEqual(UndoMoveCompletionKind.Success,
            FileMoveUndoExecutor.Execute(moved, restored, identity, default).Kind);
        Assert.IsTrue(FileOperationIdentityGuard.Matches(restored, identity));
        Assert.AreEqual("retained", File.ReadAllText(directory ? Path.Combine(restored, "内容.txt") : restored));
    }

    [STATestMethod]
    [DataRow("same", 0)]
    [DataRow("different-identity", 1)]
    [DataRow("different-source", 1)]
    public void Undo_LaterMoveToDifferentFolderRetiresOnlySameOriginal(string scenario, int expected)
    {
        using var fixture = new CompletionFixture();
        var first = HistoryMove(fixture, 1);
        var later = HistoryMove(fixture, 1);
        later.DestinationPath = Path.Combine(fixture.TargetPath, "elsewhere", later.DisplayName);
        if (scenario == "different-identity") later.ExpectedIdentity = "another";
        if (scenario == "different-source") later.SourcePath = Path.Combine(fixture.Root, "elsewhere", later.DisplayName);
        LoadHistory(fixture, [first, later, HistoryUndo(later)]);

        Assert.AreEqual(expected, fixture.HistoryCount);
    }

    [STATestMethod]
    public void Undo_FailedSnapshotPublicationBlocksStaleHistory()
    {
        using var fixture = new CompletionFixture();
        LoadHistory(fixture, [HistoryMove(fixture, 1)]);
        var current = fixture.Field<FileMoveUndoHistory>("_fileMoveHistory");
        var journal = fixture.Field<FileOperationJournalData>("_fileOperationJournal");
        // 模拟快照构建中断，损坏只存在于测试内存，不写入磁盘。
        journal.Entries.Add(null!);
        fixture.Invoke("PublishFileOperationJournalSnapshot");

        Assert.AreSame(current, fixture.Field<FileMoveUndoHistory>("_fileMoveHistory"));
        Assert.IsTrue(fixture.Field<bool>("_fileOperationJournalProtected"));
        Assert.IsFalse(fixture.Window.UndoFileMoveButton.IsEnabled);
        Assert.IsFalse((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        Assert.HasCount(1, new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries);
    }

    [STATestMethod]
    public void Undo_WindowDoesNotRefillAfterUndoAndNewMove()
    {
        using var fixture = new CompletionFixture();
        var moves = Enumerable.Range(1, 20).Select(i => HistoryMove(fixture, i)).ToList();
        moves.Add(HistoryUndo(moves[^1]));
        LoadHistory(fixture, moves);
        Assert.AreEqual(19, fixture.HistoryCount);
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();

        var history = fixture.Field<FileMoveUndoHistory>("_fileMoveHistory");
        Assert.AreEqual(FileMoveUndoStatus.Unavailable, history.StatusOf(moves[0].Id));
        Assert.AreEqual(19, history.Candidates.Count);
        Assert.AreEqual(CompletionFixture.SourceName, history.Next?.DisplayName);
        fixture.Invoke("InitializeFileOperationJournal");
        CollectionAssert.AreEqual(history.Candidates.Select(entry => entry.Id).ToArray(),
            fixture.Field<FileMoveUndoHistory>("_fileMoveHistory").Candidates.Select(entry => entry.Id).ToArray());
    }

    [STATestMethod]
    [DataRow("same-path")]
    [DataRow("root")]
    [DataRow("relative")]
    public void Undo_ConflictingPathEvidenceNeverBecomesCandidate(string scenario)
    {
        using var fixture = new CompletionFixture();
        var move = HistoryMove(fixture, 1);
        move.DestinationPath = scenario switch
        {
            "same-path" => move.SourcePath!.ToUpperInvariant(),
            "root" => Path.GetPathRoot(move.SourcePath),
            _ => "relative-file.txt"
        };
        LoadHistory(fixture, [move]);

        Assert.AreEqual(0, fixture.HistoryCount);
        Assert.AreEqual(FileMoveUndoStatus.NeedsReview,
            fixture.Field<FileMoveUndoHistory>("_fileMoveHistory").StatusOf(move.Id));
    }

    [STATestMethod]
    public void Undo_QueuedAndCompletedStatesAgreeAcrossAllEntrances()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        FileMoveUndoAvailability Current() => (FileMoveUndoAvailability)typeof(MainWindow)
            .GetProperty("CurrentUndoAvailability", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(fixture.Window)!;
        string moveId = Current().History.Next!.Id;
        var key = NativeMethods.DesktopKeyboardCommand.UndoFileMove;
        void Check(bool enabled, string expected)
        {
            var availability = Current();
            Assert.AreEqual(enabled, availability.CanUndo);
            Assert.AreEqual(enabled, fixture.Window.UndoFileMoveButton.IsEnabled);
            Assert.AreEqual(enabled, (bool)fixture.Invoke("CanExecuteDesktopKeyboardCommand", key)!);
            StringAssert.Contains(availability.DescribeMove(moveId), expected);
        }
        Check(true, "下一项撤销");
        using var release = new ManualResetEventSlim();
        var barrier = fixture.Field<FileOperationService>("_fileOperationService")
            .Enqueue<int>(token => { release.Wait(token); return 0; });
        try
        {
            Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
            Check(false, "正在撤销");
            Assert.IsFalse((bool)fixture.Invoke("DesktopKeyboardCommandReceived", key)!);
            Assert.IsFalse((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        }
        finally
        {
            release.Set();
            fixture.PumpUntil(() => barrier.IsCompleted);
            fixture.WaitForOperationsAndRefresh();
        }
        Check(false, "已成功撤销");
        fixture.Invoke("InitializeFileOperationJournal");
        Check(false, "已成功撤销");
        Assert.HasCount(2, new FileOperationJournalStore(fixture.JournalPath).Load().Journal!.Entries);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }

    [STATestMethod]
    public void Undo_SuccessConsumesHistoryAfterReconstructingJournalSnapshot()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        Assert.AreEqual(1, fixture.HistoryCount);

        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.WaitForOperationsAndRefresh();

        Assert.AreEqual(0, fixture.HistoryCount,
            "成功撤销必须消费相同账本ID的历史，不能再次尝试已经移回的项目。");
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Undo_RenamingAnotherItemAtSourceCannotRedirectTheMove(bool reloadJournal)
    {
        using var fixture = new CompletionFixture();
        const string name = CompletionFixture.SourceName;
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Synchronize();
        fixture.Layout.ItemTags[name] = ["原文件"];
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Add(name);
        fixture.DetachGroupedSource();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();

        File.WriteAllText(fixture.SourcePath, "another item");
        fixture.Synchronize();
        string renamed = Path.Combine(fixture.DesktopPath, "replacement.txt");
        File.Move(fixture.SourcePath, renamed);
        fixture.Synchronize();
        string movedAside = Path.Combine(fixture.Root, "kept.txt");
        File.Move(renamed, movedAside);
        fixture.Synchronize();
        if (reloadJournal) fixture.Invoke("InitializeFileOperationJournal");

        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.WaitForOperationsAndRefresh();
        var undo = fixture.Field<FileOperationJournalData>("_fileOperationJournal").Entries.Last();
        Assert.AreEqual(fixture.SourcePath, undo.DestinationPath);
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.AreEqual("another item", File.ReadAllText(movedAside));
        Assert.IsFalse(File.Exists(renamed));
        CollectionAssert.AreEqual(new[] { "原文件" }, fixture.Layout.ItemTags[name]);
        Assert.Contains(name, fixture.Layout.Groups.Single().ManuallyAssignedItemNames);
        Assert.Contains(undo.Id, fixture.Layout.ProcessedUndoLayoutEntryIds);
    }

    [STATestMethod]
    public void Undo_LegacyMoveWithoutLayoutStillConsumesHistoryOnce()
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.WaitForOperationsAndRefresh();
        var store = new FileOperationJournalStore(fixture.JournalPath);
        var journal = store.Load().Journal!;
        journal.Entries.Single().LayoutSnapshot = null;
        Assert.IsTrue(store.TrySave(journal, out string? error), error);
        fixture.Invoke("InitializeFileOperationJournal");

        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.WaitForOperationsAndRefresh();
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.AreEqual(0, fixture.HistoryCount);
        fixture.Invoke("InitializeFileOperationJournal");
        Assert.IsFalse((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        Assert.HasCount(2, store.Load().Journal!.Entries);
        Assert.IsFalse(fixture.Layout.Groups.Single().ItemNames.Contains(CompletionFixture.SourceName));
    }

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

    [STATestMethod]
    [DataRow(false, false)]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public void Undo_QueuedMoveFeedbackAndScanCannotRemoveRestoredGroupItem(bool namedWorkspace, bool delayedMoveFeedback)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareGroupedDrag();
        fixture.Invoke("ResetAllInteractionState", true);
        fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Add(CompletionFixture.SourceName);
        fixture.Layout.Workspaces.Clear();
        fixture.Layout.ActiveWorkspaceId = null;
        if (namedWorkspace)
            Assert.IsTrue(fixture.Window.TryCreateWorkspace("A", out string error), error);
        string[] originalOrder = fixture.Layout.Groups.Single().ItemNames.ToArray();
        IconPosition originalPosition = fixture.Layout.AutoClassificationOriginalPositions[CompletionFixture.SourceName];
        fixture.DetachGroupedSource();
        Assert.AreEqual(0, fixture.Field<int>("_refreshWorkerRunning"));
        var recorder = new DesktopRefreshPerformanceRecorder();
        fixture.Window.RefreshPerformanceRecorder = recorder;

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<int> barrier = fixture.Field<FileOperationService>("_fileOperationService")
            .Enqueue<int>(token => { entered.Set(); release.Wait(token); return 0; });
        try
        {
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
            fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
            if (!delayedMoveFeedback)
            {
                int rebuilds = recorder.Samples.Count(sample => sample.Stage == "visuals/targets");
                fixture.PumpUntil(() => recorder.Samples.Count(sample => sample.Stage == "visuals/targets") > rebuilds);
                Assert.AreEqual(1, fixture.Field<int>("_fileOperationCount"));
            }
        }
        finally { release.Set(); }
        fixture.PumpForegroundUntil(() => fixture.Field<int>("_fileOperationCount") == 0 && barrier.IsCompleted);
        // Let the worker capture the missing source, while its Background-priority UI apply stays queued.
        Assert.IsTrue(SpinWait.SpinUntil(() => recorder.Samples.Any(sample => sample.Stage == "scan"), TimeSpan.FromSeconds(8)));
        Assert.IsFalse(File.Exists(fixture.SourcePath));
        Assert.AreEqual(1, fixture.Field<int>("_refreshWorkerRunning"));

        Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
        fixture.PumpForegroundUntil(() => fixture.Field<int>("_fileOperationCount") == 0);
        string[] immediatelyRestoredOrder = fixture.Layout.Groups.Single().ItemNames.ToArray();
        bool immediatelyRestoredManualAssignment = fixture.Layout.Groups.Single().ManuallyAssignedItemNames.Contains(CompletionFixture.SourceName);

        // Drain both the old scan and the fresh scan requested by undo before checking the final layout.
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 &&
            fixture.Field<int>("_refreshWorkerRunning") == 0 && fixture.Field<int>("_refreshRequested") == 0);

        CollectionAssert.AreEqual(originalOrder, immediatelyRestoredOrder, "撤销回调应先正确恢复分组顺序。");
        Assert.IsTrue(immediatelyRestoredManualAssignment);
        Assert.IsTrue(recorder.Samples.Count(sample => sample.Stage == "scan") >= 2, "撤销后仍须扫描最新文件状态。");
        Assert.AreEqual("source content", File.ReadAllText(fixture.SourcePath));
        Assert.IsFalse(File.Exists(Path.Combine(fixture.TargetPath, CompletionFixture.SourceName)));
        Assert.IsTrue(fixture.Field<Dictionary<string, string>>("_desktopItems").ContainsKey(CompletionFixture.SourceName));
        StringAssert.Contains(fixture.Window.StatusText.Text, "已撤销");
        CollectionAssert.AreEqual(originalOrder, fixture.Layout.Groups.Single().ItemNames,
            $"刷新不能把刚撤销恢复的项目再次移出分组。原顺序={string.Join(',', originalOrder)}；最终={string.Join(',', fixture.Layout.Groups.Single().ItemNames)}；阶段={string.Join(',', recorder.Samples.Select(sample => sample.Stage))}");
        Assert.Contains(CompletionFixture.SourceName, fixture.Layout.Groups.Single().ManuallyAssignedItemNames);
        Assert.IsTrue(fixture.Layout.AutoClassificationOriginalPositions.TryGetValue(CompletionFixture.SourceName, out IconPosition? restoredPosition));
        Assert.AreEqual(originalPosition.X, restoredPosition.X);
        Assert.AreEqual(originalPosition.Y, restoredPosition.Y);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Undo_FailedAfterRefreshRestoresReplacementIconInteraction(bool destinationReplaced)
    {
        using var fixture = new CompletionFixture();
        fixture.PrepareFreeDragWithNeighborPreview();
        fixture.Complete((_, _, _, _, _) => MessageBoxResult.OK);
        fixture.PumpUntil(() => fixture.Field<int>("_fileOperationCount") == 0 &&
            fixture.Field<int>("_refreshWorkerRunning") == 0);
        string destination = Path.Combine(fixture.TargetPath, CompletionFixture.SourceName);
        File.Move(destination, destination + ".original");
        if (destinationReplaced) File.WriteAllText(destination, "replacement destination");
        File.WriteAllText(fixture.SourcePath, "replacement source");

        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        Task<int> barrier = fixture.Field<FileOperationService>("_fileOperationService")
            .Enqueue<int>(token => { entered.Set(); release.Wait(token); return 0; });
        string layoutBefore = string.Empty;
        try
        {
            Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
            Assert.IsTrue((bool)fixture.Invoke("QueueUndoLastFileMove")!);
            fixture.Synchronize();
            FrameworkElement busy = fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[CompletionFixture.SourceName];
            Assert.IsFalse(busy.IsHitTestVisible);
            Assert.AreEqual(0.52, busy.Opacity);
            fixture.Field<HashSet<string>>("_selectedItemNames").Add(CompletionFixture.SourceName);
            // 排除之前的待保存任务，仅核对稳定布局的失败收尾是否额外请求保存。
            fixture.Field<DispatcherTimer>("_layoutSaveTimer").Stop();
            typeof(MainWindow).GetField("_layoutDirty", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(fixture.Window, false);
            layoutBefore = fixture.LayoutJson;
        }
        finally
        {
            release.Set();
            fixture.PumpUntil(() => barrier.IsCompleted && fixture.Field<int>("_fileOperationCount") == 0);
        }

        FrameworkElement completed = fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[CompletionFixture.SourceName];
        fixture.Synchronize();
        Assert.AreSame(completed, fixture.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[CompletionFixture.SourceName],
            "普通同步遇到未变化快照会复用图标，不能依赖它恢复忙碌状态。");
        Assert.IsTrue(completed.IsHitTestVisible, "撤销失败释放预留后，新文件图标必须恢复点击。");
        Assert.AreEqual(1.0, completed.Opacity);
        StringAssert.Contains(fixture.Window.StatusText.Text, destinationReplaced ? "已被替换" : "已不存在");
        Assert.AreEqual(0, fixture.HistoryCount);
        Assert.IsTrue(fixture.Field<HashSet<string>>("_selectedItemNames").Contains(CompletionFixture.SourceName));
        Assert.HasCount(0, fixture.Field<HashSet<string>>("_pendingFileOperationPaths"));
        Assert.AreEqual(layoutBefore, fixture.LayoutJson);
        Assert.IsFalse(fixture.Field<bool>("_layoutDirty"));
        Assert.IsFalse(fixture.Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
        Assert.AreEqual("replacement source", File.ReadAllText(fixture.SourcePath));
        Assert.AreEqual("source content", File.ReadAllText(destination + ".original"));
        if (destinationReplaced) Assert.AreEqual("replacement destination", File.ReadAllText(destination));
        else Assert.IsFalse(File.Exists(destination));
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
        CollectionAssert.AreEqual(tags, restoredTags);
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

    private sealed class CompletionFixture : IDisposable
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        public const string SourceName = "source.txt";
        public const string NeighborName = "neighbor.txt";
        public string Root { get; } = Path.Combine(TestProjectFiles.Root, "artifacts", "physical-folder-drop", Guid.NewGuid().ToString("N"));
        public string DesktopPath => Path.Combine(Root, "desktop");
        public string SourcePath => Path.Combine(DesktopPath, SourceName);
        public string TargetPath => Path.Combine(DesktopPath, "target");
        public string JournalPath => Path.Combine(Root, "operation-journal.json");
        public string LayoutPath => Path.Combine(Root, "layout.json");
        public MainWindow Window { get; }
        public AppLayoutData Layout => Field<AppLayoutData>("_appLayout");
        public string LayoutJson => JsonSerializer.Serialize(Layout);
        public int HistoryCount => Field<FileMoveUndoHistory>("_fileMoveHistory").Candidates.Count;
        public int BackgroundWrites;
        private readonly OffscreenSource _source;
        private readonly SynchronizationContext? _previousSynchronizationContext;
        private FrameworkElement _dragged = null!;
        private FrameworkElement _neighbor = null!;
        private GroupInfo? _group;

        public CompletionFixture(Action? beforePathRead = null)
        {
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(TargetPath);
            File.WriteAllText(SourcePath, "source content");
            Window = new MainWindow(false, _ => Interlocked.Increment(ref BackgroundWrites), new DesktopPathResolver(_ =>
            {
                beforePathRead?.Invoke();
                return DesktopPath;
            }));
            // 拖放断言不依赖原生位图；保留真实 STA 队列，隔离 Shell 提取及其迟到诊断。
            Field<ShellIconLoadService>("_shellIconLoadService").Dispose();
            Set("_shellIconLoadService", new ShellIconLoadService((_, _) => null));
            _previousSynchronizationContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Window.Dispatcher));
            Set("_desktopSnapshotInitialized", true);
            Set("_isSafeModeActive", true);
            Set("_desktopGeometry", new DesktopGeometry([new DesktopMonitorRegion { DeviceName = "test", Bounds = new Rect(0, 0, 1200, 800), WorkArea = new Rect(0, 0, 1200, 800), IsPrimary = true }]));
            Set("_layoutFilePath", LayoutPath);
            Set("_layoutExitRecoveryPath", Path.Combine(Root, "layout-recovery.json"));
            Set("_sessionMarkerPath", Path.Combine(Root, "session.json"));
            Set("_fileOperationJournalPath", JournalPath);
            Set("_fileOperationJournalStore", new FileOperationJournalStore(JournalPath));
            AppDiagnostics diagnostics = Field<AppDiagnostics>("_diagnostics");
            typeof(AppDiagnostics).GetField("_logDirectory", PrivateInstance)!.SetValue(diagnostics, Root);
            typeof(AppDiagnostics).GetField("_logPath", PrivateInstance)!.SetValue(diagnostics, Path.Combine(Root, "diagnostics.log"));
            Layout.Groups.Clear();
            Layout.FolderPortals.Clear();
            Layout.RecycleBinWidget.IsVisible = false;
            Layout.SnapToGrid = false;
            Layout.IsEditMode = true;
            Layout.FreeIcons["target"] = new IconPosition { X = 600, Y = 480 };
            Field<Dictionary<string, string>>("_desktopItems")[SourceName] = SourcePath;
            Field<Dictionary<string, string>>("_desktopItems")["target"] = TargetPath;
            Field<Dictionary<string, System.Windows.Media.Imaging.BitmapSource?>>("_iconCache")["ext:.txt"] = null;
            Window.RootGrid = new Grid();
            Window.IconCanvas = new Canvas { Width = 1200, Height = 800 };
            Window.RootGrid.Children.Add(Window.IconCanvas);
            _source = new OffscreenSource(Window.RootGrid);
        }

        public void SeedCollision(bool collision)
        {
            if (collision) File.WriteAllText(Path.Combine(TargetPath, SourceName), "existing content");
        }

        public void PrepareFreeDragWithNeighborPreview()
        {
            string neighborPath = Path.Combine(DesktopPath, NeighborName);
            File.WriteAllText(neighborPath, "neighbor content");
            Field<Dictionary<string, string>>("_desktopItems")[NeighborName] = neighborPath;
            Layout.FreeIcons[SourceName] = new IconPosition { X = 40, Y = 50 };
            Layout.FreeIcons[NeighborName] = new IconPosition { X = 140, Y = 50 };
            Layout.AutoClassificationOriginalPositions[SourceName] = new IconPosition { X = 40, Y = 50 };
            _dragged = new Border { Tag = new IconTag { DisplayName = SourceName, FullPath = SourcePath } };
            _neighbor = new Border { Tag = new IconTag { DisplayName = NeighborName, FullPath = neighborPath } };
            Window.IconCanvas.Children.Add(_dragged);
            Window.IconCanvas.Children.Add(_neighbor);
            Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[SourceName] = _dragged;
            Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals")[NeighborName] = _neighbor;
            Set("_pushPreviewOriginalPositions", Layout.FreeIcons.ToDictionary(pair => pair.Key, pair => new IconPosition { X = pair.Value.X, Y = pair.Value.Y }));
            Set("_pushPreviewPositions", new Dictionary<string, IconPosition> { [SourceName] = new() { X = 440, Y = 450 }, [NeighborName] = new() { X = 240, Y = 50 } });
            Set("_pushPreviewDraggedName", SourceName);
            Canvas.SetLeft(_neighbor, 240);
            Canvas.SetTop(_neighbor, 50);
            SetDrag();
        }

        public void PrepareGroupedDrag()
        {
            _group = new GroupInfo { Id = "nonempty", Name = "非空测试分类", X = 30, Y = 30, Width = 360, Height = 240, IsSizeLocked = true, ItemNames = ["before.txt", SourceName, "after.txt"] };
            Layout.Groups.Add(_group);
            foreach (string name in _group.ItemNames.Where(name => name != SourceName))
            {
                string path = Path.Combine(DesktopPath, name);
                File.WriteAllText(path, name);
                Field<Dictionary<string, string>>("_desktopItems")[name] = path;
            }
            Layout.AutoClassificationOriginalPositions[SourceName] = new IconPosition { X = 40, Y = 50 };
            Rebuild();
            DetachGroupedSource();
        }

        public void DetachGroupedSource()
        {
            VirtualizingGroupPanel panel = GroupPanel;
            panel.Measure(new Size(panel.Width, 160));
            panel.Arrange(new Rect(0, 0, panel.Width, 160));
            _dragged = panel.Children.OfType<FrameworkElement>().Single(element => element.Tag is IconTag tag && tag.DisplayName == SourceName);
            Assert.IsTrue(panel.DetachForDrag(_dragged));
            Window.IconCanvas.Children.Add(_dragged);
            Set("_groupedIconDragSourceGroup", _group!);
            SetDrag();
        }

        private VirtualizingGroupPanel GroupPanel => Field<Dictionary<string, VirtualizingGroupPanel>>("_groupItemPanels")[_group!.Id];
        private void SetDrag()
        {
            Canvas.SetLeft(_dragged, 440);
            Canvas.SetTop(_dragged, 450);
            Set("_draggedElement", _dragged);
            Set("_dragOriginalPosition", new IconPosition { X = 40, Y = 50 });
            Set("_dragAllowsLayoutMove", true);
            Set("_activePhysicalFolderDropPath", TargetPath);
        }

        public object CaptureUndo()
        {
            object snapshot = Invoke("CaptureGroupLayoutSnapshot")!;
            Set("_lastSmartLayoutSnapshot", snapshot);
            Window.UndoSmartLayoutButton.IsEnabled = true;
            return snapshot;
        }

        public void AssertUndo(object snapshot)
        {
            Assert.AreSame(snapshot, Field<object>("_lastSmartLayoutSnapshot"));
            Assert.IsTrue(Window.UndoSmartLayoutButton.IsEnabled);
        }

        public void AssertPrompt(string message, MessageBoxButton buttons, MessageBoxImage image, MessageBoxResult defaultResult, bool collision)
        {
            StringAssert.Contains(message, Path.GetFullPath(TargetPath));
            StringAssert.Contains(message, SourceName);
            Assert.AreEqual(MessageBoxButton.OKCancel, buttons);
            Assert.AreEqual(MessageBoxImage.Question, image);
            Assert.AreEqual(MessageBoxResult.Cancel, defaultResult);
            Assert.AreEqual(collision, message.Contains("自动生成", StringComparison.Ordinal));
        }

        public void AssertInteractionRestored()
        {
            Assert.IsNull(Field<object?>("_draggedElement"));
            Assert.IsNull(Field<object?>("_groupedIconDragSourceGroup"));
            Assert.IsNull(Field<object?>("_dragOriginalPosition"));
            Assert.IsNull(Field<object?>("_pushPreviewPositions"));
            Assert.IsNull(Field<object?>("_pushPreviewOriginalPositions"));
            Assert.IsNull(Field<object?>("_activePhysicalFolderDropPath"));
            Assert.IsFalse(Field<bool>("_dragAllowsLayoutMove"));
        }

        public void AssertFreeVisualsRestored()
        {
            Assert.AreEqual(40, Canvas.GetLeft(_dragged));
            Assert.AreEqual(50, Canvas.GetTop(_dragged));
            Assert.AreEqual(140, Canvas.GetLeft(_neighbor));
            Assert.AreEqual(50, Canvas.GetTop(_neighbor));
        }

        public void AssertGroupedVisualRestored()
        {
            // 离屏重建没有 HWND 布局循环；仅完成测量，不再次重建或恢复模型。
            Assert.IsTrue(GroupPanel.IsStable, "取消后不能保留源槽位的拖动抑制。");
            GroupPanel.Measure(new Size(GroupPanel.Width, 160));
            GroupPanel.Arrange(new Rect(0, 0, GroupPanel.Width, 160));
            CollectionAssert.AreEqual(new[] { "before.txt", SourceName, "after.txt" }, GroupPanel.GetItemNamesSnapshot().ToArray());
            Assert.AreEqual(3, GroupPanel.Children.OfType<FrameworkElement>().Count(element => element.Tag is IconTag));
            FrameworkElement restored = GroupPanel.Children.OfType<FrameworkElement>().Single(element => element.Tag is IconTag tag && tag.DisplayName == SourceName);
            Assert.AreSame(GroupPanel, VisualTreeHelper.GetParent(restored));
        }

        public void AssertNoOperationOrSave()
        {
            Assert.AreEqual(0, Field<int>("_fileOperationCount"));
            Assert.AreEqual(0, Field<HashSet<string>>("_pendingFileOperationPaths").Count);
            Assert.AreEqual(0, Field<FileOperationJournalData>("_fileOperationJournal").Entries.Count);
            Assert.IsFalse(File.Exists(JournalPath));
            Assert.IsFalse(Field<DispatcherTimer>("_layoutSaveTimer").IsEnabled);
            Assert.IsFalse(Field<bool>("_layoutDirty"));
            Assert.AreEqual(0, BackgroundWrites);
        }

        public void AssertSourceAndCollisionUnchanged(bool collision)
        {
            Assert.AreEqual("source content", File.ReadAllText(SourcePath));
            string destination = Path.Combine(TargetPath, SourceName);
            if (collision) Assert.AreEqual("existing content", File.ReadAllText(destination));
            else Assert.IsFalse(File.Exists(destination));
        }

        public T Field<T>(string name) => (T)typeof(MainWindow).GetField(name, PrivateInstance)!.GetValue(Window)!;
        private void Set(string name, object value) => typeof(MainWindow).GetField(name, PrivateInstance)!.SetValue(Window, value);
        public object? Invoke(string name, params object[] args) => typeof(MainWindow).GetMethod(name, PrivateInstance)!.Invoke(Window, args);
        public void PersistLayout()
        {
            Set("_layoutDirty", true);
            Invoke("SaveLayoutNow");
            Assert.IsFalse(Field<bool>("_layoutDirty"), "临时布局应已同步保存。");
        }

        public void ReloadSavedLayout() => Invoke("ApplyLayoutJson", File.ReadAllText(LayoutPath));

        public void Rebuild()
        {
            Invoke("RebuildDesktopIconsCore", new HashSet<string>(), false);
            Window.RootGrid.Measure(new Size(1200, 800));
            Window.RootGrid.Arrange(new Rect(0, 0, 1200, 800));
        }

        public void Complete(Func<string, string, MessageBoxButton, MessageBoxImage, MessageBoxResult, MessageBoxResult> confirm)
        {
            var targets = Field<Dictionary<string, FrameworkElement>>("_physicalFolderDropTargets");
            if (!targets.ContainsKey(TargetPath))
            {
                var target = new Border { Width = 100, Height = 100, Tag = new IconTag { DisplayName = "target", FullPath = TargetPath } };
                Canvas.SetLeft(target, 600);
                Canvas.SetTop(target, 480);
                Window.IconCanvas.Children.Add(target);
                targets[TargetPath] = target;
            }
            Window.RootGrid.Measure(new Size(1200, 800));
            Window.RootGrid.Arrange(new Rect(0, 0, 1200, 800));
            MethodInfo? method = typeof(MainWindow).GetMethod("CompleteIconDrop", PrivateInstance);
            Assert.IsNotNull(method, "MouseUp 和测试应共同执行最终命中、确认与布局保存的完整完成路径。");
            method.Invoke(Window, [new Point(610, 490), confirm]);
        }

        public void WaitForOperationsAndRefresh() => PumpUntil(() => Field<int>("_fileOperationCount") == 0 &&
            Field<int>("_refreshWorkerRunning") == 0 && Field<int>("_refreshRequested") == 0);

        public void Synchronize()
        {
            Task task = (Task)Invoke("RefreshDesktopSnapshotAsync", false, null!)!;
            PumpUntil(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }

        public void PumpForegroundUntil(Func<bool> completed)
        {
            var frame = new DispatcherFrame();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            bool pumping = true;
            void Check()
            {
                if (!pumping) return;
                if (completed() || elapsed.Elapsed > TimeSpan.FromSeconds(10))
                {
                    frame.Continue = false;
                    return;
                }
                Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)Check);
            }
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Normal, (Action)Check);
            try { Dispatcher.PushFrame(frame); }
            finally { pumping = false; }
            Assert.IsTrue(completed(), "文件操作回调应完成，后台优先级的扫描应用仍保持排队。");
        }

        public void PumpUntil(Func<bool> completed)
        {
            var frame = new DispatcherFrame();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
            timer.Tick += (_, _) => { if (completed() || elapsed.Elapsed > TimeSpan.FromSeconds(10)) frame.Continue = false; };
            timer.Start();
            try { Dispatcher.PushFrame(frame); }
            finally { timer.Stop(); }
            Assert.IsTrue(completed(), "临时文件操作应在期限内完成。");
        }

        public void Dispose()
        {
            Set("_isClosing", true);
            foreach (FieldInfo field in typeof(MainWindow).GetFields(PrivateInstance).Where(field => field.FieldType == typeof(DispatcherTimer)))
                ((DispatcherTimer)field.GetValue(Window)!).Stop();
            Field<CancellationTokenSource>("_lifetimeCts").Cancel();
            Invoke("CancelScheduledDesktopRefresh");
            Invoke("StopDesktopWatchers");
            Field<RefreshCancellationEpoch>("_refreshCancellationEpoch").Dispose();
            Invoke("StopAsyncIconLoading");
            Field<FileOperationService>("_fileOperationService").Dispose();
            Field<FolderPortalWatcherCoordinator>("_folderPortalWatcherCoordinator").Dispose();
            Field<CancellationTokenSource>("_lifetimeCts").Dispose();
            Field<SemaphoreSlim>("_layoutWriteGate").Dispose();
            _source.Dispose();
            SynchronizationContext.SetSynchronizationContext(_previousSynchronizationContext);
            string parent = Path.GetFullPath(Path.Combine(TestProjectFiles.Root, "artifacts", "physical-folder-drop")) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(Root);
            Assert.IsTrue(target.StartsWith(parent, StringComparison.OrdinalIgnoreCase));
            Directory.Delete(target, recursive: true);
        }
    }
    private sealed class PreviewFixture : IDisposable
    {
        public const string FolderPath = @"C:\Test\folder";
        private readonly MainWindow _window = new(startQuietly: false);
        private readonly OffscreenSource _source;
        public GroupInfo Group { get; } = new() { Id = "group", Name = "测试" };
        public Border Source { get; } = new() { Tag = new IconTag { FullPath = @"C:\Test\source.txt" } };
        public VirtualizingGroupPanel Panel { get; }

        public PreviewFixture()
        {
            // 仅离屏测量测试控件，不显示窗口、不访问或移动真实文件。
            _window.IconCanvas = new Canvas();
            _source = new OffscreenSource(_window.IconCanvas);
            Panel = new VirtualizingGroupPanel(
                [new("folder", FolderPath), new("file.txt", @"C:\Test\file.txt")],
                item =>
                {
                    var visual = new Border
                    {
                        Tag = new IconTag { FullPath = item.FullPath, DisplayName = item.DisplayName, Group = Group }
                    };
                    if (item.FullPath == FolderPath)
                    {
                        ((Dictionary<string, FrameworkElement>)Field("_physicalFolderDropTargets")!)[FolderPath] = visual;
                    }
                    return visual;
                }, _ => { }, 3, 100, 80, 0)
            { Width = 300, Height = 160, VerticalAlignment = VerticalAlignment.Top };
            var target = new Border { Width = 300, Height = 200, Child = Panel };
            _window.IconCanvas.Children.Add(target);
            ((AppLayoutData)Field("_appLayout")!).Groups.Add(Group);
            ((Dictionary<string, FrameworkElement>)Field("_groupDropTargets")!)[Group.Id] = target;
            ((Dictionary<string, VirtualizingGroupPanel>)Field("_groupItemPanels")!)[Group.Id] = Panel;
            Layout();
            Assert.IsTrue(target.IsVisible,
                $"离屏目标可见性：canvas={_window.IconCanvas.IsVisible}，target={target.IsVisible}，尺寸={target.RenderSize}，面板={Panel.RenderSize}");
            object[] boundsArguments = [target, Rect.Empty];
            bool hasBounds = (bool)typeof(MainWindow)
                .GetMethod("TryGetElementBoundsOnCanvas", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(_window, boundsArguments)!;
            Assert.IsTrue(hasBounds && ((Rect)boundsArguments[1]).Contains(new Point(50, 30)),
                $"目标边界：{boundsArguments[1]}，尺寸={target.RenderSize}，位置={target.TranslatePoint(new Point(), _window.IconCanvas)}");
        }

        public void Layout()
        {
            _window.IconCanvas.Measure(new Size(400, 300));
            _window.IconCanvas.Arrange(new Rect(0, 0, 400, 300));
        }

        public object? Field(string name) => typeof(MainWindow)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(_window);

        public void Preview(Point point)
        {
            foreach (string method in new[] { "UpdateGroupDropPreview", "UpdatePhysicalFolderDropPreview" })
            {
                typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(_window, [point, Source]);
            }
        }

        public void AssertFolderSelected()
        {
            Assert.AreEqual(FolderPath, Field("_activePhysicalFolderDropPath"));
            Assert.IsNull(Field("_activeGroupDropTarget"));
            Assert.IsFalse(Panel.Children.OfType<Border>().Any(child => !child.IsHitTestVisible));
            StringAssert.Contains(_window.StatusText.Text, "松开可移入真实文件夹");
        }

        public void AssertInsertionSelected()
        {
            Assert.IsNull(Field("_activePhysicalFolderDropPath"));
            Assert.AreSame(Group, Field("_activeGroupDropTarget"));
            Assert.IsTrue(Panel.Children.OfType<Border>().Any(child => !child.IsHitTestVisible));
        }

        public void Dispose()
        {
            ((DispatcherTimer)Field("_layoutSaveTimer")!).Stop();
            _source.Dispose();
        }
    }

    private sealed class OffscreenSource : PresentationSource, IDisposable
    {
        private readonly Visual _root;
        private bool _disposed;
        public OffscreenSource(Visual root)
        {
            _root = root;
            AddSource();
            RootChanged(null, root);
        }

        public override Visual RootVisual { get => _root; set => throw new NotSupportedException(); }
        public override bool IsDisposed => _disposed;
        protected override CompositionTarget GetCompositionTargetCore() => null!;
        public void Dispose()
        {
            RootChanged(_root, null);
            RemoveSource();
            _disposed = true;
        }
    }
}
