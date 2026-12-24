using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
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
}
