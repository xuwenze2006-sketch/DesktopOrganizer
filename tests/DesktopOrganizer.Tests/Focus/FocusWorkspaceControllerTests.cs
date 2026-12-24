using System.IO;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusWorkspaceControllerTests
{
    [TestMethod]
    public async Task Tasks_AreNormalizedPersistedAndConcurrentEditsDoNotLoseItems()
    {
        var store = new MemoryFocusWorkspaceStore();
        var controller = New(store, out _);
        await controller.InitializeAsync();
        Assert.IsFalse(await controller.AddTaskAsync("   "));
        Assert.IsFalse(await controller.AddTaskAsync(new string('a', 121)));
        var additions = Enumerable.Range(0, 12).Select(index => controller.AddTaskAsync($"  任务{index}  "));
        Assert.IsTrue((await Task.WhenAll(additions)).All(value => value));
        Assert.AreEqual(12, controller.State.Tasks.Length);
        Assert.AreEqual(12L, store.Load().State.Revision);
        var task = controller.State.Tasks[0];
        Assert.AreEqual("任务0", task.Title);
        Assert.IsTrue(await controller.SelectTaskAsync(task.Id));
        Assert.AreEqual(FocusCountdownState.Idle, controller.Countdown.State);
        Assert.IsTrue(await controller.SetTaskCompletedAsync(task.Id, true));
        Assert.IsNull(controller.State.SelectedTaskId);
        Assert.IsTrue(await controller.SetTaskCompletedAsync(task.Id, false));
        Assert.IsTrue(await controller.RenameTaskAsync(task.Id, "改名"));
        Assert.IsTrue(await controller.DeleteTaskAsync(task.Id));
        Assert.AreEqual(11, store.Load().State.Tasks.Length);
    }

    [TestMethod]
    public async Task RunningAndPausedFocus_LockOnlyTheCurrentTaskAndItsSelection()
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out _);
        await controller.InitializeAsync();
        await controller.AddTaskAsync("当前");
        await controller.AddTaskAsync("其他");
        var current = controller.State.Tasks[0];
        var other = controller.State.Tasks[1];
        await controller.SelectTaskAsync(current.Id);
        Assert.IsTrue(controller.Start(25, false));
        controller.PauseOrResume();
        Assert.IsFalse(await controller.RenameTaskAsync(current.Id, "变更"));
        Assert.IsFalse(await controller.DeleteTaskAsync(current.Id));
        Assert.IsFalse(await controller.SetTaskCompletedAsync(current.Id, true));
        Assert.IsFalse(await controller.SelectTaskAsync(other.Id));
        Assert.IsTrue(await controller.RenameTaskAsync(other.Id, "可管理"));
        Assert.AreEqual("当前", controller.Active?.TaskTitle);
        controller.Reset();
        Assert.IsTrue(controller.Start(5, true));
        Assert.IsTrue(await controller.SelectTaskAsync(other.Id));
        Assert.IsNull(controller.Active);
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task PauseAndBreak_AreExcludedAndEarlyEndKeepsTaskSnapshot()
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out var clock);
        await controller.InitializeAsync();
        await controller.AddTaskAsync("阅读");
        await controller.SelectTaskAsync(controller.State.Tasks[0].Id);
        controller.Start(25, false);
        clock.Advance(TimeSpan.FromSeconds(15));
        controller.PauseOrResume();
        clock.Advance(TimeSpan.FromHours(2));
        controller.PauseOrResume();
        clock.Advance(TimeSpan.FromSeconds(20));
        controller.Reset();
        controller.Start(5, true);
        clock.Advance(TimeSpan.FromMinutes(5));
        controller.Refresh();
        await controller.FlushAsync();
        var history = await controller.ReadHistoryAsync();
        Assert.AreEqual(1, history.Total);
        Assert.AreEqual("阅读", history.Rows[0].TaskTitle);
        Assert.AreEqual(TimeSpan.FromSeconds(35).Ticks, history.Rows[0].FocusedTicks);
        Assert.AreEqual(FocusSessionOutcome.EarlyEnded, history.Rows[0].Outcome);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task CompletionWinsAtResetOrShutdown_AndIsRecordedOnce(bool shutdown)
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out var clock);
        await controller.InitializeAsync();
        controller.Start(1, false);
        clock.Advance(TimeSpan.FromMinutes(3));
        if (shutdown) controller.Shutdown(); else controller.Reset(true);
        controller.Refresh();
        controller.Shutdown();
        await controller.FlushAsync();
        var history = await controller.ReadHistoryAsync();
        Assert.AreEqual(1, history.Total);
        Assert.AreEqual(FocusSessionOutcome.Completed, history.Rows[0].Outcome);
        Assert.AreEqual(TimeSpan.FromMinutes(1).Ticks, history.Rows[0].FocusedTicks);
        Assert.AreEqual(1, controller.Countdown.CompletedFocusRounds);
    }

    [TestMethod]
    public async Task MidnightAndWallClockJump_KeepOriginalDateAndMonotonicEffort()
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out var clock);
        clock.UtcNow = new(2026, 10, 25, 15, 59, 45, TimeSpan.Zero);
        await controller.InitializeAsync();
        controller.Start(25, false);
        clock.Advance(TimeSpan.FromSeconds(30));
        clock.UtcNow = clock.UtcNow.AddDays(-1);
        controller.Reset();
        await controller.FlushAsync();
        var row = (await controller.ReadHistoryAsync()).Rows.Single();
        Assert.AreEqual(new DateOnly(2026, 10, 25), row.StartedLocalDate);
        Assert.AreEqual(TimeSpan.FromHours(8), row.StartedOffset);
        Assert.AreEqual(TimeSpan.FromSeconds(30).Ticks, row.FocusedTicks);
        Assert.IsTrue(row.EndedUtc >= row.StartedUtc);
    }

    [TestMethod]
    public async Task Recovery_UsesLastCheckpointAndNeverRunsOfflineTime()
    {
        var store = new MemoryFocusWorkspaceStore();
        var first = New(store, out var clock);
        await first.InitializeAsync();
        first.Start(25, false);
        clock.Advance(TimeSpan.FromSeconds(31));
        first.Refresh();
        await first.FlushAsync();
        var saved = store.Load().Checkpoint.Active!;
        var second = New(store, out var secondClock);
        secondClock.UtcNow = clock.UtcNow.AddDays(7);
        await second.InitializeAsync();
        await second.FlushAsync();
        var row = (await second.ReadHistoryAsync()).Rows.Single();
        Assert.AreEqual(FocusSessionOutcome.Interrupted, row.Outcome);
        Assert.AreEqual(saved.FocusedTicks, row.FocusedTicks);
        Assert.AreEqual(saved.UpdatedUtc, row.EndedUtc);
        Assert.IsNull(second.Active);
        Assert.AreEqual(FocusCountdownState.Idle, second.Countdown.State);
        await second.InitializeAsync();
        Assert.AreEqual(1, (await second.ReadHistoryAsync()).Total);
    }

    [TestMethod]
    public async Task HistoryWrittenButCheckpointCleanupFails_RestartPreservesCompletedOutcome()
    {
        var store = new FaultStore { FailCleanup = true };
        var first = New(store, out var clock);
        await first.InitializeAsync();
        first.Start(1, false);
        clock.Advance(TimeSpan.FromMinutes(1));
        first.Refresh();
        await first.FlushAsync();
        Assert.IsNotNull(first.Error);
        Assert.AreEqual(1, store.Inner.ReadHistory().Total);
        Assert.AreEqual(1, store.Inner.Load().Checkpoint.PendingRecords.Length);
        store.FailCleanup = false;
        var second = New(store, out _);
        await second.InitializeAsync();
        await second.FlushAsync();
        Assert.AreEqual(FocusSessionOutcome.Completed, (await second.ReadHistoryAsync()).Rows.Single().Outcome);
        Assert.AreEqual(0, store.Inner.Load().Checkpoint.PendingRecords.Length);
    }

    [TestMethod]
    public async Task FailedStateSave_DoesNotPublishAndCanRetryTheCommand()
    {
        var store = new FaultStore { FailState = true };
        var controller = New(store, out _);
        await controller.InitializeAsync();
        Assert.IsFalse(await controller.AddTaskAsync("草稿"));
        Assert.AreEqual(0, controller.State.Tasks.Length);
        Assert.AreEqual(0L, store.Inner.Load().State.Revision);
        Assert.IsNotNull(controller.Error);
        store.FailState = false;
        Assert.IsTrue(await controller.AddTaskAsync("草稿"));
        Assert.AreEqual(1L, store.Inner.Load().State.Revision);
    }

    [TestMethod]
    public async Task HistoryFailure_RetryPersistsExactlyOnePendingRound()
    {
        var store = new FaultStore { FailHistory = true };
        var controller = New(store, out var clock);
        await controller.InitializeAsync();
        controller.Start(25, false);
        clock.Advance(TimeSpan.FromSeconds(10));
        controller.Shutdown();
        await controller.FlushAsync();
        Assert.AreEqual(1, store.Inner.Load().Checkpoint.PendingRecords.Length);
        Assert.IsNotNull(controller.Error);
        store.FailHistory = false;
        await controller.RetryAsync();
        await controller.FlushAsync();
        Assert.AreEqual(FocusSessionOutcome.Interrupted, store.Inner.ReadHistory().Rows.Single().Outcome);
        Assert.AreEqual(0, store.Inner.Load().Checkpoint.PendingRecords.Length);
    }

    [TestMethod]
    public async Task ProtectedStore_AllowsFreeTimerButNeverWrites()
    {
        var store = new FaultStore { Protected = true };
        var controller = New(store, out var clock);
        await controller.InitializeAsync();
        Assert.IsTrue(controller.IsWriteProtected);
        Assert.IsFalse(await controller.AddTaskAsync("不能覆盖"));
        Assert.IsTrue(controller.Start(1, false));
        clock.Advance(TimeSpan.FromMinutes(1));
        controller.Refresh();
        controller.Shutdown();
        await controller.FlushAsync();
        Assert.AreEqual(0, store.Writes);
        Assert.IsNotNull(controller.Error);
    }

    [TestMethod]
    public async Task Presets_ValidateProtectBuiltInsAndNeverStartTimer()
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out _);
        await controller.InitializeAsync();
        var builtIn = controller.State.Presets[0];
        Assert.IsFalse(await controller.SavePresetAsync(builtIn with { Name = "覆盖" }));
        Assert.IsFalse(await controller.DeletePresetAsync(builtIn.Id));
        Assert.IsFalse(await controller.SavePreferencesAsync(0, 5, FocusSoundKind.System, FocusSoundKind.System));
        Assert.IsFalse(await controller.SavePreferencesAsync(25, 5, (FocusSoundKind)999, FocusSoundKind.System));
        var custom = new FocusPreset("custom", "  深读  ", 50, 10, FocusSoundKind.WoodTap, FocusSoundKind.System);
        Assert.IsTrue(await controller.SavePresetAsync(custom));
        Assert.AreEqual("深读", controller.State.Presets.Last().Name);
        Assert.IsTrue(await controller.ApplyPresetAsync("custom"));
        Assert.AreEqual(50, controller.State.FocusMinutes);
        Assert.AreEqual(FocusCountdownState.Idle, controller.Countdown.State);
        controller.Start(50, false);
        Assert.IsFalse(await controller.ApplyPresetAsync(builtIn.Id));
        Assert.IsTrue(await controller.SavePreferencesAsync(20, 3, FocusSoundKind.System, FocusSoundKind.ClearBell));
        Assert.AreEqual(TimeSpan.FromMinutes(50), controller.Countdown.Duration);
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task PresetApplied_FiresAfterSuccessfulSaveIncludingRepeatedIdAndNeverOnFailure()
    {
        var store = new FaultStore();
        var controller = New(store, out _);
        await controller.InitializeAsync();
        var applications = new List<FocusPreset>();
        controller.PresetApplied += preset =>
        {
            Assert.AreEqual(preset.FocusMinutes, controller.State.FocusMinutes);
            Assert.AreEqual(controller.State.Revision, store.Inner.Load().State.Revision);
            applications.Add(preset);
        };
        store.FailState = true;
        Assert.IsFalse(await controller.ApplyPresetAsync("builtin-45-5"));
        Assert.AreEqual(0, applications.Count);
        Assert.AreEqual(0L, controller.LastAppliedPresetIntent, "失败保存不能登记成功应用意图。");
        store.FailState = false;
        Assert.IsTrue(await controller.ApplyPresetAsync("builtin-45-5"));
        Assert.IsTrue(await controller.ApplyPresetAsync("builtin-45-5"));
        Assert.AreEqual(2, applications.Count);
        long appliedIntent = controller.LastAppliedPresetIntent;
        Assert.IsTrue(appliedIntent > 0);
        Assert.IsTrue(applications.All(preset => preset.Id == "builtin-45-5" && preset.FocusMinutes == 45));
        controller.Start(45, false);
        Assert.IsFalse(await controller.ApplyPresetAsync("builtin-45-5"));
        Assert.AreEqual(2, applications.Count);
        Assert.AreEqual(appliedIntent, controller.LastAppliedPresetIntent);
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task BlockedDisk_DoesNotBlockRefreshOrShutdown()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new FaultStore { CheckpointEntered = entered, CheckpointRelease = release };
        var controller = New(store, out var clock);
        await controller.InitializeAsync();
        controller.Start(1, false);
        Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
        clock.Advance(TimeSpan.FromSeconds(10));
        controller.Refresh();
        controller.Shutdown();
        Assert.IsNull(controller.Active);
        Assert.IsFalse(controller.FlushAsync().IsCompleted);
        release.Set();
        await controller.FlushAsync();
        Assert.AreEqual(TimeSpan.FromSeconds(10).Ticks, store.Inner.ReadHistory().Rows.Single().FocusedTicks);
    }

    [TestMethod]
    public async Task CheckpointInterval_UsesMonotonicTimeAndUpdatesOnPause()
    {
        var store = new MemoryFocusWorkspaceStore();
        var controller = New(store, out var clock);
        await controller.InitializeAsync();
        controller.Start(25, false);
        await controller.FlushAsync();
        long initialRevision = store.Load().Checkpoint.Revision;
        clock.UtcNow = clock.UtcNow.AddDays(10);
        clock.Advance(TimeSpan.FromSeconds(29));
        controller.Refresh();
        await controller.FlushAsync();
        Assert.AreEqual(initialRevision, store.Load().Checkpoint.Revision);
        clock.Advance(TimeSpan.FromSeconds(1));
        controller.Refresh();
        await controller.FlushAsync();
        Assert.AreEqual(initialRevision + 1, store.Load().Checkpoint.Revision);
        Assert.AreEqual(TimeSpan.FromSeconds(30).Ticks, store.Load().Checkpoint.Active!.FocusedTicks);
        controller.PauseOrResume();
        await controller.FlushAsync();
        Assert.AreEqual(initialRevision + 2, store.Load().Checkpoint.Revision);
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task ExplicitContext_MarshalsBackgroundSaveNotifications()
    {
        var context = new CollectingContext();
        var clock = new ManualFocusTimeProvider();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new FaultStore { CheckpointEntered = entered, CheckpointRelease = release };
        var controller = new FocusWorkspaceController(new(clock), store, clock, context);
        int delivered = 0;
        controller.Changed += () => delivered++;
        await controller.InitializeAsync();
        Assert.AreEqual(0, delivered);
        Assert.IsTrue(context.Drain() > 0);
        Assert.IsTrue(delivered > 0);
        controller.Start(1, false);
        Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
        context.Drain();
        int beforeSave = delivered;
        release.Set();
        await controller.FlushAsync();
        Assert.AreEqual(beforeSave, delivered, "后台写入不能直接调用WPF订阅者。");
        Assert.IsTrue(context.Drain() > 0);
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task MemoryInitialization_IsSynchronousAndSafeForReentrantSubscribers()
    {
        var controller = New(new MemoryFocusWorkspaceStore(), out _);
        Task? query = null;
        controller.Changed += () => query ??= controller.ReadHistoryAsync();
        Assert.IsTrue(controller.InitializeAsync().IsCompleted);
        Assert.IsTrue(controller.IsInitialized);
        Assert.IsNotNull(query);
        await query;
        Assert.IsTrue(controller.Start(1, false));
        controller.Shutdown();
        await controller.FlushAsync();
    }

    [TestMethod]
    public async Task FirstFreeFocus_WithRealFileStore_PersistsStateBeforeCheckpointAndRestartsWritable()
    {
        string parent = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "DesktopOrganizer-focus-controller-tests"));
        string directory = Path.GetFullPath(Path.Combine(parent, Guid.NewGuid().ToString("N")));
        try
        {
            var first = New(new FocusWorkspaceStore(directory), out var clock);
            await first.InitializeAsync();
            Assert.IsTrue(File.Exists(Path.Combine(directory, "state.json")));
            Assert.IsTrue(first.Start(25, false));
            clock.Advance(TimeSpan.FromSeconds(15));
            first.Shutdown();
            await first.FlushAsync();
            var second = New(new FocusWorkspaceStore(directory), out _);
            await second.InitializeAsync();
            await second.FlushAsync();
            Assert.IsFalse(second.IsWriteProtected);
            Assert.IsNull(second.Error);
            Assert.AreEqual(FocusSessionOutcome.Interrupted, (await second.ReadHistoryAsync()).Rows.Single().Outcome);
            Assert.IsTrue(await second.AddTaskAsync("重启后可写"));
        }
        finally
        {
            // Only remove this test's fresh GUID directory under the named temp root.
            Assert.AreEqual(parent, Path.GetDirectoryName(directory));
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [TestMethod]
    public async Task SuccessfulHistoryRead_ClearsOnlyHistoryErrorAndNotifiesOnlyOnRecovery()
    {
        var store = new FaultStore { FailRead = true };
        var controller = New(store, out _);
        await controller.InitializeAsync();
        await Assert.ThrowsExactlyAsync<IOException>(() => controller.ReadHistoryAsync());
        StringAssert.Contains(controller.Error!, "历史读取失败");
        store.FailRead = false;
        int changes = 0;
        controller.Changed += () => Interlocked.Increment(ref changes);
        Assert.AreEqual(0, (await controller.ReadHistoryAsync()).Total);
        Assert.IsNull(controller.Error);
        Assert.AreEqual(1, changes);
        await controller.ReadHistoryAsync();
        Assert.AreEqual(1, changes, "没有错误变化的成功读取不应再触发刷新。");
        Assert.IsFalse(await controller.AddTaskAsync(" "));
        string? commandError = controller.Error;
        await controller.ReadHistoryAsync();
        Assert.AreEqual(commandError, controller.Error, "历史成功不能清除任务命令失败。");
    }

    [TestMethod]
    public async Task SuccessfulHistoryRead_DoesNotHidePendingCheckpointFailure()
    {
        var store = new FaultStore { FailHistory = true, FailRead = true };
        var controller = New(store, out var clock);
        await controller.InitializeAsync();
        controller.Start(1, false);
        clock.Advance(TimeSpan.FromMinutes(1));
        controller.Refresh();
        await controller.FlushAsync();
        await Assert.ThrowsExactlyAsync<IOException>(() => controller.ReadHistoryAsync());
        store.FailRead = false;
        await controller.ReadHistoryAsync();
        StringAssert.Contains(controller.Error!, "尚未保存");
        store.FailHistory = false;
        await controller.RetryAsync();
        Assert.IsNull(controller.Error);
        Assert.AreEqual(1, (await controller.ReadHistoryAsync()).Total);
    }

    [TestMethod]
    public async Task ShutdownFinalPreferences_MergeLastDurableStateWithoutPumpingBlockedUiContinuation()
    {
        var context = new CollectingContext();
        var store = new FaultStore();
        var clock = new ManualFocusTimeProvider();
        var controller = new FocusWorkspaceController(new(clock), store, clock, context);
        await controller.InitializeAsync();
        await controller.AddTaskAsync("保留已保存任务");
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        store.StateEntered = entered;
        store.StateRelease = release;
        using var allowUiPump = new ManualResetEventSlim();
        var started = new TaskCompletionSource<Task<bool>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resumed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var owner = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(context);
            try
            {
                var command = controller.SavePreferencesAsync(30, 6, FocusSoundKind.WoodTap, FocusSoundKind.System);
                started.TrySetResult(command);
                if (!allowUiPump.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("测试拥有者线程未获准恢复。");
                if (!context.PumpUntil(command, TimeSpan.FromSeconds(5))) throw new TimeoutException("拥有者线程未完成保存续作。");
                resumed.TrySetResult(command.GetAwaiter().GetResult());
            }
            catch (Exception exception)
            {
                started.TrySetException(exception);
                resumed.TrySetException(exception);
            }
            finally { SynchronizationContext.SetSynchronizationContext(null); }
        }) { IsBackground = true };
        owner.Start();
        Task<bool> saving = await started.Task;
        Task<bool> lateEdit = controller.AddTaskAsync("已等待编辑锁的命令也必须拒绝");
        Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
        controller.Shutdown((55, 12, FocusSoundKind.Arpeggio, FocusSoundKind.ClearBell));
        release.Set();
        await controller.FlushAsync();
        Assert.IsFalse(saving.IsCompleted, "Flush完成不应需要UI保存continuation运行。");
        var saved = store.Inner.Load().State;
        Assert.AreEqual(55, saved.FocusMinutes);
        Assert.AreEqual(12, saved.RestMinutes);
        Assert.AreEqual(FocusSoundKind.Arpeggio, saved.FocusSound);
        Assert.AreEqual(FocusSoundKind.ClearBell, saved.RestSound);
        Assert.AreEqual("保留已保存任务", saved.Tasks.Single().Title);
        Assert.AreEqual(3L, saved.Revision);
        // Resume the same dedicated owner that initiated the command. Pumping on an
        // arbitrary MSTest continuation thread is not equivalent to a UI message loop.
        allowUiPump.Set();
        Assert.IsTrue(await resumed.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsTrue(await saving);
        Assert.IsFalse(await lateEdit);
        Assert.IsFalse(await controller.AddTaskAsync("关闭后拒绝"));
        Assert.AreEqual(55, store.Inner.Load().State.FocusMinutes);
    }

    [TestMethod]
    public async Task ShutdownUnchangedPreferences_DoesNotWriteOrClearSelectedPreset()
    {
        var store = new MemoryFocusWorkspaceStore();
        var controller = New(store, out _);
        await controller.InitializeAsync();
        controller.Shutdown((25, 5, FocusSoundKind.SoftChime, FocusSoundKind.ClearBell));
        await controller.FlushAsync();
        Assert.AreEqual(0L, store.Load().State.Revision);
        Assert.AreEqual("builtin-25-5", store.Load().State.SelectedPresetId);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task ShutdownPreferencesIntent_RespectsEditsBeforeOrAfterSlowPresetApplication(bool editedAfterApply)
    {
        var store = new FaultStore();
        var controller = New(store, out _);
        await controller.InitializeAsync();
        await controller.SavePresetAsync(new("slow", "45 / 10", 45, 10, FocusSoundKind.WoodTap, FocusSoundKind.ClearBell));
        long draftIntent = controller.RegisterPreferencesEdit();
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        store.StateEntered = entered;
        store.StateRelease = release;
        Task<bool> applying = controller.ApplyPresetAsync("slow");
        Assert.IsTrue(entered.Wait(TimeSpan.FromSeconds(5)));
        Assert.AreEqual(0L, controller.LastAppliedPresetIntent, "保存未成功前不能发布方案应用意图。");
        if (editedAfterApply) draftIntent = controller.RegisterPreferencesEdit();
        controller.Shutdown((60, 5, FocusSoundKind.Arpeggio, FocusSoundKind.System), draftIntent);
        release.Set();
        await controller.FlushAsync();
        var saved = store.Inner.Load().State;
        Assert.AreEqual(editedAfterApply ? 60 : 45, saved.FocusMinutes);
        Assert.AreEqual(editedAfterApply ? 5 : 10, saved.RestMinutes);
        Assert.AreEqual(editedAfterApply ? null : "slow", saved.SelectedPresetId);
        Assert.AreEqual(editedAfterApply ? FocusSoundKind.Arpeggio : FocusSoundKind.WoodTap, saved.FocusSound);
        Assert.IsTrue(editedAfterApply ? draftIntent > controller.LastAppliedPresetIntent : draftIntent < controller.LastAppliedPresetIntent);
        Assert.IsTrue(await applying);
    }

    private sealed class CollectingContext : SynchronizationContext
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _callbacks = new();
        private readonly ManualResetEventSlim _posted = new();
        public override SynchronizationContext CreateCopy() => this;
        public override void Post(SendOrPostCallback callback, object? state)
        {
            _callbacks.Enqueue(() => callback(state));
            _posted.Set();
        }
        public int Drain()
        {
            _posted.Reset();
            var previous = Current;
            SetSynchronizationContext(this);
            int count = 0;
            try
            {
                while (_callbacks.TryDequeue(out var callback)) { callback(); count++; }
                return count;
            }
            finally { SetSynchronizationContext(previous); }
        }
        public bool PumpUntil(Task task, TimeSpan timeout)
        {
            _ = task.ContinueWith(_ => _posted.Set(), CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                Drain();
                if (task.IsCompleted) return true;
                var remaining = timeout - watch.Elapsed;
                if (remaining <= TimeSpan.Zero || !_posted.Wait(remaining)) return false;
            }
        }
    }

    private static FocusWorkspaceController New(IFocusWorkspaceStore store, out ManualFocusTimeProvider clock)
    {
        clock = new ManualFocusTimeProvider();
        return new(new FocusCountdown(clock), store, clock);
    }

    private sealed class FaultStore : IFocusWorkspaceStore
    {
        public MemoryFocusWorkspaceStore Inner { get; } = new();
        public bool FailState { get; set; }
        public bool FailHistory { get; set; }
        public bool FailRead { get; set; }
        public bool FailCleanup { get; set; }
        public bool Protected { get; set; }
        public int Writes { get; private set; }
        public ManualResetEventSlim? CheckpointEntered { get; set; }
        public ManualResetEventSlim? CheckpointRelease { get; set; }
        public ManualResetEventSlim? StateEntered { get; set; }
        public ManualResetEventSlim? StateRelease { get; set; }
        private bool _historyAppended;
        public FocusWorkspaceLoadResult Load() => Inner.Load() with { IsWriteProtected = Protected, Warning = Protected ? "坏文件已保护" : null };
        public void SaveState(FocusWorkspaceState state)
        {
            Writes++;
            StateEntered?.Set();
            StateRelease?.Wait(TimeSpan.FromSeconds(10));
            if (FailState) throw new IOException("模拟状态写失败");
            Inner.SaveState(state);
        }
        public void SaveCheckpoint(FocusCheckpoint checkpoint)
        {
            Writes++;
            CheckpointEntered?.Set();
            CheckpointRelease?.Wait(TimeSpan.FromSeconds(10));
            if (FailCleanup && _historyAppended && checkpoint.PendingRecords.Length == 0) throw new IOException("模拟清理失败");
            Inner.SaveCheckpoint(checkpoint);
        }
        public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> rows)
        {
            Writes++;
            if (FailHistory) throw new IOException("模拟历史写失败");
            Inner.AppendHistory(rows);
            _historyAppended = true;
        }
        public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50)
        {
            if (FailRead) throw new IOException("模拟历史读失败");
            return Inner.ReadHistory(fromDate, toDate, skip, take);
        }
    }
}
