namespace DesktopOrganizer;

internal sealed record StudyPlanClarification(string Request, string Question);

internal sealed class StudyPlanQuestionException(string question) : InvalidOperationException(question);

/// <summary>Both windows edit the same day and draft on the UI thread. The model only proposes changes.</summary>
internal sealed partial class StudyDayCoordinator
{
    private readonly FocusWorkspaceController _focus;
    private readonly DailyStudyPlanStore _store;
    private readonly StudyAssistantClient _client;
    private readonly StudyAssistantSettings _settings;
    private readonly TimeProvider _clock;
    private long _intent;
    private bool _unreadable;
    private StudyPlanClarification? _clarification;

    public StudyDayCoordinator(FocusWorkspaceController focus, DailyStudyPlanStore store, StudyAssistantClient client,
        StudyAssistantSettings settings, TimeProvider? clock = null, StudyReminderChoiceStore? reminderChoices = null)
    {
        _focus = focus;
        _store = store;
        _client = client;
        _settings = settings;
        _clock = clock ?? TimeProvider.System;
        RemindersEnabled = settings.RemindersEnabled;
        _reminderChoices = reminderChoices ?? new StudyReminderChoiceStore(null);
        _reminderSchedule = ReadReminderSchedule();
        Current = DailyStudyPlan.Empty(Today);
        LoadDay(Today);
    }

    public DailyStudyPlan Current { get; private set; }
    public DailyStudyPlan? Draft { get; private set; }
    public string? Error { get; private set; }
    public string? PendingQuestion => _clarification?.Question;
    public event Action? Changed;
    public IReadOnlyList<FocusTaskItem> Tasks => _focus.State.Tasks.Where(t => !t.IsCompleted).ToArray();
    public StudyBlock? Next => Current.Blocks.Where(b => !b.HasStarted && (b.TaskId is null ||
        _focus.State.Tasks.Any(t => t.Id == b.TaskId && !t.IsCompleted))).MinBy(b => b.StartMinute);
    public bool CanStartPlannedBlock => Draft is null && !_unreadable && _focus.IsInitialized &&
        !_focus.IsBusy && !_focus.IsWriteProtected && _focus.Countdown.State is FocusCountdownState.Idle or FocusCountdownState.Completed;

    private DateOnly Today => DateOnly.FromDateTime(_clock.GetLocalNow().DateTime);
    private StudyBlock[] Locked => Current.Blocks.Where(b => b.HasStarted).ToArray();
    public bool IsLocked(string blockId) => Current.Blocks.Any(b => b.Id == blockId && b.HasStarted);
    public DailyStudyPlan ReadSavedPlan(DateOnly date) => date == Current.Date ? Current : _store.Load(date);
    public void InvalidatePendingProposal() => _intent++;

    public void CancelQuestion()
    {
        if (_clarification is null) return;
        _clarification = null;
        InvalidatePendingProposal();
        Changed?.Invoke();
    }

    public void RefreshDay()
    {
        var date = Today;
        if (Current.Date != date) LoadDay(date);
    }

    public void ReloadSaved() => LoadDay(Today);

    private void LoadDay(DateOnly date)
    {
        InvalidatePendingProposal();
        _clarification = null;
        try
        {
            Current = _store.Load(date);
            Draft = null;
            Error = null;
            _unreadable = false;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            if (Current.Date != date)
            {
                Current = DailyStudyPlan.Empty(date);
                Draft = null;
            }
            Error = $"当天计划读取失败，已保护原文件。{e.Message}";
            _unreadable = true;
        }
        Changed?.Invoke();
    }

    private void CheckDay()
    {
        RefreshDay();
        if (_unreadable) throw new InvalidOperationException(Error);
    }

    public async Task GenerateAsync(string request, CancellationToken token)
    {
        CheckDay();
        if (string.IsNullOrWhiteSpace(request)) throw new InvalidOperationException("请填写今天可用的时间。");
        var generation = ++_intent;
        var basis = Draft ?? Current;
        var tasks = Tasks;
        var locked = Locked;
        var history = await ReadPlanningRecordsAsync(locked);
        token.ThrowIfCancellationRequested();
        CheckIntent(generation, tasks);
        DailyStudyPlan proposal;
        if (_settings.IsConfigured)
        {
            var previous = _clarification;
            try
            {
                proposal = await _client.ProposeAsync(request, basis, tasks, locked, token, history, _focus.Active?.PlanBlockId,
                    _focus.State.FocusMinutes, _focus.State.RestMinutes, previous);
            }
            catch (StudyPlanQuestionException question)
            {
                token.ThrowIfCancellationRequested();
                CheckIntent(generation, tasks);
                string context = previous is null ? request : $"{previous.Request}\n{previous.Question}\n{request}";
                // Keep short follow-ups together without growing a persistent chat history.
                if (context.Length > 6000) context = request;
                _clarification = new(context, question.Message);
                Changed?.Invoke();
                throw;
            }
        }
        else
        {
            if (!StudyAvailability.TryParse(request, _clock.GetLocalNow(), out var windows))
                throw new InvalidOperationException("请填写明确的可用时间，例如 19:00–20:30。复杂要求可在系统设置连接 DeepSeek 后生成。");
            if (tasks.Count == 0) throw new InvalidOperationException("今天想学什么？请先添加待办，或在计划中手动添加学习段。");
            proposal = MakeOffline(windows, tasks, locked, history, request);
        }
        token.ThrowIfCancellationRequested();
        CheckIntent(generation, tasks);
        ReplaceDraft(proposal);
    }

    private void CheckIntent(long generation, IReadOnlyList<FocusTaskItem> tasks)
    {
        RefreshDay();
        if (generation != _intent || !tasks.SequenceEqual(Tasks))
            throw new InvalidOperationException("请求期间计划或待办已变动，请用当前内容重新生成。");
    }

    private Task<FocusSessionRecord[]> ReadDayRecordsAsync(DateOnly date) => _focus.ReadPlanHistoryAsync(date);

    private Task<FocusSessionRecord[]> ReadPlanningRecordsAsync(StudyBlock[] locked) =>
        locked.Any(b => !b.IsBreak) ? ReadDayRecordsAsync(Current.Date) : Task.FromResult(Array.Empty<FocusSessionRecord>());

    private DailyStudyPlan MakeOffline(IReadOnlyList<StudyWindow> windows, IReadOnlyList<FocusTaskItem> tasks,
        StudyBlock[] locked, FocusSessionRecord[] history, string? request = null)
    {
        var now = _clock.GetLocalNow();
        return DailyStudyPlanner.Build(Current.Date, Current.Revision, windows, tasks, _focus.State.FocusMinutes,
            _focus.State.RestMinutes, locked, now.Hour * 60 + now.Minute, history, _focus.Active?.PlanBlockId,
            request is null ? null : tasks.Where(t => StudyAvailability.IsPrioritized(request, t.Title)).Select(t => t.Id).ToHashSet());
    }

    public async Task BuildOfflineAsync(IReadOnlyList<StudyWindow> windows)
    {
        CheckDay();
        var generation = ++_intent;
        var locked = Locked;
        var tasks = Tasks;
        var history = await ReadPlanningRecordsAsync(locked);
        CheckIntent(generation, tasks);
        ReplaceDraft(MakeOffline(windows, tasks, locked, history));
    }

    public void ReplaceDraft(DailyStudyPlan draft)
    {
        CheckDay();
        CheckDraft(draft);
        InvalidatePendingProposal();
        _clarification = null;
        Draft = draft;
        Error = null;
        Changed?.Invoke();
    }

    private void CheckDraft(DailyStudyPlan draft)
    {
        if (draft.Date != Current.Date || draft.Revision != Current.Revision)
            throw new InvalidOperationException("这份草稿对应的日期或计划版本已改变，请重新生成。");
        DailyStudyPlanner.Validate(draft);
        var started = draft.Blocks.Where(b => b.HasStarted).OrderBy(b => b.Id, StringComparer.Ordinal);
        if (!Locked.OrderBy(b => b.Id, StringComparer.Ordinal).SequenceEqual(started))
            throw new InvalidOperationException("已开始的学习或休息段须原样保留。");
        if (draft.Blocks.Any(b => !b.HasStarted && b.TaskId is not null &&
            !_focus.State.Tasks.Any(t => t.Id == b.TaskId && !t.IsCompleted)))
            throw new InvalidOperationException("有待办已完成或删除，请移出相应学习段。");
    }

    public void Adopt()
    {
        CheckDay();
        var draft = Draft ?? throw new InvalidOperationException("请先生成或编辑草稿。");
        CheckDraft(draft);
        Current = _store.Save(draft with { Assumption = null }, Current.Revision);
        Discard();
    }

    public void Discard()
    {
        InvalidatePendingProposal();
        _clarification = null;
        Draft = null;
        Changed?.Invoke();
    }

    public bool StartBlock(string id)
    {
        CheckDay();
        var block = Current.Blocks.FirstOrDefault(b => b.Id == id);
        if (!CanStartPlannedBlock || block is null || block.HasStarted ||
            (block.TaskId is not null && !Tasks.Any(t => t.Id == block.TaskId))) return false;

        // A focus checkpoint will distinguish an interrupted round from an unused reservation after a crash.
        var original = Current;
        var reserved = block with { HasStarted = true, StartPending = !block.IsBreak };
        Current = _store.Save(original with { Blocks = original.Blocks.Select(b => b.Id == id ? reserved : b).ToArray() }, original.Revision);
        InvalidatePendingProposal();
        if (!_focus.StartPlannedBlock(block))
        {
            Current = _store.Save(original with { Revision = Current.Revision }, Current.Revision);
            Changed?.Invoke();
            return false;
        }
        if (reserved.StartPending)
            _startConfirmation = ConfirmAfterCheckpointAsync(_startConfirmation, _focus.FlushAsync(), original.Date, id);
        Changed?.Invoke();
        return true;
    }

    public string[] DescribeChanges(bool includeAssumption = true)
    {
        if (Draft is null) return [];
        var changes = new List<string>();
        if (includeAssumption && Draft.Assumption is { } assumption) changes.Add($"时间建议  {assumption}");
        var previousWindows = Current.Windows.OrderBy(w => w.StartMinute);
        var windows = Draft.Windows.OrderBy(w => w.StartMinute).ToArray();
        if (!previousWindows.SequenceEqual(windows))
            changes.Add(windows.Length == 0 ? "清除可用时段" : "可用时段 " +
                string.Join("、", windows.Select(w => $"{Time(w.StartMinute)}–{Time(w.EndMinute)}")));
        var remaining = Draft.Blocks.Where(b => !b.HasStarted).ToList();
        foreach (var old in Current.Blocks.Where(b => !b.HasStarted))
        {
            var next = remaining.FirstOrDefault(b => b.Id == old.Id) ??
                remaining.FirstOrDefault(b => b.TaskId == old.TaskId && b.Title == old.Title && b.IsBreak == old.IsBreak);
            if (next is null) { changes.Add($"移出 {old.Title}"); continue; }
            remaining.Remove(next);
            if (old.StartMinute != next.StartMinute || old.Minutes != next.Minutes || old.Title != next.Title)
                changes.Add($"{old.Title}：{Time(old.StartMinute)} · {old.Minutes} 分钟 → {Time(next.StartMinute)} · {next.Minutes} 分钟" +
                    (old.Title == next.Title ? "" : $"（{next.Title}）"));
        }
        changes.AddRange(remaining.Select(b => $"新增 {Time(b.StartMinute)} {b.Title} · {b.Minutes} 分钟"));
        changes.AddRange(Draft.Unscheduled.Select(s => $"待安排：{s}"));
        return changes.ToArray();
    }

    internal static string Time(int minute) => $"{minute / 60:00}:{minute % 60:00}";
}
