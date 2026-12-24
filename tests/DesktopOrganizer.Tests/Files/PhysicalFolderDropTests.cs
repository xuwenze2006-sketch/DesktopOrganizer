using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Reflection;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed partial class PhysicalFolderDropTests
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
}
