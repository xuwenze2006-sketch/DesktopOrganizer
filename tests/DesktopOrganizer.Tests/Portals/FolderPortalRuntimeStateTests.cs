namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalRuntimeStateTests
{
    [TestMethod]
    public void ReadFailure_KeepsLastVisitAndRetryOnlySavesWhenDirectoryChanges()
    {
        var owner = CreatePortal();
        var state = new FolderPortalRuntimeState(owner);
        Assert.AreEqual("", state.BeginRead(" ", null));
        Assert.IsFalse(state.ApplyRead(Page("") with { Success = false }, null));
        Assert.IsFalse(state.IsStale);
        Assert.IsNull(state.LastSuccessfulResult);
        Assert.IsFalse(string.IsNullOrWhiteSpace(state.ErrorMessage));

        var first = Page("A");
        Assert.AreEqual("A", state.BeginRead("A", null));
        Assert.IsNull(state.ErrorMessage);
        Assert.IsTrue(state.ApplyRead(first, null));
        state.BeginRead("B", @"C:\Root\B\file.txt");
        Assert.IsFalse(state.ApplyRead(Page("B") with { Success = false, ErrorMessage = "denied" }, null));
        Assert.AreEqual("denied", state.ErrorMessage);
        Assert.IsTrue(state.IsStale);
        Assert.AreSame(first, state.LastSuccessfulResult);
        Assert.AreEqual("A", owner.CurrentRelativePath);
        Assert.IsNull(state.PendingSelectionPath);
        Assert.IsNull(state.NavigationHistory.GetTarget(-1));

        state.BeginRead("A", null);
        Assert.IsTrue(state.IsStale, "重试成功前不能解锁旧内容。");
        Assert.IsFalse(state.ApplyRead(Page("A"), null));
        Assert.IsFalse(state.IsStale);
        Assert.IsNull(state.ErrorMessage);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CollapsedHistory_FailedBackDoesNotConsumeRecordedSelection(bool replaced)
    {
        var state = new FolderPortalRuntimeState(CreatePortal());
        var first = Page("A");
        state.BeginRead("A", null);
        state.ApplyRead(first, null);
        state.RememberCollapsedSelection(first.Entries.Single().FullPath);
        state.BeginRead("B", null);
        state.ApplyRead(Page("B"), null);
        var back = state.NavigationHistory.GetTarget(-1);
        Assert.IsNotNull(back);
        state.BeginRead("A", null);
        state.ApplyRead(Page("A") with { Success = false }, back);
        Assert.AreSame(back, state.NavigationHistory.GetTarget(-1));
        Assert.IsNull(state.PendingSelectionPath);

        state.BeginRead("A", null);
        Assert.IsTrue(state.ApplyRead(Page("A", replaced ? "new" : "original"), back));
        Assert.AreEqual(replaced ? null : first.Entries.Single().FullPath, state.PendingSelectionPath);
        Assert.AreEqual("B", state.NavigationHistory.GetTarget(1)?.RelativePath);
    }

    [TestMethod]
    public void NewRequest_CancelsCommandAndPreservesPreferredSelectionOnlyForItsTarget()
    {
        var owner = CreatePortal();
        var state = new FolderPortalRuntimeState(owner);
        Assert.IsTrue(state.Matches(owner));
        Assert.IsFalse(state.Matches(FolderPortalLayoutPolicy.Clone(owner)));

        using var command = new CancellationTokenSource();
        state.PendingCommand = command;
        const string preferred = @"C:\Root\ Child\file.txt";
        Assert.AreEqual(" Child", state.BeginRead(" Child", preferred));
        Assert.IsTrue(command.IsCancellationRequested);
        Assert.IsNull(state.PendingCommand);
        state.BeginRead(" CHILD", null);
        state.RememberCollapsedSelection(@"C:\Root\another.txt");
        Assert.AreEqual(preferred, state.PendingSelectionPath);
        state.BeginRead("Child", null);
        Assert.IsNull(state.PendingSelectionPath);

        owner.RootIdentity = "replacement";
        Assert.IsFalse(state.Matches(owner));
    }

    private static FolderPortalInfo CreatePortal() =>
        new() { RootPath = @"C:\Root", RootIdentity = "root", IsCollapsed = true };

    private static PortalReadResult Page(string relative, string identity = "original") =>
        new(true, @"C:\Root", $@"C:\Root\{relative}", relative,
            [new PortalDirectoryEntry("file.txt", $@"C:\Root\{relative}\file.txt", false, false,
                DateTime.UnixEpoch, identity)], false, null);
}
