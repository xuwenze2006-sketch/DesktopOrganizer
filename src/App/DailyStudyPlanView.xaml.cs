using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DesktopOrganizer;

internal partial class DailyStudyPlanView : UserControl, IDisposable
{
    private readonly StudyDayCoordinator _study;
    private readonly FocusWorkspaceController _focus;
    private CancellationTokenSource? _request;
    private bool _buildingOffline;
    private bool _adjustingRequest;
    private StudyRecommendation? _shownNext;
    private DailyStudyPlan? _windowsBase;
    private DailyStudyPlan? _editorBase;
    private string? _editingId;
    private bool _editorDirty;
    private bool _rendering;
    private bool _disposed;
    private string? _message;
    private BlockRow[] _rows = [];
    private int _pastGeneration;
    internal Task PendingReview { get; private set; } = Task.CompletedTask;
    internal Task PendingOffline { get; private set; } = Task.CompletedTask;

    internal DailyStudyPlanView(StudyDayCoordinator study, FocusWorkspaceController focus)
    {
        _study = study;
        _focus = focus;
        _rendering = true;
        InitializeComponent();
        _rendering = false;
        _study.Changed += OnPlanChanged;
        Render();
    }

    private DailyStudyPlan Displayed => _study.Draft ?? _study.Current;
    private StudyBlock? Selected => (BlockList.SelectedItem as BlockRow)?.Block;

    internal void Activate() => Run(_study.RefreshDay);

    public void Dispose()
    {
        _disposed = true;
        _study.Changed -= OnPlanChanged;
        _request?.Cancel();
        _pastGeneration++;
    }

    private void OnPlanChanged()
    {
        if (_disposed) return;
        if (Dispatcher.CheckAccess()) Render();
        else _ = Dispatcher.BeginInvoke(new Action(Render));
    }

    private void Render()
    {
        if (_disposed) return;
        var plan = Displayed;
        var draft = _study.Draft is not null;
        _rendering = true;
        try
        {
            PlanHeading.Text = plan.Date.ToString("M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"));
            ReminderToggle.IsChecked = _study.RemindersEnabled;
            RequestLabel.Text = _study.PendingQuestion ?? (_adjustingRequest ? "想怎样调整今天的计划？" : "今天什么时候有空，想先做什么？");
            GenerateButton.Content = _study.PendingQuestion is null ? "生成计划" : "补充并生成";
            PlanKind.Text = draft ? "草稿 · 可编辑" : plan.Revision == 0 ? "尚未安排" : "已应用";
            string windows = string.Join("，", plan.Windows.Select(w => $"{Clock(w.StartMinute)}-{Clock(w.EndMinute)}"));
            if (_windowsBase is null && WindowsBox.Text != windows) WindowsBox.Text = windows;
            WindowsSummary.Text = windows.Replace('-', '–');
            TimelineHeading.Text = plan.Windows.Length > 0 && plan.Windows.All(w => w.StartMinute >= 18 * 60) ? "晚间安排" : "今日安排";
            ReloadWindowsButton.IsEnabled = _windowsBase is not null;
            RefreshTimeline(plan, draft ? null : _study.Recommendation.Block);
            if (draft)
            {
                int restCount = plan.Blocks.Count(b => b.IsBreak);
                HeroLabel.Text = "计划草稿";
                NextBlockText.Text = $"{plan.Blocks.Length - restCount} 段学习 · {restCount} 次休息";
                HeroDetail.Text = plan.Assumption is { } note ? $"时间建议  {note}" : "可先核对时间轴，或选中时段进行编辑。";
            }

            UnscheduledText.Text = string.Join("、", plan.Unscheduled);
            if (UnscheduledText.Text.Length > 0) UnscheduledText.Text = "待安排  " + UnscheduledText.Text;
            UnscheduledText.Visibility = plan.Unscheduled.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var changes = draft ? _study.DescribeChanges() : [];
            ChangesText.Text = string.Join(Environment.NewLine, changes);
            ChangesPanel.Visibility = changes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            DiscardButton.Visibility = draft ? Visibility.Visible : Visibility.Collapsed;
            DiscardButton.IsEnabled = _request is null && !_buildingOffline;
            CancelQuestionButton.Visibility = _request is null && _study.PendingQuestion is not null ? Visibility.Visible : Visibility.Collapsed;
            CancelRequestButton.Visibility = _request is null ? Visibility.Collapsed : Visibility.Visible;
            OfflineButton.IsEnabled = _request is null && !_buildingOffline;
            bool conflict = (_windowsBase is not null && !SamePlan(_windowsBase, plan))
                || (_editorBase is not null && _editorDirty && !SamePlan(_editorBase, plan));
            StatusText.Text = _message ?? _study.Error ?? (conflict ? "草稿已更新。手动输入已保留，请核对当前安排。" : _study.ReminderWarning ?? "");
            StatusText.Visibility = StatusText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateActions();
        }
        finally { _rendering = false; }
    }

    private void RefreshTimeline(DailyStudyPlan plan, StudyBlock? next)
    {
        var rows = plan.Blocks.OrderBy(b => b.StartMinute).Select((b, i) =>
            new BlockRow(b, b.Id == next?.Id, i == 0, i == plan.Blocks.Length - 1)).ToArray();
        if (_rows.SequenceEqual(rows)) return;
        var id = Selected?.Id;
        _rows = rows;
        BlockList.ItemsSource = rows;
        BlockList.SelectedItem = rows.FirstOrDefault(r => r.Block.Id == id);
    }

    private void UpdateActions()
    {
        bool movable = Selected is { } block && !_study.IsLocked(block.Id);
        EditButton.IsEnabled = RemoveButton.IsEnabled = movable;
        int index = BlockList.SelectedIndex;
        EarlierButton.IsEnabled = movable && index > 0 && !_rows[index - 1].Locked;
        LaterButton.IsEnabled = movable && index >= 0 && index + 1 < _rows.Length && !_rows[index + 1].Locked;
        RefreshStartActions();
    }

    internal void RefreshStartActions()
    {
        if (_disposed) return;
        var recommendation = _study.Recommendation;
        var next = recommendation.Block;
        bool idle = _request is null && !_buildingOffline;
        bool hasPlan = _study.Draft is not null || _study.Current.Revision > 0;
        bool compose = !hasPlan || _adjustingRequest || _study.PendingQuestion is not null || _request is not null;
        bool apply = !compose && _study.Draft is not null;
        bool showStart = !compose && _study.Draft is null;
        bool fieldsSaved = _windowsBase is null && !_editorDirty;
        bool canStart = idle && fieldsSaved && _study.CanStartPlannedBlock;
        AdoptButton.Visibility = apply ? Visibility.Visible : Visibility.Collapsed;
        RequestEditor.Visibility = compose ? Visibility.Visible : Visibility.Collapsed;
        HeroSummary.Visibility = compose ? Visibility.Collapsed : Visibility.Visible;
        StartNextButton.Visibility = showStart ? Visibility.Visible : Visibility.Collapsed;
        RegenerateButton.Visibility = hasPlan && _request is null && _study.PendingQuestion is null ? Visibility.Visible : Visibility.Collapsed;
        RegenerateButton.Content = _adjustingRequest ? "收起调整" : "调整计划";
        GenerateButton.Visibility = _request is null && compose ? Visibility.Visible : Visibility.Collapsed;
        GenerateButton.IsEnabled = RegenerateButton.IsEnabled = idle && fieldsSaved;
        AdoptButton.IsEnabled = apply && idle && fieldsSaved;
        StartNextButton.IsEnabled = showStart && next is not null && recommendation.Minutes > 0 && canStart;
        StartButton.IsEnabled = canStart && Selected is { } selected && !selected.HasStarted;
        var previousBlock = _shownNext?.Block;
        _shownNext = recommendation;
        if (previousBlock != next && !_rendering && _study.Draft is null) RefreshTimeline(_study.Current, next);
        if (showStart) ShowCurrentOrNext(recommendation);
    }

    private void ShowCurrentOrNext(StudyRecommendation recommendation)
    {
        var clock = _focus.Countdown;
        if (clock.State is FocusCountdownState.Running or FocusCountdownState.Paused)
        {
            bool paused = clock.State == FocusCountdownState.Paused;
            HeroLabel.Text = paused ? "计时已暂停" : clock.IsBreak ? "正在休息" : "正在专注";
            NextBlockText.Text = clock.IsBreak ? "休息" : _focus.Active?.PlanBlockTitle ?? _focus.Active?.TaskTitle ?? "自由专注";
            HeroDetail.Text = $"剩余 {clock.DisplayTime}";
            StartNextButton.Content = paused ? "已暂停" : "计时中";
        }
        else if (recommendation.Block is { } next)
        {
            HeroLabel.Text = recommendation.IsCurrent ? "当前时段" : "下一项";
            NextBlockText.Text = next.Title;
            HeroDetail.Text = $"计划 {Clock(next.StartMinute)}–{Clock(next.StartMinute + next.Minutes)} · {StudyRecommendationText.StartDuration(recommendation)}";
            StartNextButton.Content = "开始下一项";
        }
        else
        {
            HeroLabel.Text = "今日计划";
            NextBlockText.Text = "暂无待开始的时段";
            HeroDetail.Text = recommendation.MissedStudyCount > 0
                ? $"有 {recommendation.MissedStudyCount} 段学习已错过，可在时间轴选中补学。"
                : "可调整计划或添加时段。";
            StartNextButton.Content = "暂无下一项";
        }
    }

    private void AdjustPlan_Click(object sender, RoutedEventArgs e)
    {
        _adjustingRequest = !_adjustingRequest;
        _message = null;
        Render();
        if (_adjustingRequest) RequestBox.Focus();
    }

    private void ReminderToggle_Click(object sender, RoutedEventArgs e) =>
        Run(() => _study.SetRemindersEnabled(ReminderToggle.IsChecked == true));

    private void PrimaryAction_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // A double-click on the changing button must not also confirm or start the plan.
        if (e.ClickCount > 1) e.Handled = true;
    }

    private void Run(Action action)
    {
        try { _message = null; action(); }
        catch (Exception ex) { _message = ex.Message; }
        Render();
    }

    private static bool SamePlan(DailyStudyPlan a, DailyStudyPlan b) =>
        ReferenceEquals(a, b) || (a.Date == b.Date && a.Revision == b.Revision &&
            a.Windows.SequenceEqual(b.Windows) && a.Blocks.SequenceEqual(b.Blocks) &&
            a.Unscheduled.SequenceEqual(b.Unscheduled, StringComparer.Ordinal));

    private void CheckBase(DailyStudyPlan? baseline)
    {
        _study.RefreshDay();
        if (baseline is not null && !SamePlan(baseline, Displayed))
            throw new InvalidOperationException("计划已更新。请还原时段输入，或收起后重新编辑当前安排。");
    }

    private void CheckPendingFields()
    {
        if (_windowsBase is not null || _editorDirty)
            throw new InvalidOperationException("请先更新可用时段或保存编辑中的安排。");
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_request is not null || _buildingOffline) return;
        using var request = new CancellationTokenSource();
        string prompt = RequestBox.Text.Trim();
        _request = request;
        try
        {
            CheckPendingFields();
            if (prompt.Length == 0) throw new ArgumentException("请告诉我可用的时间或需要调整的内容。");
            _message = null;
            Render();
            await _study.GenerateAsync(prompt, request.Token);
            if (!_disposed && ReferenceEquals(request, _request)) ShowGeneratedDraft();
        }
        catch (OperationCanceledException) { if (ReferenceEquals(request, _request)) _message = "已取消生成。"; }
        catch (StudyPlanQuestionException)
        {
            if (!_disposed && ReferenceEquals(request, _request) && RequestBox.Text.Trim() == prompt)
            {
                RequestBox.Clear();
                RequestBox.Focus();
            }
        }
        catch (Exception ex) { if (ReferenceEquals(request, _request)) _message = ex.Message; }
        finally
        {
            if (ReferenceEquals(request, _request)) { _request = null; Render(); }
        }
    }

    private void CancelRequest_Click(object sender, RoutedEventArgs e) => _request?.Cancel();
    private void CancelQuestion_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        _adjustingRequest = false;
        _study.CancelQuestion();
    });
    private void Request_Changed(object sender, TextChangedEventArgs e)
    {
        if (_rendering || _disposed) return;
        _study.InvalidatePendingProposal();
    }

    private void Windows_Changed(object sender, TextChangedEventArgs e)
    {
        if (_rendering || _disposed) return;
        _windowsBase ??= Displayed;
        _study.InvalidatePendingProposal();
        ReloadWindowsButton.IsEnabled = true;
        UpdateActions();
    }

    private void SetWindows_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckBase(_windowsBase);
        if (_editorDirty) throw new InvalidOperationException("请先保存编辑中的安排或收起编辑。");
        SaveEditedDraft(Displayed with { Windows = ParseWindows(WindowsBox.Text), Assumption = null });
        _windowsBase = null;
    });

    private void Offline_Click(object sender, RoutedEventArgs e) => PendingOffline = BuildOfflineAsync();

    private async Task BuildOfflineAsync()
    {
        if (!OfflineButton.IsEnabled) return;
        _buildingOffline = true;
        Render();
        try
        {
            _message = null;
            CheckBase(_windowsBase);
            if (_editorDirty) throw new InvalidOperationException("请先保存编辑中的安排或收起编辑。");
            string input = WindowsBox.Text;
            var editor = _editorBase;
            await _study.BuildOfflineAsync(ParseWindows(input));
            if (_disposed) return;
            if (WindowsBox.Text == input) _windowsBase = null;
            if (!_editorDirty && ReferenceEquals(editor, _editorBase)) HideEditor();
            ShowGeneratedDraft();
        }
        catch (Exception ex) { _message = ex.Message; }
        finally
        {
            _buildingOffline = false;
            Render();
        }
    }

    private void ShowGeneratedDraft()
    {
        _adjustingRequest = false;
        ChangesPanel.IsExpanded = true;
        TimelineScroll.ScrollToTop();
    }

    private void ReloadWindows_Click(object sender, RoutedEventArgs e) => Run(() => _windowsBase = null);

    internal static StudyWindow[] ParseWindows(string input)
    {
        var pairs = input.Split([',', '，', ';', '；', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (pairs.Length == 0) throw new ArgumentException("请至少填写一段可用时间。");
        var windows = new List<StudyWindow>();
        foreach (string pair in pairs)
        {
            var parts = pair.Split(['-', '–', '—', '~', '～', '至'], StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !TryClock(parts[0], false, out int start) || !TryClock(parts[1], true, out int end) || start >= end)
                throw new ArgumentException("时段请按 09:00-11:30 填写，多个时段用逗号分隔。");
            windows.Add(new(start, end));
        }
        var sorted = windows.OrderBy(w => w.StartMinute).ToArray();
        if (sorted.Skip(1).Where((w, index) => w.StartMinute < sorted[index].EndMinute).Any())
            throw new ArgumentException("可用时段发生重叠，请调整起止时间。");
        return sorted;
    }

    private static bool TryClock(string text, bool allowEndOfDay, out int value)
    {
        value = 0;
        if (allowEndOfDay && text == "24:00") { value = 1440; return true; }
        if (!TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time)) return false;
        value = time.Hour * 60 + time.Minute;
        return true;
    }

    private static string Clock(int minute) => $"{minute / 60:00}:{minute % 60:00}";

    private void BlockList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_rendering) UpdateActions();
    }

    private void New_Click(object sender, RoutedEventArgs e) => Run(() => OpenEditor(null));
    private void Edit_Click(object sender, RoutedEventArgs e) => Run(() => OpenEditor(Selected));

    private void OpenEditor(StudyBlock? block)
    {
        CheckPendingFields();
        _study.RefreshDay();
        var plan = Displayed;
        if (plan.Windows.Length == 0)
        {
            WindowsEditor.IsExpanded = true;
            WindowsBox.Focus();
            throw new InvalidOperationException("请先填写并更新可用时段。");
        }
        if (block is not null && _study.IsLocked(block.Id)) throw new InvalidOperationException("该时段已经开始。");
        if (block is not null && !plan.Blocks.Contains(block)) throw new InvalidOperationException("安排已更新，请重新选择时段。");
        _rendering = true;
        try
        {
            _editingId = block?.Id;
            _editorBase = plan;
            _editorDirty = false;
            var taskChoices = _study.Tasks.Where(t => !t.IsCompleted).Select(t => new TaskChoice(t.Id, t.Title, t.EstimatedMinutes)).ToList();
            taskChoices.Insert(0, new(null, "临时安排", null));
            if (block?.TaskId is { } linked && taskChoices.All(t => t.Id != linked))
                taskChoices.Add(new(linked, block.Title, null));
            TaskBox.ItemsSource = taskChoices;
            TaskBox.SelectedItem = taskChoices.FirstOrDefault(t => t.Id == block?.TaskId);
            EditorHeading.Text = block is null ? "添加时段" : "编辑时段";
            TitleBox.Text = block?.Title ?? "";
            var (start, length) = FirstGap(plan);
            if (block is null && length == 0)
                throw new InvalidOperationException("可用时段已排满。请先延长可用时段或移出已有安排。");
            StartBox.Text = Clock(block?.StartMinute ?? start);
            MinutesBox.Text = (block?.Minutes ?? Math.Min(25, length)).ToString(CultureInfo.InvariantCulture);
            RestBox.IsChecked = block?.IsBreak == true;
            TaskBox.IsEnabled = RestBox.IsChecked != true;
            BlockEditor.Visibility = Visibility.Visible;
            BlockEditor.BringIntoView();
            TitleBox.Focus();
        }
        finally { _rendering = false; }
    }

    private static (int Start, int Minutes) FirstGap(DailyStudyPlan plan)
    {
        foreach (var window in plan.Windows.OrderBy(w => w.StartMinute))
        {
            int start = window.StartMinute;
            foreach (var block in plan.Blocks.Where(b => b.StartMinute >= window.StartMinute && b.StartMinute < window.EndMinute).OrderBy(b => b.StartMinute))
            {
                if (block.StartMinute > start) return (start, block.StartMinute - start);
                start = Math.Max(start, block.StartMinute + block.Minutes);
            }
            if (start < window.EndMinute) return (start, window.EndMinute - start);
        }
        return (plan.Windows[0].StartMinute, 0);
    }

    private void Task_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_rendering || TaskBox.SelectedItem is not TaskChoice choice) return;
        if (choice.Id is not null)
        {
            TitleBox.Text = choice.Title;
            if (choice.Estimate is int minutes) MinutesBox.Text = Math.Min(minutes, 180).ToString(CultureInfo.InvariantCulture);
        }
        MarkEdited();
    }

    private void Rest_Changed(object sender, RoutedEventArgs e)
    {
        if (_rendering) return;
        TaskBox.IsEnabled = RestBox.IsChecked != true;
        if (RestBox.IsChecked == true)
        {
            TaskBox.SelectedIndex = 0;
            TitleBox.Text = "休息";
            MinutesBox.Text = "5";
        }
        MarkEdited();
    }

    private void Editor_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_rendering) MarkEdited();
    }

    private void MarkEdited()
    {
        _editorDirty = true;
        _study.InvalidatePendingProposal();
        UpdateActions();
    }

    private void SaveBlock_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckBase(_editorBase);
        if (_windowsBase is not null) throw new InvalidOperationException("请先更新可用时段或还原输入。");
        string title = TitleBox.Text.Trim();
        if (title.Length == 0) throw new ArgumentException("请输入安排名称。");
        if (!TryClock(StartBox.Text, false, out int start) || !int.TryParse(MinutesBox.Text, out int minutes) || minutes is < 1 or > 180)
            throw new ArgumentException("请输入有效的开始时间和 1–180 分钟的时长。");
        var plan = Displayed;
        if (_editingId is not null && _study.IsLocked(_editingId)) throw new InvalidOperationException("该时段已经开始。");
        var updated = new StudyBlock(_editingId ?? Guid.NewGuid().ToString("N"), title, start, minutes, RestBox.IsChecked == true,
            RestBox.IsChecked == true ? null : (TaskBox.SelectedItem as TaskChoice)?.Id);
        var blocks = plan.Blocks.Where(b => b.Id != updated.Id).Append(updated).OrderBy(b => b.StartMinute).ToArray();
        SaveEditedDraft(plan with { Blocks = blocks, Unscheduled = plan.Unscheduled.Where(t => t != title).ToArray() });
        HideEditor();
        BlockList.SelectedItem = _rows.FirstOrDefault(r => r.Block.Id == updated.Id);
    });

    private void CloseEditor_Click(object sender, RoutedEventArgs e) => Run(HideEditor);
    private void HideEditor()
    {
        BlockEditor.Visibility = Visibility.Collapsed;
        _editorBase = null;
        _editingId = null;
        _editorDirty = false;
    }

    private void Remove_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckPendingFields();
        CheckBase(null);
        var plan = Displayed;
        if (Selected is not { } selected || _study.IsLocked(selected.Id)) return;
        var backlog = selected.IsBreak ? plan.Unscheduled : plan.Unscheduled.Append(selected.Title).Distinct().ToArray();
        SaveEditedDraft(plan with { Blocks = plan.Blocks.Where(b => b.Id != selected.Id).ToArray(), Unscheduled = backlog });
        HideEditor();
    });

    private void Earlier_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Later_Click(object sender, RoutedEventArgs e) => Move(1);
    private void Move(int direction) => Run(() =>
    {
        CheckPendingFields();
        CheckBase(null);
        var plan = Displayed;
        int index = BlockList.SelectedIndex;
        int target = index + direction;
        var blocks = plan.Blocks.OrderBy(b => b.StartMinute).ToArray();
        if (index < 0 || target < 0 || target >= blocks.Length || _study.IsLocked(blocks[index].Id) || _study.IsLocked(blocks[target].Id)) return;
        int firstIndex = Math.Min(index, target);
        var first = blocks[firstIndex];
        var second = blocks[firstIndex + 1];
        bool sameWindow = plan.Windows.Any(w => w.StartMinute <= first.StartMinute &&
            second.StartMinute + second.Minutes <= w.EndMinute);
        int secondStart = sameWindow ? second.StartMinute + second.Minutes - first.Minutes : second.StartMinute;
        blocks[firstIndex] = second with { StartMinute = first.StartMinute };
        blocks[firstIndex + 1] = first with { StartMinute = secondStart };
        SaveEditedDraft(plan with { Blocks = blocks });
        HideEditor();
    });

    private void SaveEditedDraft(DailyStudyPlan plan)
    {
        _study.ReplaceDraft(plan);
        _adjustingRequest = false;
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckPendingFields();
        CheckBase(null);
        if (_study.Draft is not null || Selected is not { } block) return;
        if (!_study.StartBlock(block.Id)) throw new InvalidOperationException(_study.Error ?? "当前无法开始，请先结束正在进行的计时。");
    });

    private void StartNext_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckPendingFields();
        var shown = _shownNext;
        CheckBase(null);
        if (shown?.Block is null || _study.Draft is not null) return;
        if (!_study.StartRecommended(shown, allowEarlyStart: true)) _message = _study.Error ?? "当前无法开始，请核对更新后的时段。";
    });

    private void Adopt_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        CheckPendingFields();
        _study.Adopt();
        _adjustingRequest = false;
        HideEditor();
    });

    private void Discard_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        _study.Discard();
        _adjustingRequest = false;
        _windowsBase = null;
        HideEditor();
    });

    private void ReloadPlan_Click(object sender, RoutedEventArgs e)
    {
        if (_study.Draft is not null || _windowsBase is not null || _editorDirty || _request is not null || !PendingOffline.IsCompleted)
        {
            ConfirmReloadPanel.Visibility = Visibility.Visible;
            KeepDraftButton.Focus();
            return;
        }
        ReloadSaved();
    }

    private void ConfirmReload_Click(object sender, RoutedEventArgs e) => ReloadSaved();

    private void KeepDraft_Click(object sender, RoutedEventArgs e)
    {
        ConfirmReloadPanel.Visibility = Visibility.Collapsed;
        ReloadPlanButton.Focus();
    }

    private void ReloadSaved() => Run(() =>
    {
        ConfirmReloadPanel.Visibility = Visibility.Collapsed;
        var pending = _request;
        _request = null;
        pending?.Cancel();
        _study.ReloadSaved();
        if (_study.Error is not null) return;
        _adjustingRequest = false;
        _windowsBase = null;
        HideEditor();
    });

    private void PastPlan_Expanded(object sender, RoutedEventArgs e)
    {
        if (_rendering || _disposed) return;
        DateTime yesterday = _study.Current.Date.AddDays(-1).ToDateTime(TimeOnly.MinValue);
        PastDate.DisplayDateEnd = yesterday;
        PastDate.SelectedDate ??= yesterday;
        PendingReview = ReviewAsync();
    }

    private void ReadPast_Click(object sender, RoutedEventArgs e) => PendingReview = ReviewAsync();

    private async Task ReviewAsync()
    {
        int generation = ++_pastGeneration;
        try
        {
            _study.RefreshDay();
            if (PastDate.SelectedDate is not { } chosen || DateOnly.FromDateTime(chosen) >= _study.Current.Date)
                throw new ArgumentException("请选择今天之前的日期。");
            var date = DateOnly.FromDateTime(chosen);
            var plan = _study.ReadSavedPlan(date);
            var rows = new List<FocusSessionRecord>();
            PastSummary.Text = "正在读取…";
            PastDetails.Text = "";
            while (true)
            {
                var page = await _focus.ReadHistoryAsync(date, date, rows.Count, 50);
                if (_disposed || generation != _pastGeneration) return;
                rows.AddRange(page.Rows);
                if (page.Rows.Length == 0 || rows.Count >= page.Total) break;
            }
            var byBlock = rows.Where(r => r.PlanBlockId is not null)
                .ToLookup(r => r.PlanBlockId!, StringComparer.Ordinal);
            int plannedMinutes = plan.Blocks.Where(b => !b.IsBreak).Sum(b => b.Minutes);
            PastSummary.Text = $"{date:yyyy-MM-dd} · 计划学习 {plannedMinutes} 分钟 · 当日实际专注 {Duration(rows.Sum(r => r.FocusedTicks))}";
            var details = new List<string>();
            foreach (var block in plan.Blocks.OrderBy(b => b.StartMinute))
            {
                var sessions = byBlock[block.Id];
                string actual = block.IsBreak ? "休息" : sessions.Any() ? "实际 " + Duration(sessions.Sum(r => r.FocusedTicks)) :
                    block.StartPending ? "暂无已确认的启动记录" : block.HasStarted ? "已开始，暂无结算记录" : "未开始";
                details.Add($"{Clock(block.StartMinute)}–{Clock(block.StartMinute + block.Minutes)}  {block.Title} · {actual}");
            }
            if (details.Count == 0) details.Add("当天没有已采用的学习时段。");
            if (plan.Unscheduled.Length > 0) details.Add("待安排  " + string.Join("、", plan.Unscheduled));
            PastDetails.Text = string.Join(Environment.NewLine, details);
        }
        catch (Exception ex)
        {
            if (_disposed || generation != _pastGeneration) return;
            PastSummary.Text = ex.Message;
            PastDetails.Text = "";
        }
    }

    private static string Duration(long ticks)
    {
        var duration = TimeSpan.FromTicks(ticks);
        return $"{(int)duration.TotalMinutes} 分 {duration.Seconds} 秒";
    }

    private sealed record TaskChoice(string? Id, string Title, int? Estimate);
    private sealed record BlockRow(StudyBlock Block, bool IsNext, bool IsFirst, bool IsLast)
    {
        public bool Locked => Block.HasStarted;
        public bool IsBreak => Block.IsBreak;
        public string StartTime => Clock(Block.StartMinute);
        public string Range => $"{StartTime}–{Clock(Block.StartMinute + Block.Minutes)}";
        public string Title => Block.Title;
        public string Detail => (Locked ? "已开始 · " : "") + $"{Block.Minutes} 分钟";
    }
}
