using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

public sealed partial class PhysicalFolderDropTests
{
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
}
