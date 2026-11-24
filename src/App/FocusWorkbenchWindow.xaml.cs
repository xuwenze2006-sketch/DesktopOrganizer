using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace DesktopOrganizer;

public partial class FocusWorkbenchWindow : Window
{
    private readonly FocusWorkspaceController _controller;
    private readonly Func<string, bool> _confirmDelete;
    private bool _ready;
    private bool _closed;
    private bool _renderingLists;
    private bool _commandBusy;
    private long _renderedRevision = -1;
    private string? _lastActiveId;
    private string? _uiError;
    private bool _historyDirty = true;
    private int _historyGeneration;
    private int _historyPage;
    private FocusSessionRecord[] _history = [];
    private bool _historyLoading;
    private readonly DailyStudyPlanView? _planView;
    private string? _planningTaskId;

    internal Task PendingAction { get; private set; } = Task.CompletedTask;
    internal Task PendingHistory { get; private set; } = Task.CompletedTask;

    internal FocusWorkbenchWindow(FocusWorkspaceController controller, Func<string, bool>? confirmDelete = null,
        StudyDayCoordinator? study = null)
    {
        _controller = controller;
        _confirmDelete = confirmDelete ?? (message => MessageBox.Show(this, message, "确认删除",
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
        InitializeComponent();
        if (study is not null)
        {
            _planView = new DailyStudyPlanView(study, controller);
            TodayPlanTab.Content = _planView;
            TodayPlanTab.Visibility = Visibility.Visible;
        }
        _ready = true;
        _controller.Changed += Controller_Changed;
        Closed += (_, _) => { _closed = true; _historyGeneration++; _controller.Changed -= Controller_Changed; _planView?.Dispose(); };
        RefreshView();
        PendingAction = InitializeWindowAsync();
    }

    internal void OpenTodayPlan()
    {
        if (_planView is not null) WorkbenchTabs.SelectedItem = TodayPlanTab;
    }

    private async Task InitializeWindowAsync()
    {
        try { await _controller.InitializeAsync(); if (!_closed) RefreshView(); }
        catch (Exception exception) { ShowError(exception.Message); }
    }

    private TaskRow? SelectedTask => TaskList.SelectedItem as TaskRow;
    private PresetRow? SelectedPreset => PresetList.SelectedItem as PresetRow;
    private bool CanEdit => _controller.IsInitialized && !_controller.IsWriteProtected && !_controller.IsBusy && !_commandBusy;
    private bool CanEditPresets => CanEdit && _controller.Countdown.State is FocusCountdownState.Idle or FocusCountdownState.Completed;

    private void Controller_Changed()
    {
        if (_closed) return;
        if (!Dispatcher.CheckAccess()) { _ = Dispatcher.BeginInvoke(new Action(RefreshView)); return; }
        RefreshView();
    }

    private void RefreshView()
    {
        if (!_ready || _closed) return;
        if (_lastActiveId is not null && _controller.Active is null)
        {
            _historyDirty = true;
            if (WorkbenchTabs.SelectedIndex == 1) PendingHistory = RefreshHistoryAsync();
        }
        _lastActiveId = _controller.Active?.Id;
        string target = _controller.Active?.PlanBlockTitle ?? _controller.Active?.TaskTitle ?? _controller.State.Tasks
            .FirstOrDefault(task => task.Id == _controller.State.SelectedTaskId)?.Title ?? "自由专注";
        CurrentTargetText.Text = _controller.Active is not null
            ? $"本轮目标已锁定：{target}（暂停时也保持锁定）" : $"下次目标：{target} · 选择目标不会开始计时";
        CurrentTargetText.ToolTip = CurrentTargetText.Text;
        ActiveSessionText.Text = _controller.Active is { } active
            ? $"当前轮：{Duration(active.FocusedTicks)}，尚未结算，不包含在汇总中。"
            : "当前没有未结算的专注轮次。";
        if (_controller.IsInitialized && _renderedRevision != _controller.State.Revision)
        {
            RefreshLists();
            _renderedRevision = _controller.State.Revision;
        }
        UpdateControls();
        _planView?.RefreshStartActions();
        RenderError();
    }

    private void RefreshLists()
    {
        if (!_ready) return;
        string? taskId = SelectedTask?.Task.Id ?? _controller.State.SelectedTaskId;
        string? presetId = SelectedPreset?.Preset.Id ?? _controller.State.SelectedPresetId;
        _renderingLists = true;
        try
        {
            TaskList.ItemsSource = _controller.State.Tasks
                .Where(task => HideCompletedCheck.IsChecked != true || !task.IsCompleted)
                .Select(task => new TaskRow(task, (task.IsCompleted ? "已完成 · " : "") +
                    (task.Id == _controller.State.SelectedTaskId ? "下次目标 · " : "") + task.Title)).ToArray();
            TaskList.SelectedItem = TaskList.Items.Cast<TaskRow>().FirstOrDefault(row => row.Task.Id == taskId);
            PresetList.ItemsSource = _controller.State.Presets.Select(preset => new PresetRow(preset,
                $"{preset.Name}{(preset.IsBuiltIn ? "（内置）" : "")}\n{preset.FocusMinutes} 分钟专注 / {preset.RestMinutes} 分钟休息")).ToArray();
            PresetList.SelectedItem = PresetList.Items.Cast<PresetRow>().FirstOrDefault(row => row.Preset.Id == presetId);
        }
        finally { _renderingLists = false; }
        TaskCountText.Text = $"未完成 {_controller.State.Tasks.Count(task => !task.IsCompleted)} · 已完成 {_controller.State.Tasks.Count(task => task.IsCompleted)}";
        EmptyTasksText.Visibility = TaskList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // A background timer notification must not replace either editing draft.
        if (string.IsNullOrEmpty(TaskNameBox.Text) && SelectedTask is { } task) TaskNameBox.Text = task.Task.Title;
        if (_planningTaskId != SelectedTask?.Task.Id) LoadTaskPlanning();
        if (string.IsNullOrEmpty(PresetNameBox.Text) && SelectedPreset is { } preset) LoadPresetDraft(preset.Preset);
    }

    private void UpdateControls()
    {
        bool taskEditable = CanEdit && SelectedTask is { } selected && selected.Task.Id != _controller.Active?.TaskId;
        AddTaskButton.IsEnabled = CanEdit;
        NewTaskBox.IsEnabled = CanEdit;
        TaskNameBox.IsEnabled = RenameTaskButton.IsEnabled = CompleteTaskButton.IsEnabled = DeleteTaskButton.IsEnabled = taskEditable;
        TaskPlanningEditor.IsEnabled = taskEditable && SelectedTask?.Task.IsCompleted == false;
        CompleteTaskButton.Content = SelectedTask?.Task.IsCompleted == true ? "重新打开" : "标为完成";
        SelectTaskButton.IsEnabled = CanEdit && _controller.Active is null && SelectedTask?.Task.IsCompleted == false;
        FreeFocusButton.IsEnabled = CanEdit && _controller.Active is null;
        bool presets = CanEditPresets;
        ApplyPresetButton.IsEnabled = presets && SelectedPreset is not null;
        SavePresetButton.IsEnabled = DeletePresetButton.IsEnabled = presets && SelectedPreset?.Preset.IsBuiltIn == false;
        SaveAsPresetButton.IsEnabled = presets;
        PresetNameBox.IsEnabled = PresetFocusBox.IsEnabled = PresetRestBox.IsEnabled =
            PresetFocusSoundSelector.IsEnabled = PresetRestSoundSelector.IsEnabled = presets;
        PresetHintText.Text = !presets ? "请在空闲或完成后管理和应用方案。" : SelectedPreset?.Preset.IsBuiltIn == true
            ? "内置方案只读。可以编辑右侧内容，另存为自定义方案。" : "保存修改保留方案；另存会创建新方案。";
        RetryButton.IsEnabled = !_commandBusy && !_controller.IsBusy && !_controller.IsWriteProtected;
        RefreshHistoryButton.IsEnabled = !_historyLoading;
        PreviousHistoryButton.IsEnabled = !_historyLoading && _historyPage > 0;
        NextHistoryButton.IsEnabled = !_historyLoading && (_historyPage + 1) * 50 < _history.Length;
    }

    private void ShowError(string message)
    {
        if (_closed) return;
        _uiError = message;
        RenderError();
    }

    private void RenderError()
    {
        string? message = _uiError ?? _controller.Error;
        ErrorText.Text = message ?? string.Empty;
        ErrorPanel.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RunCommandAsync(Func<Task<bool>> command, Action? saved = null)
    {
        if (_commandBusy || _closed) return;
        _commandBusy = true;
        UpdateControls();
        try
        {
            if (await command()) { _uiError = null; if (!_closed) saved?.Invoke(); }
            else ShowError(_controller.Error ?? "未能保存，请保留内容后重试。");
        }
        catch (Exception exception) { ShowError(exception.Message); }
        finally { _commandBusy = false; if (!_closed) RefreshView(); }
    }

    private void AddTask_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => _controller.AddTaskAsync(NewTaskBox.Text), () =>
        {
            NewTaskBox.Clear();
            TaskList.SelectedItem = TaskList.Items.Cast<TaskRow>().LastOrDefault();
        });
    private void RenameTask_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => SelectedTask is { } row ? _controller.RenameTaskAsync(row.Task.Id, TaskNameBox.Text) : Task.FromResult(false));
    private void CompleteTask_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => SelectedTask is { } row ? _controller.SetTaskCompletedAsync(row.Task.Id, !row.Task.IsCompleted) : Task.FromResult(false));
    private void SelectTask_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => SelectedTask is { } row ? _controller.SelectTaskAsync(row.Task.Id) : Task.FromResult(false));
    private void FreeFocus_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(() => _controller.SelectTaskAsync(null));
    private void DeleteTask_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(async () =>
    {
        if (SelectedTask is not { } row || !_confirmDelete($"删除任务“{row.Task.Title}”？历史中的名称快照会保留。")) return true;
        return await _controller.DeleteTaskAsync(row.Task.Id);
    }, () => { if (SelectedTask is null) TaskNameBox.Clear(); });
    private void TaskList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _renderingLists) return;
        TaskNameBox.Text = SelectedTask?.Task.Title ?? string.Empty;
        LoadTaskPlanning();
        UpdateControls();
    }

    private void LoadTaskPlanning()
    {
        var task = SelectedTask?.Task;
        _planningTaskId = task?.Id;
        TaskPriorityBox.SelectedIndex = task?.Priority ?? 0;
        TaskDueBox.Text = task?.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        TaskEstimateBox.Text = task?.EstimatedMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private void SaveTaskPlanning_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(async () =>
    {
        if (SelectedTask is not { } row) return false;
        DateOnly? due = null;
        if (!string.IsNullOrWhiteSpace(TaskDueBox.Text))
        {
            if (!DateOnly.TryParseExact(TaskDueBox.Text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var date)) throw new ArgumentException("截止日期请使用年-月-日，例如 2026-12-31。");
            due = date;
        }
        int? estimate = null;
        if (!string.IsNullOrWhiteSpace(TaskEstimateBox.Text))
        {
            if (!int.TryParse(TaskEstimateBox.Text.Trim(), out var minutes) || minutes is < 1 or > 1440)
                throw new ArgumentException("预计用时请填写 1–1440 的整数分钟。");
            estimate = minutes;
        }
        return await _controller.UpdateTaskPlanningAsync(row.Task.Id, TaskPriorityBox.SelectedIndex, due, estimate);
    });
    private void HideCompleted_Changed(object sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        RefreshLists();
        if (SelectedTask is null) TaskNameBox.Clear();
        UpdateControls();
    }

    private void PresetList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _renderingLists) return;
        if (SelectedPreset is { } row) LoadPresetDraft(row.Preset);
        UpdateControls();
    }
    private void LoadPresetDraft(FocusPreset preset)
    {
        PresetNameBox.Text = preset.Name;
        PresetFocusBox.Text = preset.FocusMinutes.ToString(CultureInfo.InvariantCulture);
        PresetRestBox.Text = preset.RestMinutes.ToString(CultureInfo.InvariantCulture);
        PresetFocusSoundSelector.SelectedValue = preset.FocusSound;
        PresetRestSoundSelector.SelectedValue = preset.RestSound;
    }
    private FocusPreset DraftPreset(string id)
    {
        if (!int.TryParse(PresetFocusBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int focus) || focus is < 1 or > 180 ||
            !int.TryParse(PresetRestBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int rest) || rest is < 1 or > 180)
            throw new ArgumentException("专注和休息时长须为 1–180 的整数分钟。");
        if (PresetFocusSoundSelector.SelectedValue is not FocusSoundKind focusSound || PresetRestSoundSelector.SelectedValue is not FocusSoundKind restSound)
            throw new ArgumentException("请选择专注和休息结束音色。");
        return new(id, PresetNameBox.Text, focus, rest, focusSound, restSound);
    }
    private void SavePreset_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => SelectedPreset is { } row ? _controller.SavePresetAsync(DraftPreset(row.Preset.Id)) : Task.FromResult(false));
    private void SaveAsPreset_Click(object sender, RoutedEventArgs e)
    {
        string id = Guid.NewGuid().ToString("N");
        PendingAction = RunCommandAsync(() => _controller.SavePresetAsync(DraftPreset(id)), () =>
            PresetList.SelectedItem = PresetList.Items.Cast<PresetRow>().FirstOrDefault(row => row.Preset.Id == id));
    }
    private void ApplyPreset_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(
        () => SelectedPreset is { } row ? _controller.ApplyPresetAsync(row.Preset.Id) : Task.FromResult(false));
    private void DeletePreset_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(async () =>
    {
        if (SelectedPreset is not { } row || !_confirmDelete($"删除自定义方案“{row.Preset.Name}”？")) return true;
        return await _controller.DeletePresetAsync(row.Preset.Id);
    });
    private void Retry_Click(object sender, RoutedEventArgs e) => PendingAction = RunCommandAsync(async () =>
    {
        await _controller.RetryAsync();
        if (_controller.Error is not null) return false;
        if (WorkbenchTabs.SelectedIndex == 1) await RefreshHistoryAsync();
        return _uiError is null || _controller.Error is null;
    });

    private void WorkbenchTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || !ReferenceEquals(e.Source, WorkbenchTabs)) return;
        if (WorkbenchTabs.SelectedItem == TodayPlanTab) _planView?.Activate();
        if (WorkbenchTabs.SelectedIndex == 1 && _historyDirty) PendingHistory = RefreshHistoryAsync();
    }
    private void HistoryRange_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        _historyPage = 0;
        PendingHistory = RefreshHistoryAsync();
    }
    private void RefreshHistory_Click(object sender, RoutedEventArgs e) => PendingHistory = RefreshHistoryAsync();
    private void PreviousHistory_Click(object sender, RoutedEventArgs e) { if (_historyPage > 0) { _historyPage--; RenderHistoryPage(); } }
    private void NextHistory_Click(object sender, RoutedEventArgs e) { if ((_historyPage + 1) * 50 < _history.Length) { _historyPage++; RenderHistoryPage(); } }

    private async Task RefreshHistoryAsync()
    {
        int generation = ++_historyGeneration;
        _historyLoading = true;
        UpdateControls();
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        DateOnly? from = HistoryRangeSelector.SelectedIndex switch { 0 => today, 1 => today.AddDays(-6), _ => null };
        DateOnly? to = from is null ? null : today;
        try
        {
            var rows = new List<FocusSessionRecord>();
            int total;
            do
            {
                var page = await _controller.ReadHistoryAsync(from, to, rows.Count, 50);
                if (_closed || generation != _historyGeneration) return;
                total = page.Total;
                if (page.Rows.Length == 0) break;
                rows.AddRange(page.Rows);
            } while (rows.Count < total);
            _history = rows.ToArray();
            _historyDirty = false;
            _historyPage = Math.Min(_historyPage, Math.Max(0, (_history.Length - 1) / 50));
            HistorySummaryText.Text = $"已结算投入 {Duration(_history.Sum(row => row.FocusedTicks))} · 完成 {_history.Count(row => row.Outcome == FocusSessionOutcome.Completed)} 轮 · 共 {_history.Length} 条";
            TaskHistorySummaryText.Text = string.Join("\n", _history.GroupBy(row => row.TaskId ?? row.PlanBlockId ?? string.Empty).Select(group =>
                $"{group.First().TaskTitle ?? group.First().PlanBlockTitle ?? "自由专注"}：{Duration(group.Sum(row => row.FocusedTicks))} · 完成 {group.Count(row => row.Outcome == FocusSessionOutcome.Completed)} 轮"));
            _uiError = null;
            RenderHistoryPage();
        }
        catch (Exception exception) { if (generation == _historyGeneration) { _historyDirty = true; ShowError("记录读取失败，可点击刷新记录重试：" + exception.Message); } }
        finally
        {
            if (generation == _historyGeneration && !_closed) { _historyLoading = false; UpdateControls(); RenderError(); }
        }
    }

    private void RenderHistoryPage()
    {
        HistoryList.ItemsSource = _history.Skip(_historyPage * 50).Take(50).Select(row =>
            $"{row.StartedLocalDate:yyyy-MM-dd} {row.StartedUtc.ToOffset(row.StartedOffset):HH:mm} · {row.PlanBlockTitle ?? row.TaskTitle ?? "自由专注"}\n" +
            $"{OutcomeLabel(row.Outcome)} · 投入 {Duration(row.FocusedTicks)} / 计划 {row.PlannedMinutes} 分钟" +
            (DateOnly.FromDateTime(row.EndedUtc.ToOffset(row.StartedOffset).DateTime) != row.StartedLocalDate ? " · 跨日，归开始日" : string.Empty)).ToArray();
        EmptyHistoryText.Visibility = _history.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryPageText.Text = $"第 {_historyPage + 1} / {Math.Max(1, (_history.Length + 49) / 50)} 页 · 每页50轮";
        UpdateControls();
    }

    private static string Duration(long ticks)
    {
        var duration = TimeSpan.FromTicks(ticks);
        return $"{(long)duration.TotalHours:00}:{duration.Minutes:00}:{duration.Seconds:00}";
    }
    private static string OutcomeLabel(FocusSessionOutcome outcome) => outcome switch
    { FocusSessionOutcome.Completed => "完成", FocusSessionOutcome.EarlyEnded => "提前结束", FocusSessionOutcome.Interrupted => "中断", _ => "未知" };
    private sealed record TaskRow(FocusTaskItem Task, string Label);
    private sealed record PresetRow(FocusPreset Preset, string Label);
}
