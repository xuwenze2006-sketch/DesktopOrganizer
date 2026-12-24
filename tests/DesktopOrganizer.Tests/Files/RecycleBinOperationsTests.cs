using System.IO;
using Fixture = DesktopOrganizer.Tests.DesktopFileClipboardTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RecycleBinOperationsTests
{
    private static readonly RecycleBinStatus Confirmed = new(true, 2, 100, 0);

    [STATestMethod]
    public void Batch_ReturnedOriginalKeepsLayoutWithoutRewritingSuccess()
    {
        using var fixture = new Fixture();
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(fixture.Source, out var id));
        var result = Result("source.txt", FileOperationJournalState.Succeeded);
        result.Entry.SourcePath = fixture.Source;
        result.Entry.ExpectedIdentity = id;
        File.Move(fixture.Source, fixture.Source + ".moved");
        Assert.AreEqual(1, RecycleBatchCompletion.Summarize([result]).ToRemove.Count);
        File.Move(fixture.Source + ".moved", fixture.Source);

        var batch = RecycleBatchCompletion.Summarize([result]);
        Assert.IsEmpty(batch.ToRemove);
        StringAssert.Contains(batch.Message, "保留布局");
        Assert.AreSame(result.Entry, batch.Succeeded.Single());
        Assert.AreEqual(FileOperationJournalState.Succeeded, result.Entry.State);
    }

    [STATestMethod]
    public void LateCompletion_PreservesSelectionAndMetadataOfNewFileAtSamePath()
    {
        using var fixture = new Fixture();
        const string name = "source.txt";
        fixture.Synchronize();
        var layout = fixture.Field<AppLayoutData>("_appLayout");
        string oldId = layout.ItemIdentities[name].FileId!;
        System.IO.File.Move(fixture.Source, fixture.Source + ".old");
        System.IO.File.WriteAllText(fixture.Source, "replacement");
        fixture.Synchronize();
        Assert.AreNotEqual(oldId, layout.ItemIdentities[name].FileId);
        layout.ItemTags[name] = ["新标签"];
        layout.InboxItems[name] = new InboxItemInfo { ReviewState = InboxReviewState.Deferred };
        layout.Groups.Add(new GroupInfo { Name = "新分组", ItemNames = [name] });
        fixture.Selected.Add(name);

        var removed = typeof(MainWindow).GetMethod("RemoveDesktopItemAfterPhysicalOperation",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(fixture.Window, [name, fixture.Source, oldId]);
        Assert.IsFalse((bool)removed!);

        Assert.AreEqual(fixture.Source, fixture.Items[name]);
        Assert.Contains(name, fixture.Selected);
        Assert.Contains("新标签", layout.ItemTags[name]);
        Assert.AreEqual(InboxReviewState.Deferred, layout.InboxItems[name].ReviewState);
        Assert.Contains(name, layout.Groups.Single(group => group.Name == "新分组").ItemNames);
    }

    [TestMethod]
    [DataRow(false, 2, 100)]
    [DataRow(true, 0, 0)]
    [DataRow(true, 3, 100)]
    [DataRow(true, 2, 101)]
    public void Empty_ChangedOrUnavailableDoesNotCallShell(bool available, int count, int bytes)
    {
        int calls = 0;
        var result = RecycleBinOperations.Empty(Confirmed,
            () => new RecycleBinStatus(available, count, bytes, 0), () => ++calls, default);
        Assert.AreEqual(0, calls);
        Assert.AreEqual(FileOperationJournalState.Canceled, result.State);
        Assert.AreEqual("recycle_bin_changed", result.ErrorCode);
    }

    [TestMethod]
    public void Empty_CanceledDuringQueryDoesNotCallShell()
    {
        using var cancel = new CancellationTokenSource();
        int calls = 0;
        Assert.ThrowsExactly<OperationCanceledException>(() => RecycleBinOperations.Empty(
            Confirmed, () => { cancel.Cancel(); return Confirmed; }, () => ++calls, cancel.Token));
        Assert.AreEqual(0, calls);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-2147467259)]
    public void Empty_UnchangedInvokesShellOnlyOnce(int result)
    {
        int calls = 0;
        var outcome = RecycleBinOperations.Empty(Confirmed, () => Confirmed, () => { calls++; return result; }, default);
        Assert.AreEqual(1, calls);
        Assert.AreEqual(result == 0 ? FileOperationJournalState.Succeeded : FileOperationJournalState.Failed, outcome.State);
        if (result < 0) Assert.AreEqual("HRESULT_0x80004005", outcome.ErrorCode);
    }

    [STATestMethod]
    [DataRow(false, "removed")]
    [DataRow(true, "removed")]
    [DataRow(false, "still-there")]
    [DataRow(false, "replaced")]
    [DataRow(false, "stale")]
    public void Recycle_ChecksIdentityAndResultUsingOnlyFixtureFiles(bool directory, string scenario)
    {
        using var fixture = new Fixture();
        string source = directory ? fixture.Folder : fixture.Source;
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(source, out var id));
        int calls = 0;
        var result = RecycleBinOperations.Recycle(source, scenario == "stale" ? "other" : id,
            (path, isDirectory) =>
            {
                calls++;
                Assert.AreEqual(source, path);
                Assert.AreEqual(directory, isDirectory);
                if (scenario == "still-there") return;
                if (directory) Directory.Move(path, path + ".moved");
                else File.Move(path, path + ".moved");
                if (scenario == "replaced") File.WriteAllText(path, "new");
            }, default);

        Assert.AreEqual(scenario == "stale" ? 0 : 1, calls);
        Assert.AreEqual(scenario switch
        {
            "removed" => FileOperationJournalState.Succeeded,
            "still-there" => FileOperationJournalState.Canceled,
            "replaced" => FileOperationJournalState.Uncertain,
            _ => FileOperationJournalState.Failed
        }, result.State);
        if (scenario == "replaced") Assert.AreEqual("new", File.ReadAllText(source));
    }

    [STATestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void Recycle_ShellErrorAfterSourceDisappearsRequiresReview(bool cancel)
    {
        using var fixture = new Fixture();
        Assert.IsTrue(FileOperationIdentityGuard.TryCapture(fixture.Source, out var id));
        var outcome = RecycleBinOperations.Recycle(fixture.Source, id, (path, _) =>
        {
            File.Move(path, path + ".moved");
            if (cancel) throw new OperationCanceledException();
            throw new IOException("模拟系统失败");
        }, default);
        Assert.AreEqual(FileOperationJournalState.Uncertain, outcome.State);
        StringAssert.Contains(outcome.ErrorMessage!, "核对");
    }

    [TestMethod]
    public void Batch_OnlySuccessfulItemsAffectLayoutAndMissingResultsAreExplicit()
    {
        var batch = RecycleBatchCompletion.Summarize([
            Result("a", FileOperationJournalState.Succeeded, saved: false),
            Result("b", FileOperationJournalState.Failed, saved: false),
            Result("c", FileOperationJournalState.Queued, executed: false, saved: false),
            Result("d", FileOperationJournalState.Canceled),
            Result("e", FileOperationJournalState.Uncertain)]);
        Assert.AreEqual("a", batch.Succeeded.Single().DisplayName);
        StringAssert.Contains(batch.Status, "成功 1，失败 1，取消 1，未执行 1，待核对 1");
        StringAssert.Contains(batch.Status, "2 项结果未写入账本");
        Assert.IsNotNull(batch.Details);
        StringAssert.Contains(batch.Details, "a：");
        StringAssert.Contains(batch.Details, "c：");
        StringAssert.Contains(batch.Details, "e：");
    }

    [TestMethod]
    public void Batch_OrdinarySuccessAndCancellationDoNotWarn()
    {
        var success = RecycleBatchCompletion.Summarize([Result("a", FileOperationJournalState.Succeeded)]);
        Assert.IsNull(success.Details);
        StringAssert.Contains(success.Status, "已将“a”移到回收站");
        var canceled = RecycleBatchCompletion.Summarize([Result("b", FileOperationJournalState.Canceled)]);
        Assert.IsNull(canceled.Details);
        Assert.IsEmpty(canceled.Succeeded);
        StringAssert.Contains(canceled.Status, "取消 1");
    }

    [TestMethod]
    public void Batch_ManyFailuresLimitDetailsWithoutChangingCounts()
    {
        var batch = RecycleBatchCompletion.Summarize(Enumerable.Range(1, 10)
            .Select(i => Result($"file{i}", FileOperationJournalState.Failed)).ToArray());
        Assert.IsEmpty(batch.Succeeded);
        StringAssert.Contains(batch.Status, "失败 10");
        Assert.IsNotNull(batch.Details);
        StringAssert.Contains(batch.Details, "另有 4 项");
        Assert.IsFalse(batch.Details.Contains("file7", StringComparison.Ordinal));
    }

    private static FileOperationDispatchResult Result(
        string name, FileOperationJournalState state, bool executed = true, bool saved = true) =>
        new(executed, saved, new FileOperationJournalEntry
        {
            DisplayName = name, Kind = FileOperationJournalKind.MoveToRecycleBin, State = state
        }, null);
}
