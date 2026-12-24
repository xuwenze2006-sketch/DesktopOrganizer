using System.IO;

namespace DesktopOrganizer;

/// <summary>
/// Owns timer transitions on the UI thread. Disk work uses one FIFO background queue;
/// state edits are serialized separately and become visible only after a successful save.
/// </summary>
internal sealed class FocusWorkspaceController
{
    private readonly IFocusWorkspaceStore _store;
    private readonly TimeProvider _clock;
    private readonly SynchronizationContext? _context;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _edits = new(1, 1);
    private readonly List<FocusSessionRecord> _pending = [];
    private Task _queue = Task.CompletedTask;
    private Task? _initialization;
    private long _checkpointRevision;
    private long _lastCheckpointAt;
    private bool _shutdown;
    private string? _warning;
    private string? _commandError;
    private string? _checkpointError;
    private string? _historyError;
    // Written on the FIFO worker immediately after each successful store save.
    // Shutdown must not depend on an awaited UI continuation publishing State.
    private FocusWorkspaceState _persistedState = FocusWorkspaceState.CreateDefault();
    private long _preferencesIntent;
    private long _lastAppliedPresetIntent;

    public FocusWorkspaceController(FocusCountdown countdown, IFocusWorkspaceStore store,
        TimeProvider? timeProvider = null, SynchronizationContext? synchronizationContext = null)
    {
        Countdown = countdown;
        _store = store;
        _clock = timeProvider ?? TimeProvider.System;
        _context = synchronizationContext ?? SynchronizationContext.Current;
        Countdown.Completed += OnCompleted;
    }

    public FocusWorkspaceState State { get; private set; } = FocusWorkspaceState.CreateDefault();
    public FocusCountdown Countdown { get; }
    public FocusActiveSession? Active { get; private set; }
    public bool IsWriteProtected { get; private set; }
    public bool IsInitialized { get; private set; }
    public string? Error => _warning ?? _checkpointError ?? _historyError ?? _commandError;
    public bool IsBusy { get; private set; }
    public long LastAppliedPresetIntent => Interlocked.Read(ref _lastAppliedPresetIntent);
    public event Action? Changed;
    public event Action<FocusPreset>? PresetApplied;

    public long RegisterPreferencesEdit() => Interlocked.Increment(ref _preferencesIntent);

    public Task InitializeAsync()
    {
        lock (_gate)
        {
            // The pure memory path can notify subscribers before this invocation has
            // assigned its completed task. A subscriber may query history immediately.
            if (IsInitialized) return _initialization ?? Task.CompletedTask;
            return _initialization ??= InitializeCoreAsync();
        }
    }

    private async Task InitializeCoreAsync()
    {
        try
        {
            // Offline windows use a pure memory store, so their existing immediate
            // timer interaction remains available without requiring a dispatcher turn.
            var loaded = _store is MemoryFocusWorkspaceStore ? _store.Load() : await Enqueue(() =>
            {
                var result = _store.Load();
                _persistedState = result.State;
                return result;
            });
            if (_store is MemoryFocusWorkspaceStore) _persistedState = loaded.State;
            if (_store is FocusWorkspaceStore && !loaded.IsWriteProtected && loaded.State.Revision == 0)
            {
                // A brand-new workspace must have a durable state before the first
                // checkpoint. Otherwise a crash during free focus leaves an orphan
                // checkpoint that the store correctly treats as missing-state damage.
                var initialState = loaded.State with { Revision = 1 };
                await Enqueue(() => { _store.SaveState(initialState); _persistedState = initialState; return true; });
                loaded = loaded with { State = initialState };
            }
            lock (_gate)
            {
                State = loaded.State;
                IsWriteProtected = loaded.IsWriteProtected;
                _warning = loaded.Warning;
                _checkpointRevision = loaded.Checkpoint.Revision;
                _pending.AddRange(loaded.Checkpoint.PendingRecords);
                if (loaded.Checkpoint.Active is { } previous && !_pending.Any(row => row.Id == previous.Id))
                    _pending.Add(Record(previous, FocusSessionOutcome.Interrupted, previous.UpdatedUtc));
                // Start is unavailable until this point, so a late load cannot replace
                // an in-process round or its task snapshot.
                IsInitialized = true;
                _lastCheckpointAt = _clock.GetTimestamp();
                if (_pending.Count != 0 || loaded.Checkpoint.Active is not null) QueueCheckpoint();
            }
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            lock (_gate)
            {
                IsInitialized = true;
                IsWriteProtected = true;
                _warning = "专注数据读取失败，原文件已保护；仍可自由计时。" + exception.Message;
            }
        }
        Notify();
    }

    public event Action<bool>? RoundStarted;

    public bool Start(int minutes, bool isBreak) => StartRound(minutes, isBreak, null);

    internal bool StartPlannedBlock(StudyBlock block, int minutes) => StartRound(minutes, block.IsBreak, block);

    private bool StartRound(int minutes, bool isBreak, StudyBlock? block)
    {
        lock (_gate)
        {
            if (!IsInitialized || IsBusy || _shutdown) return false;
            Refresh();
            var targetId = block is null ? State.SelectedTaskId : block.TaskId;
            var task = IsWriteProtected ? null : State.Tasks.FirstOrDefault(task => task.Id == targetId && !task.IsCompleted);
            if (block is not null && (IsWriteProtected || (targetId is not null && task is null))) return false;
            if (!Countdown.Start(minutes, isBreak)) return false;
            if (!isBreak)
            {
                var utc = _clock.GetUtcNow();
                var local = TimeZoneInfo.ConvertTime(utc, _clock.LocalTimeZone);
                Active = new(Guid.NewGuid().ToString("N"), task?.Id, task?.Title, utc,
                    DateOnly.FromDateTime(local.DateTime), local.Offset, minutes, 0, utc)
                    { PlanBlockId = block?.Id, PlanBlockTitle = block?.Title };
                _lastCheckpointAt = _clock.GetTimestamp();
                QueueCheckpoint();
            }
        }
        RoundStarted?.Invoke(isBreak);
        Notify();
        return true;
    }

    public void PauseOrResume()
    {
        lock (_gate)
        {
            if (_shutdown) return;
            Countdown.PauseOrResume();
            UpdateActive();
            if (Active is not null) QueueCheckpoint();
        }
        Notify();
    }

    public void Reset(bool preserveCompletion = false)
    {
        lock (_gate)
        {
            if (_shutdown) return;
            Countdown.Refresh(); // Expiry always wins over an early-end command.
            FinalizeActive(FocusSessionOutcome.EarlyEnded);
            Countdown.Reset(preserveCompletion);
        }
        Notify();
    }

    public void Refresh()
    {
        lock (_gate)
        {
            if (_shutdown) return;
            Countdown.Refresh();
            UpdateActive();
            if (Active is not null && _clock.GetElapsedTime(_lastCheckpointAt, _clock.GetTimestamp()) >= TimeSpan.FromSeconds(30))
                QueueCheckpoint();
        }
        Notify();
    }

    public void Shutdown((int FocusMinutes, int RestMinutes, FocusSoundKind FocusSound, FocusSoundKind RestSound)? finalPreferences = null,
        long preferencesIntent = long.MaxValue)
    {
        lock (_gate)
        {
            if (_shutdown) return;
            _shutdown = true;
            if (finalPreferences is { } preferences && IsInitialized && !IsWriteProtected)
                QueueFinalPreferences(preferences, preferencesIntent);
            Countdown.Refresh();
            FinalizeActive(FocusSessionOutcome.Interrupted);
            Countdown.Completed -= OnCompleted;
            Countdown.Reset(preserveCompletion: true);
        }
        Notify();
    }

    public Task FlushAsync()
    {
        lock (_gate) return _queue;
    }

    public async Task RetryAsync()
    {
        await InitializeAsync();
        lock (_gate)
        {
            if (IsWriteProtected) return; // Retrying must never remove corruption protection.
            QueueCheckpoint();
        }
        await FlushAsync();
    }

    public Task<bool> AddTaskAsync(string title) => Edit(state =>
    {
        var name = Normalize(title, 120);
        return state with { Tasks = [.. state.Tasks, new(Guid.NewGuid().ToString("N"), name, false, _clock.GetUtcNow())] };
    });

    public Task<bool> UpdateTaskPlanningAsync(string id, int priority, DateOnly? dueDate, int? estimatedMinutes) => Edit(state =>
    {
        RequireTaskEditable(id);
        Require(state.Tasks.Any(task => task.Id == id && !task.IsCompleted), "请选择未完成的任务。");
        Require(priority is >= 0 and <= 2 && estimatedMinutes is not (< 1 or > 1440), "优先级或预计用时无效。");
        return state with { Tasks = state.Tasks.Select(task => task.Id == id
            ? task with { Priority = priority, DueDate = dueDate, EstimatedMinutes = estimatedMinutes } : task).ToArray() };
    });

    public Task<bool> RenameTaskAsync(string id, string title) => Edit(state =>
    {
        RequireTaskEditable(id);
        var name = Normalize(title, 120);
        Require(state.Tasks.Any(task => task.Id == id), "任务不存在。");
        return state with { Tasks = state.Tasks.Select(task => task.Id == id ? task with { Title = name } : task).ToArray() };
    });

    public Task<bool> SetTaskCompletedAsync(string id, bool completed) => Edit(state =>
    {
        RequireTaskEditable(id);
        Require(state.Tasks.Any(task => task.Id == id), "任务不存在。");
        return state with
        {
            Tasks = state.Tasks.Select(task => task.Id == id ? task with
            {
                IsCompleted = completed,
                CompletedUtc = completed ? Later(_clock.GetUtcNow(), task.CreatedUtc) : null,
            } : task).ToArray(),
            SelectedTaskId = completed && state.SelectedTaskId == id ? null : state.SelectedTaskId,
        };
    });

    public Task<bool> DeleteTaskAsync(string id) => Edit(state =>
    {
        RequireTaskEditable(id);
        Require(state.Tasks.Any(task => task.Id == id), "任务不存在。");
        return state with
        {
            Tasks = state.Tasks.Where(task => task.Id != id).ToArray(),
            SelectedTaskId = state.SelectedTaskId == id ? null : state.SelectedTaskId,
        };
    });

    public Task<bool> SelectTaskAsync(string? id) => Edit(state =>
    {
        Require(Active is null || id == state.SelectedTaskId, "当前专注已锁定目标，请结束后再选择。");
        Require(id is null || state.Tasks.Any(task => task.Id == id && !task.IsCompleted), "请选择未完成的任务。");
        return state with { SelectedTaskId = id };
    });

    public Task<bool> SavePresetAsync(FocusPreset preset) => Edit(state =>
    {
        Require(!preset.IsBuiltIn && !state.Presets.Any(item => item.Id == preset.Id && item.IsBuiltIn), "内置方案只能另存为自定义方案。");
        Require(!string.IsNullOrWhiteSpace(preset.Id), "方案 ID 不能为空。");
        ValidateSettings(preset.FocusMinutes, preset.RestMinutes, preset.FocusSound, preset.RestSound);
        var normalized = preset with { Name = Normalize(preset.Name, 60), IsBuiltIn = false };
        return state with
        {
            Presets = state.Presets.Any(item => item.Id == preset.Id)
                ? state.Presets.Select(item => item.Id == preset.Id ? normalized : item).ToArray()
                : [.. state.Presets, normalized],
        };
    });

    public Task<bool> DeletePresetAsync(string id) => Edit(state =>
    {
        var preset = state.Presets.FirstOrDefault(item => item.Id == id);
        Require(preset is not null && !preset.IsBuiltIn, "内置方案不能删除，或方案不存在。");
        return state with { Presets = state.Presets.Where(item => item.Id != id).ToArray(), SelectedPresetId = state.SelectedPresetId == id ? null : state.SelectedPresetId };
    });

    public async Task<bool> ApplyPresetAsync(string id)
    {
        long intent = RegisterPreferencesEdit();
        FocusPreset? applied = null;
        bool saved = await Edit(state =>
        {
            Require(Countdown.State is FocusCountdownState.Idle or FocusCountdownState.Completed, "请在空闲或完成后应用方案。");
            var preset = state.Presets.FirstOrDefault(item => item.Id == id);
            Require(preset is not null, "方案不存在。");
            applied = preset;
            return state with { SelectedPresetId = id, FocusMinutes = preset!.FocusMinutes, RestMinutes = preset.RestMinutes, FocusSound = preset.FocusSound, RestSound = preset.RestSound };
        }, () => Interlocked.Exchange(ref _lastAppliedPresetIntent, intent));
        if (saved && applied is { } snapshot)
        {
            // An explicit successful application also updates the completion page's
            // next-round action, even when the same preset ID is applied again.
            if (_context is not null && SynchronizationContext.Current != _context)
                _context.Post(_ => PresetApplied?.Invoke(snapshot), null);
            else PresetApplied?.Invoke(snapshot);
        }
        return saved;
    }

    public Task<bool> SavePreferencesAsync(int focusMinutes, int restMinutes, FocusSoundKind focusSound, FocusSoundKind restSound) => Edit(state =>
    {
        ValidateSettings(focusMinutes, restMinutes, focusSound, restSound);
        return state with { FocusMinutes = focusMinutes, RestMinutes = restMinutes, FocusSound = focusSound, RestSound = restSound, SelectedPresetId = null };
    });

    public async Task<FocusHistoryPage> ReadHistoryAsync(DateOnly? from = null, DateOnly? to = null, int skip = 0, int take = 50)
    {
        await InitializeAsync();
        return await Enqueue(() =>
        {
            try
            {
                var page = _store.ReadHistory(from, to, skip, take);
                SetHistoryError(null);
                return page;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                SetHistoryError("历史读取失败：" + exception.Message);
                throw;
            }
        });
    }

    internal async Task<FocusSessionRecord[]> ReadPlanHistoryAsync(DateOnly date)
    {
        await InitializeAsync();
        return await Enqueue(() =>
        {
            var records = new List<FocusSessionRecord>();
            FocusHistoryPage page;
            int skip = 0;
            do
            {
                page = _store.ReadHistory(date, date, skip, 50);
                records.AddRange(page.Rows.Where(row => row.PlanBlockId is not null));
                skip += page.Rows.Length;
            } while (page.Rows.Length > 0 && skip < page.Total);
            lock (_gate) records.AddRange(_pending.Where(row => row.StartedLocalDate == date && row.PlanBlockId is not null));
            return records.DistinctBy(row => row.Id).ToArray();
        });
    }

    private async Task<bool> Edit(Func<FocusWorkspaceState, FocusWorkspaceState> transform, Action? savedOnWorker = null)
    {
        await InitializeAsync();
        await _edits.WaitAsync();
        try
        {
            FocusWorkspaceState next;
            lock (_gate)
            {
                Require(!IsWriteProtected && !_shutdown, "专注数据处于保护模式或正在关闭，无法保存修改。");
                next = transform(State) with { Revision = checked(State.Revision + 1) };
                IsBusy = true;
            }
            Notify();
            await Enqueue(() =>
            {
                _store.SaveState(next);
                _persistedState = next;
                savedOnWorker?.Invoke();
                return true;
            });
            lock (_gate)
            {
                if (!_shutdown)
                {
                    State = next;
                    _commandError = null;
                }
            }
            return true;
        }
        catch (Exception exception) when (IsStorageFailure(exception) || exception is ArgumentException)
        {
            SetError(exception.Message);
            return false;
        }
        finally
        {
            lock (_gate) IsBusy = false;
            _edits.Release();
            Notify();
        }
    }

    private void OnCompleted()
    {
        lock (_gate) FinalizeActive(FocusSessionOutcome.Completed);
        Notify();
    }

    private void UpdateActive()
    {
        if (Active is not { } active) return;
        Active = active with
        {
            FocusedTicks = Math.Clamp((Countdown.Duration - Countdown.Remaining).Ticks, 0, Countdown.Duration.Ticks),
            UpdatedUtc = Later(_clock.GetUtcNow(), active.StartedUtc),
        };
    }

    private void FinalizeActive(FocusSessionOutcome outcome)
    {
        UpdateActive();
        if (Active is not { } active) return;
        _pending.Add(Record(active, outcome, active.UpdatedUtc));
        Active = null;
        QueueCheckpoint();
    }

    private void QueueCheckpoint()
    {
        _lastCheckpointAt = _clock.GetTimestamp();
        if (IsWriteProtected) return;
        var active = Active;
        var pending = _pending.ToArray();
        _ = Enqueue(() =>
        {
            try
            {
                SaveCheckpoint(active, pending);
                if (pending.Length != 0)
                {
                    _store.AppendHistory(pending);
                    // This second atomic save is deliberately after the append. If it
                    // fails, restart retries the original final records with the same IDs.
                    SaveCheckpoint(active, []);
                    lock (_gate) _pending.RemoveAll(row => pending.Any(saved => saved.Id == row.Id));
                }
                SetCheckpointError(null);
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                SetCheckpointError("专注记录尚未保存，可重试：" + exception.Message);
            }
            return true;
        });
    }

    private void QueueFinalPreferences((int FocusMinutes, int RestMinutes, FocusSoundKind FocusSound, FocusSoundKind RestSound) preferences,
        long preferencesIntent)
    {
        _ = Enqueue(() =>
        {
            try
            {
                if (LastAppliedPresetIntent > preferencesIntent) return true;
                ValidateSettings(preferences.FocusMinutes, preferences.RestMinutes, preferences.FocusSound, preferences.RestSound);
                var saved = _persistedState;
                if (saved.FocusMinutes == preferences.FocusMinutes && saved.RestMinutes == preferences.RestMinutes &&
                    saved.FocusSound == preferences.FocusSound && saved.RestSound == preferences.RestSound) return true;
                var next = saved with
                {
                    Revision = checked(saved.Revision + 1),
                    FocusMinutes = preferences.FocusMinutes,
                    RestMinutes = preferences.RestMinutes,
                    FocusSound = preferences.FocusSound,
                    RestSound = preferences.RestSound,
                    SelectedPresetId = null,
                };
                _store.SaveState(next);
                _persistedState = next;
            }
            catch (Exception exception) when (IsStorageFailure(exception))
            {
                SetError("退出前偏好尚未保存：" + exception.Message);
            }
            return true;
        });
    }

    // Only the FIFO worker touches the persisted checkpoint revision after loading.
    private void SaveCheckpoint(FocusActiveSession? active, FocusSessionRecord[] pending)
    {
        var revision = checked(_checkpointRevision + 1);
        _store.SaveCheckpoint(new() { Revision = revision, Active = active, PendingRecords = pending });
        _checkpointRevision = revision;
    }

    private Task<T> Enqueue<T>(Func<T> action)
    {
        lock (_gate)
        {
            var previous = _queue;
            var task = Task.Run(async () => { await previous.ConfigureAwait(false); return action(); });
            // A failed command must not poison later saves or require UI continuations
            // to run before FlushAsync can complete during the bounded exit wait.
            _queue = task.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    private void RequireTaskEditable(string id) => Require(Active?.TaskId != id, "当前专注已锁定此任务，请结束后再修改。");
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    private static string Normalize(string text, int maximum)
    {
        var value = text?.Trim() ?? string.Empty;
        Require(value.Length is > 0 && value.Length <= maximum, $"名称不能为空且最多 {maximum} 个字符。");
        return value;
    }
    private static void ValidateSettings(int focus, int rest, FocusSoundKind focusSound, FocusSoundKind restSound) =>
        Require(focus is >= 1 and <= 180 && rest is >= 1 and <= 180 && Enum.IsDefined(focusSound) && Enum.IsDefined(restSound), "时长须为 1–180 分钟，且音色必须有效。");
    private static DateTimeOffset Later(DateTimeOffset value, DateTimeOffset minimum) => value < minimum ? minimum : value;
    private static bool IsStorageFailure(Exception exception) => exception is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException;
    private static FocusSessionRecord Record(FocusActiveSession active, FocusSessionOutcome outcome, DateTimeOffset ended) =>
        new(active.Id, active.TaskId, active.TaskTitle, active.StartedUtc, active.StartedLocalDate,
            active.StartedOffset, ended, active.PlannedMinutes, active.FocusedTicks, outcome)
            { PlanBlockId = active.PlanBlockId, PlanBlockTitle = active.PlanBlockTitle };
    private void SetError(string? message)
    {
        lock (_gate) _commandError = message;
        Notify();
    }
    private void SetCheckpointError(string? message)
    {
        lock (_gate) _checkpointError = message;
        Notify();
    }
    private void SetHistoryError(string? message)
    {
        lock (_gate)
        {
            if (_historyError == message) return;
            _historyError = message;
        }
        Notify();
    }
    private void Notify()
    {
        if (_context is not null && SynchronizationContext.Current != _context)
            _context.Post(_ => Changed?.Invoke(), null);
        else Changed?.Invoke();
    }
}
