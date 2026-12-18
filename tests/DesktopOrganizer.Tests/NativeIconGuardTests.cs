using System.Collections.Concurrent;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class NativeIconGuardTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    [STATestMethod]
    public void DelayedExplorerRead_AllowsDispatcherInputAndCoalescesRepeatedTicks()
    {
        using var shell = new HeldShell { BlockBeforeChange = true };
        int uiThread = Environment.CurrentManagedThreadId;
        Task firstTick = shell.Guard.EnsureHiddenAsync();
        try
        {
            Assert.IsTrue(shell.Entered.Wait(Timeout));
            Task[] ticks = Enumerable.Range(0, 6).Select(_ => shell.Guard.EnsureHiddenAsync()).ToArray();
            Assert.AreNotEqual(uiThread, shell.QueryThread);
            Assert.AreEqual(ApartmentState.STA, shell.QueryApartment);

            bool inputHandledBeforeReadFinished = false;
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                inputHandledBeforeReadFinished = !firstTick.IsCompleted && !shell.Release.IsSet;
                frame.Continue = false;
            }));
            Dispatcher.PushFrame(frame);
            Assert.IsTrue(inputHandledBeforeReadFinished);
            shell.Release.Set();
            Assert.IsTrue(Task.WhenAll(ticks.Append(firstTick)).Wait(Timeout));
            CollectionAssert.AreEqual(new[] { "read", "marker", "hide" }, shell.Operations.ToArray());
        }
        finally
        {
            shell.Release.Set();
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PauseOrStopWhileReading_RevokesPermissionBeforeAnyWrite(bool stop)
    {
        using var shell = new HeldShell { BlockBeforeChange = true };
        Task tick = shell.Guard.EnsureHiddenAsync();
        Assert.IsTrue(shell.Entered.Wait(Timeout));
        Task superseded = stop ? shell.Guard.StopAsync() : shell.Guard.RestoreAsync();
        shell.Release.Set();
        Assert.IsTrue(Task.WhenAll(tick, superseded).Wait(Timeout));
        CollectionAssert.AreEqual(new[] { "read" }, shell.Operations.ToArray());
        Assert.IsTrue(shell.Guard.EnsureHiddenAsync().Wait(Timeout));
        Assert.AreEqual(!stop, shell.Hidden, "继续整理可再次隐藏；退出后应拒绝新的巡检。");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void PauseOrStopAfterWriteStarted_RestoresLateHideBeforeClearingMarker(bool stop)
    {
        using var shell = new HeldShell { BlockAfterPermission = true };
        Task hiding = shell.Guard.EnsureHiddenAsync();
        Assert.IsTrue(shell.Entered.Wait(Timeout));
        Task restore = stop ? shell.Guard.StopAsync() : shell.Guard.RestoreAsync();
        shell.Release.Set();
        Assert.IsTrue(Task.WhenAll(hiding, restore).Wait(Timeout));
        CollectionAssert.AreEqual(new[] { "read", "marker", "hide", "restore", "clear" },
            shell.Operations.ToArray());
        Assert.IsFalse(shell.Hidden);
    }

    [TestMethod]
    public void OriginallyHiddenIcons_SurvivePauseAndShutdown()
    {
        using var shell = new HeldShell { Hidden = true };
        Assert.IsTrue(shell.Guard.EnsureHiddenAsync().Wait(Timeout));
        Assert.IsTrue(shell.Guard.RestoreAsync().Wait(Timeout));
        Assert.IsTrue(shell.Guard.StopAsync().Wait(Timeout));
        Assert.IsTrue(shell.Hidden);
        CollectionAssert.AreEqual(new[] { "read" }, shell.Operations.ToArray());
    }

    [TestMethod]
    public void RestoreFailure_KeepsRecoveryMarkerUntilSuccessfulRestore()
    {
        using var shell = new HeldShell();
        Assert.IsTrue(shell.Guard.EnsureHiddenAsync().Wait(Timeout));
        shell.RestoreSucceeds = false;
        Assert.IsTrue(shell.Guard.RestoreAsync().Wait(Timeout));
        Assert.IsTrue(shell.Hidden);
        Assert.IsTrue(shell.MarkerExists);
        shell.RestoreSucceeds = true;
        Assert.IsTrue(shell.Guard.StopAsync().Wait(Timeout));
        Assert.IsFalse(shell.Hidden);
        Assert.IsFalse(shell.MarkerExists);
    }

    [TestMethod]
    public void RecoveryFromPreviousSession_RestoresWithoutNewHide()
    {
        using var shell = new HeldShell { Hidden = true };
        Assert.IsTrue(shell.Guard.RestoreAsync(recoverPreviousSession: true).Wait(Timeout));
        Assert.IsFalse(shell.Hidden);
        CollectionAssert.AreEqual(new[] { "restore", "clear" }, shell.Operations.ToArray());
    }

    [TestMethod]
    public void HideCommittedButReplyLost_KeepsMarkerAndRestoresAtShutdown()
    {
        using var shell = new HeldShell { LoseHideReply = true };
        Assert.IsTrue(shell.Guard.EnsureHiddenAsync().Wait(Timeout));
        Assert.IsTrue(shell.MarkerExists);
        Assert.IsTrue(shell.Hidden);
        Assert.IsTrue(shell.Guard.StopAsync().Wait(Timeout));
        Assert.IsFalse(shell.Hidden);
        Assert.IsFalse(shell.MarkerExists);
        CollectionAssert.AreEqual(new[] { "read", "marker", "hide", "restore", "clear" },
            shell.Operations.ToArray());
    }

    [TestMethod]
    public void FirstHideDeclined_ReleasesMarkerAndLeavesLaterUserChoiceAlone()
    {
        using var shell = new HeldShell { DeclineHide = true };
        Assert.IsTrue(shell.Guard.EnsureHiddenAsync().Wait(Timeout));
        Assert.IsFalse(shell.MarkerExists);
        Assert.IsFalse(shell.Hidden);
        shell.Hidden = true; // 用户随后自行隐藏图标。
        Assert.IsTrue(shell.Guard.StopAsync().Wait(Timeout));
        Assert.IsTrue(shell.Hidden);
        CollectionAssert.AreEqual(new[] { "read", "marker", "decline", "clear" },
            shell.Operations.ToArray());
    }

    private sealed class HeldShell : IDisposable
    {
        internal ManualResetEventSlim Entered { get; } = new();
        internal ManualResetEventSlim Release { get; } = new();
        internal ConcurrentQueue<string> Operations { get; } = new();
        internal NativeIconGuard Guard { get; }
        internal bool BlockBeforeChange { get; init; }
        internal bool BlockAfterPermission { get; init; }
        internal bool DeclineHide { get; init; }
        internal bool LoseHideReply { get; init; }
        internal bool RestoreSucceeds { get; set; } = true;
        internal bool Hidden { get; set; }
        internal bool MarkerExists { get; private set; }
        internal int QueryThread { get; private set; }
        internal ApartmentState QueryApartment { get; private set; }
        private readonly ConcurrentQueue<Exception> _errors = new();

        internal HeldShell() => Guard = new NativeIconGuard(
            Hide, Restore, () => SetMarker(true), () => SetMarker(false), _errors.Enqueue);

        private bool Hide(Func<bool> beforeChange)
        {
            QueryThread = Environment.CurrentManagedThreadId;
            QueryApartment = Thread.CurrentThread.GetApartmentState();
            Operations.Enqueue("read");
            if (BlockBeforeChange) WaitForRelease();
            if (Hidden || !beforeChange()) return false;
            if (BlockAfterPermission) WaitForRelease();
            if (DeclineHide)
            {
                Operations.Enqueue("decline");
                return false;
            }
            Operations.Enqueue("hide");
            Hidden = true;
            if (LoseHideReply) throw new InvalidOperationException("Explorer 已执行隐藏，但未返回结果。");
            return true;
        }

        private bool Restore()
        {
            Operations.Enqueue("restore");
            if (RestoreSucceeds) Hidden = false;
            return RestoreSucceeds;
        }

        private void SetMarker(bool exists)
        {
            Operations.Enqueue(exists ? "marker" : "clear");
            MarkerExists = exists;
        }

        private void WaitForRelease()
        {
            Entered.Set();
            if (!Release.Wait(Timeout)) throw new TimeoutException("模拟 Explorer 操作未被释放。");
        }

        public void Dispose()
        {
            Release.Set();
            Assert.IsTrue(Guard.StopAsync().Wait(Timeout));
            Entered.Dispose();
            Release.Dispose();
            Assert.IsFalse(_errors.Any(error => error is TimeoutException), "巡检调用不能在 UI 线程等待资源管理器。");
        }
    }
}
