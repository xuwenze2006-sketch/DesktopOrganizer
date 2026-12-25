namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FolderPortalRefreshCoordinatorTests
{
    [TestMethod]
    [DataRow("instance")]
    [DataRow("root")]
    [DataRow("remove")]
    [DataRow("workspace")]
    public void ReplacedSession_CancelsCommandsAndRejectsLateRead(string change)
    {
        using var watchers = new FolderPortalWatcherCoordinator((_, _) => { });
        var refresh = new FolderPortalRefreshCoordinator(watchers);
        var original = Portal();
        var old = refresh.PrepareRead(original);
        using var command = new CancellationTokenSource();
        old.PendingCommand = command;
        var replacement = original;
        switch (change)
        {
            case "instance": replacement = FolderPortalLayoutPolicy.Clone(original); break;
            case "root": original.RootIdentity = "new"; break;
            case "remove": refresh.Remove(original.Id); break;
            case "workspace": refresh.Clear(); break;
        }

        var current = refresh.PrepareRead(replacement);
        Assert.IsTrue(command.IsCancellationRequested);
        Assert.AreNotSame(old, current);
        Assert.IsNull(refresh.ApplyRead(original, old, null, Page("old"), true, false));
        Assert.IsNull(current.LastSuccessfulResult);
        Assert.AreEqual("", replacement.CurrentRelativePath);
        Assert.AreSame(current, refresh.Find(replacement));
    }

    [TestMethod]
    public void DetachingCard_PreservesHistoryAndCancelsOnlyItsOwnCommand()
    {
        using var watchers = new FolderPortalWatcherCoordinator((_, _) => { });
        var refresh = new FolderPortalRefreshCoordinator(watchers);
        var first = Portal();
        var second = Portal();
        var state = refresh.PrepareRead(first);
        var other = refresh.PrepareRead(second);
        refresh.ApplyRead(first, state, null, Page("A"), false, false);
        refresh.ApplyRead(first, state, null, Page("B"), false, false);
        using var command = new CancellationTokenSource();
        using var otherCommand = new CancellationTokenSource();
        state.PendingCommand = command;
        other.PendingCommand = otherCommand;

        refresh.DetachView(first.Id);

        Assert.IsTrue(command.IsCancellationRequested);
        Assert.AreSame(state, refresh.PrepareRead(first));
        Assert.AreEqual("A", state.NavigationHistory.GetTarget(-1)?.RelativePath);
        refresh.Remove(first.Id);
        Assert.IsNull(refresh.Find(first));
        Assert.AreSame(other, refresh.Find(second));
        Assert.IsFalse(otherCommand.IsCancellationRequested);
        refresh.Clear();
        Assert.IsTrue(otherCommand.IsCancellationRequested);
        Assert.IsNull(refresh.Find(second));
    }

    [TestMethod]
    public void SafeMode_SavesNavigationWithoutReplayingDeferredRefreshAndKeepsFailedPageStale()
    {
        using var watchers = new FolderPortalWatcherCoordinator((_, _) => { });
        var refresh = new FolderPortalRefreshCoordinator(watchers);
        var portal = Portal();
        var state = refresh.PrepareRead(portal);
        var accepted = Page("A");
        var navigation = refresh.ApplyRead(portal, state, null, accepted, refreshPending: true, allowWatching: false);
        Assert.AreEqual(new FolderPortalRefreshCoordinator.Completion(true, false), navigation);
        Assert.IsFalse(watchers.IsBound(portal.Id));

        var failure = refresh.ApplyRead(portal, state, null, Page("B") with { Success = false },
            refreshPending: true, allowWatching: true);
        Assert.AreEqual(new FolderPortalRefreshCoordinator.Completion(false, false), failure);
        Assert.AreSame(accepted, state.LastSuccessfulResult);
        Assert.IsTrue(state.IsStale);
        Assert.AreEqual("A", portal.CurrentRelativePath);
    }

    private static FolderPortalInfo Portal() => new() { RootPath = @"C:\Root", RootIdentity = "original" };
    private static PortalReadResult Page(string folder) =>
        new(true, @"C:\Root", $@"C:\Root\{folder}", folder, [], false, null);
}
