using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusWorkbenchWindowTests
{
    [STATestMethod]
    public void TodayPlan_GenerateApplyAndStartNextShareTheSameClickPosition()
    {
        using var test = new WorkbenchTest(withPlan: true);
        var window = test.Window;
        window.NewTaskBox.Text = "英语听力";
        test.Click(window.AddTaskButton);
        window.NewTaskBox.Text = "英语阅读";
        test.Click(window.AddTaskButton);
        window.OpenTodayPlan();
        var view = (DailyStudyPlanView)window.TodayPlanTab.Content;
        var study = test.Study!;

        Rect ActionBounds(Button button)
        {
            Rect bounds = Rect.Empty;
            Layout(window, new Size(780, 560), 1, root =>
                bounds = button.TransformToAncestor(root).TransformBounds(new Rect(button.RenderSize)));
            return bounds;
        }

        view.RequestBox.Text = "19:00-20:30，先做英语听力";
        var generate = ActionBounds(view.GenerateButton);
        var clickPosition = new Point(generate.Left + generate.Width / 2, generate.Top + generate.Height / 2);
        test.Click(view.GenerateButton);
        var draft = study.Draft;
        Assert.IsNotNull(draft);
        Assert.IsEmpty(study.Current.Blocks);
        Assert.IsTrue(draft.Blocks.Count(b => !b.IsBreak) >= 2);
        Assert.IsTrue(ActionBounds(view.AdoptButton).Contains(clickPosition), "在生成按钮的位置就能应用草稿。");
        Assert.AreEqual("应用计划", view.AdoptButton.Content);
        var next = view.FindName("StartNextButton") as Button;
        var regenerate = view.FindName("RegenerateButton") as Button;
        Assert.IsNotNull(next);
        Assert.IsNotNull(regenerate);
        Assert.AreEqual(Visibility.Collapsed, view.GenerateButton.Visibility);
        Assert.AreEqual(Visibility.Visible, view.AdoptButton.Visibility);
        Assert.AreEqual(Visibility.Collapsed, next.Visibility);
        Assert.AreEqual(Visibility.Visible, regenerate.Visibility);
        Assert.IsTrue(regenerate.IsEnabled);
        test.Click(view.AdoptButton);
        Assert.IsNull(study.Draft);
        CollectionAssert.AreEqual(draft.Blocks, study.Current.Blocks);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);

        view.BlockList.SelectedIndex = -1;
        Assert.IsTrue(ActionBounds(next).Contains(clickPosition), "应用后在同一位置就能开始下一项。");
        Assert.AreEqual(Visibility.Collapsed, view.GenerateButton.Visibility);
        Assert.AreEqual(Visibility.Collapsed, view.AdoptButton.Visibility);
        Assert.AreEqual(Visibility.Visible, next.Visibility);
        Assert.AreEqual(Visibility.Visible, regenerate.Visibility);
        Assert.IsTrue(regenerate.IsEnabled);
        Layout(window, new Size(600, 420), 1, root => Inside(next, root));
        test.Click(next);
        Assert.AreEqual(study.Current.Blocks[0].Id, test.Controller.Active!.PlanBlockId);
        Assert.IsTrue(study.Current.Blocks[0].HasStarted);
        Assert.AreEqual("正在专注", view.HeroLabel.Text);
        Assert.AreEqual(study.Current.Blocks[0].Title, view.NextBlockText.Text);
        Assert.IsFalse(next.IsEnabled && next.Visibility == Visibility.Visible, "计时中不能再开始下一项。");
        Assert.IsTrue(draft.Blocks.Skip(1).SequenceEqual(study.Current.Blocks.Skip(1)));
    }

    [STATestMethod]
    public void TodayPlan_StaleUpcomingButtonShowsCurrentDurationBeforeStarting()
    {
        using var test = new WorkbenchTest(withPlan: true);
        test.Window.OpenTodayPlan();
        var view = (DailyStudyPlanView)test.Window.TodayPlanTab.Content;
        var study = test.Study!;
        study.ReplaceDraft(study.Current with
        {
            Windows = [new(510, 535)],
            Blocks = [new("read", "读文献", 510, 25)]
        });
        test.Click(view.AdoptButton);
        Assert.AreEqual("下一项", view.HeroLabel.Text);

        test.Clock.Advance(TimeSpan.FromMinutes(35) + TimeSpan.FromSeconds(15));
        test.Click(view.StartNextButton);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
        Assert.AreEqual("当前时段", view.HeroLabel.Text);
        StringAssert.Contains(view.HeroDetail.Text, "剩余 19 分钟");
        test.Click(view.StartNextButton);
        Assert.AreEqual("read", test.Controller.Active!.PlanBlockId);
        Assert.AreEqual(TimeSpan.FromMinutes(19), test.Controller.Countdown.Duration);
    }

    [STATestMethod]
    public void TodayPlan_LastPartialMinuteCannotStartButMissedBlockCanBeSelectedForFullReview()
    {
        using var test = new WorkbenchTest(withPlan: true);
        test.Window.OpenTodayPlan();
        var view = (DailyStudyPlanView)test.Window.TodayPlanTab.Content;
        var study = test.Study!;
        study.ReplaceDraft(study.Current with
        {
            Windows = [new(480, 505)],
            Blocks = [new("practice", "做练习", 480, 25)]
        });
        test.Click(view.AdoptButton);
        test.Clock.Advance(TimeSpan.FromMinutes(24) + TimeSpan.FromSeconds(1));
        view.RefreshStartActions();
        StringAssert.Contains(view.HeroDetail.Text, "不足 1 分钟");
        Assert.IsFalse(view.StartNextButton.IsEnabled);

        test.Clock.Advance(TimeSpan.FromMinutes(1));
        view.RefreshStartActions();
        StringAssert.Contains(view.HeroDetail.Text, "1 段学习已错过");
        view.BlockList.SelectedIndex = 0;
        test.Click(view.StartButton);
        Assert.AreEqual("practice", test.Controller.Active!.PlanBlockId);
        Assert.AreEqual(TimeSpan.FromMinutes(25), test.Controller.Countdown.Duration);
    }

    [STATestMethod]
    public void TodayPlan_LongTimelineScrollsAsOneListAndKeepsTheNextActionInPlace()
    {
        using var test = new WorkbenchTest(withPlan: true);
        var window = test.Window;
        window.OpenTodayPlan();
        var view = (DailyStudyPlanView)window.TodayPlanTab.Content;
        var study = test.Study!;
        var blocks = Enumerable.Range(0, 10).SelectMany(i => new StudyBlock[]
        {
            new($"study-{i}", $"英语听力第 {i + 1} 节", 540 + 30 * i, 25),
            new($"break-{i}", "休息", 565 + 30 * i, 5, true)
        }).ToArray();
        study.ReplaceDraft(study.Current with { Windows = [new(540, 840)], Blocks = blocks });
        test.Click(view.AdoptButton);

        Layout(window, new Size(600, 420), 1, root =>
        {
            var scroll = view.FindName("TimelineScroll") as ScrollViewer;
            Assert.IsNotNull(scroll);
            Assert.AreEqual(Visibility.Collapsed, window.CurrentTargetText.Visibility);
            Assert.IsTrue(scroll.ScrollableHeight > 0 && scroll.ViewportHeight > 0);
            var first = (ListBoxItem)view.BlockList.ItemContainerGenerator.ContainerFromIndex(0);
            var rest = (ListBoxItem)view.BlockList.ItemContainerGenerator.ContainerFromIndex(1);
            Assert.IsTrue(first.ActualHeight > rest.ActualHeight && rest.ActualHeight > 0, "休息段应更紧凑。");
            var owners = new List<ScrollViewer>();
            for (DependencyObject? node = first; node is not null; node = VisualTreeHelper.GetParent(node))
                if (node is ScrollViewer owner) owners.Add(owner);
            CollectionAssert.AreEqual(new[] { scroll }, owners, "鼠标在时段上时只应有一个滚动区域。");

            var primary = view.StartNextButton;
            Inside(primary, root);
            var buttonTop = primary.TranslatePoint(new Point(), root);
            double firstTop = first.TranslatePoint(new Point(), root).Y;
            scroll.ScrollToBottom();
            root.UpdateLayout();
            Assert.IsTrue(scroll.VerticalOffset > 0 && first.TranslatePoint(new Point(), root).Y < firstTop);
            Assert.AreEqual(buttonTop, primary.TranslatePoint(new Point(), root));
            Inside(primary, root);
            view.BlockList.SelectedIndex = blocks.Length - 1;
            Assert.IsTrue(view.EditButton.IsEnabled, "滚动后的休息段仍能选中并编辑。");
            view.BlockList.SelectedIndex = -1;
            scroll.ScrollToTop();
            root.UpdateLayout();
        });
    }

    [STATestMethod]
    public void TodayPlan_AdjustOpensInputAndKeepsTheAdoptedPlanUntilExplicitApply()
    {
        using var test = new WorkbenchTest(withPlan: true);
        var window = test.Window;
        window.NewTaskBox.Text = "英语听力";
        test.Click(window.AddTaskButton);
        window.OpenTodayPlan();
        var view = (DailyStudyPlanView)window.TodayPlanTab.Content;
        var study = test.Study!;
        view.RequestBox.Text = "19:00-20:00，学英语听力";
        test.Click(view.GenerateButton);
        test.Click(view.AdoptButton);
        var saved = study.Current;
        var input = view.FindName("RequestEditor") as FrameworkElement;
        Assert.IsNotNull(input);
        Assert.AreEqual(Visibility.Collapsed, input.Visibility);
        Assert.AreEqual("调整计划", view.RegenerateButton.Content);
        test.Click(view.RegenerateButton);
        Assert.AreEqual(Visibility.Visible, input.Visibility);
        Assert.AreEqual(Visibility.Visible, view.GenerateButton.Visibility);
        Assert.IsNull(study.Draft, "打开输入框不应触发排程。");
        Assert.AreSame(saved, study.Current);

        test.Click(view.RegenerateButton);
        Assert.AreEqual(Visibility.Collapsed, input.Visibility);
        Assert.AreEqual(Visibility.Visible, view.StartNextButton.Visibility);
        Assert.AreSame(saved, study.Current);
        test.Click(view.RegenerateButton);
        view.RequestBox.Text = "20:00-21:00，学英语听力";
        test.Click(view.GenerateButton);
        Assert.AreSame(saved, study.Current);
        Assert.AreEqual(1200, study.Draft!.Windows.Single().StartMinute);
        test.Click(view.AdoptButton);
        Assert.IsNull(study.Draft);
        Assert.AreEqual(1200, study.Current.Windows.Single().StartMinute);
        Assert.AreEqual(Visibility.Collapsed, input.Visibility);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
    }

    [STATestMethod]
    public void TodayPlan_EditsTwoWindowsAndTemporaryBlocksInSharedDraftBeforeAdoption()
    {
        using var test = new WorkbenchTest(withPlan: true);
        var window = test.Window;
        window.OpenTodayPlan();
        var view = (DailyStudyPlanView)window.TodayPlanTab.Content;
        Assert.AreSame(window.TodayPlanTab, window.WorkbenchTabs.SelectedItem);
        view.WindowsBox.Text = "18:00-18:30，19:00-19:30";
        test.Click(view.SetWindowsButton);
        test.Click(view.NewButton);
        view.TitleBox.Text = "复习数学";
        view.StartBox.Text = "18:00";
        view.MinutesBox.Text = "20";
        test.Click(view.SaveBlockButton);
        var study = test.Study!;
        Assert.IsEmpty(study.Current.Blocks);
        Assert.AreEqual("复习数学", study.Draft!.Blocks.Single().Title);

        test.Click(view.NewButton);
        view.RestBox.IsChecked = true;
        view.StartBox.Text = "18:20";
        test.Click(view.SaveBlockButton);
        test.Click(view.AdoptButton);
        Assert.IsNull(study.Draft);
        Assert.AreEqual(2, study.Current.Blocks.Length);
        Assert.IsTrue(study.Current.Blocks[1].IsBreak);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);

        view.BlockList.SelectedIndex = 0;
        test.Click(view.StartButton);
        Assert.AreEqual(study.Current.Blocks[0].Id, test.Controller.Active!.PlanBlockId);
        Assert.IsFalse(view.EditButton.IsEnabled);
    }

    [STATestMethod]
    public void TodayPlan_RejectsConflictsAndKeepsUnappliedInputAfterAnotherEntryChangesDraft()
    {
        using var test = new WorkbenchTest(withPlan: true);
        test.Window.OpenTodayPlan();
        var view = (DailyStudyPlanView)test.Window.TodayPlanTab.Content;
        view.WindowsBox.Text = "20:00-21:00,20:45-21:30";
        test.Click(view.SetWindowsButton);
        Assert.IsNull(test.Study!.Draft);
        StringAssert.Contains(view.StatusText.Text, "重叠");
        view.WindowsBox.Text = "20:00-21:30";
        test.Click(view.SetWindowsButton);
        test.Click(view.NewButton);
        view.TitleBox.Text = "尚未保存";
        var external = test.Study.Draft! with { Blocks = [new("another", "桌宠草稿", 1200, 25)] };
        test.Study.ReplaceDraft(external);
        test.Click(view.SaveBlockButton);
        Assert.AreSame(external, test.Study.Draft);
        Assert.AreEqual("尚未保存", view.TitleBox.Text);
        StringAssert.Contains(view.StatusText.Text, "已更新");
    }

    [STATestMethod]
    public void TaskPlanningEditor_RejectsInvalidDraftThenPersistsOptionalFields()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.NewTaskBox.Text = "微积分";
        test.Click(window.AddTaskButton);
        window.TaskPriorityBox.SelectedIndex = 2;
        window.TaskEstimateBox.Text = "65";
        window.TaskDueBox.Text = "2026-20-01";
        test.Click(window.SaveTaskPlanningButton);
        Assert.IsNull(test.Controller.State.Tasks.Single().DueDate);
        Assert.AreEqual("2026-20-01", window.TaskDueBox.Text);
        window.TaskDueBox.Text = "2026-12-01";
        test.Click(window.SaveTaskPlanningButton);
        var saved = test.Controller.State.Tasks.Single();
        Assert.AreEqual(2, saved.Priority);
        Assert.AreEqual(new DateOnly(2026, 12, 1), saved.DueDate);
        Assert.AreEqual(65, saved.EstimatedMinutes);
    }

    [STATestMethod]
    public void ReloadingExternallyChangedPlan_OnlyReplacesDraftAndInputsAfterConfirmation()
    {
        var plans = new DailyStudyPlanStore(null);
        using var test = new WorkbenchTest(withPlan: true, plans: plans);
        test.Window.OpenTodayPlan();
        var view = (DailyStudyPlanView)test.Window.TodayPlanTab.Content;
        var study = test.Study!;
        view.WindowsBox.Text = "18:00-19:00";
        test.Click(view.SetWindowsButton);
        var draft = study.Draft!;
        view.WindowsBox.Text = "18:00-20:00";
        var external = plans.Save(study.Current with { Windows = [new(600, 660)] }, study.Current.Revision);

        test.Click(view.ReloadPlanButton);
        Assert.AreEqual(Visibility.Visible, view.ConfirmReloadPanel.Visibility);
        test.Click(view.KeepDraftButton);
        Assert.AreSame(draft, study.Draft);
        Assert.AreEqual("18:00-20:00", view.WindowsBox.Text);

        test.Click(view.ReloadPlanButton);
        test.Click(view.ConfirmReloadButton);
        Assert.IsNull(study.Draft);
        Assert.AreEqual(external.Revision, study.Current.Revision);
        Assert.AreEqual("10:00-11:00", view.WindowsBox.Text);
        Assert.AreEqual(Visibility.Collapsed, view.ConfirmReloadPanel.Visibility);
    }

    [STATestMethod]
    public void PastPlan_UsesActualRecordedSecondsByBlockAndKeepsTodayUntouched()
    {
        var history = new MemoryFocusWorkspaceStore();
        var plans = new DailyStudyPlanStore(null);
        var date = new DateOnly(2026, 10, 19);
        plans.Load(date);
        plans.Save(new(date, 0, [new(600, 675)], [
            new StudyBlock("started", "第一章", 600, 25) { HasStarted = true },
            new("rest", "歇一会儿", 625, 5, true),
            new("other", "第二章", 630, 20)], []), 0);
        var started = new DateTimeOffset(2026, 10, 19, 10, 0, 0, TimeSpan.Zero);
        var planned = new FocusSessionRecord("session1", null, null, started, date, TimeSpan.Zero,
            started.AddMinutes(5), 25, TimeSpan.FromMinutes(5).Ticks, FocusSessionOutcome.EarlyEnded)
            { PlanBlockId = "started", PlanBlockTitle = "第一章" };
        var free = planned with { Id = "session2", PlanBlockId = null, PlanBlockTitle = null, FocusedTicks = TimeSpan.FromMinutes(2).Ticks };
        history.AppendHistory([planned, free]);
        using var test = new WorkbenchTest(history, withPlan: true, plans: plans);
        test.Window.OpenTodayPlan();
        var view = (DailyStudyPlanView)test.Window.TodayPlanTab.Content;
        view.PastDate.SelectedDate = date.ToDateTime(TimeOnly.MinValue);
        test.Click(view.ReadPastButton);
        Wait(view.PendingReview);
        StringAssert.Contains(view.PastSummary.Text, "计划学习 45 分钟");
        StringAssert.Contains(view.PastSummary.Text, "实际专注 7 分 0 秒");
        StringAssert.Contains(view.PastDetails.Text, "第一章 · 实际 5 分 0 秒");
        StringAssert.Contains(view.PastDetails.Text, "第二章 · 未开始");
        Assert.AreEqual(0L, test.Study!.Current.Revision);
        Assert.IsNull(test.Study.Draft);
    }

    [STATestMethod]
    public void RealTaskButtons_ValidateDraftsSelectWithoutStartingAndCompleteReopenDelete()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.NewTaskBox.Text = "   ";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("   ", window.NewTaskBox.Text);
        Assert.AreEqual(Visibility.Visible, window.ErrorPanel.Visibility);
        window.NewTaskBox.Text = new string('长', 121);
        test.Click(window.AddTaskButton);
        Assert.AreEqual(0, test.Controller.State.Tasks.Length);
        window.NewTaskBox.Text = "  阅读一章  ";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("", window.NewTaskBox.Text);
        Assert.AreEqual("阅读一章", test.Controller.State.Tasks.Single().Title);
        test.Click(window.SelectTaskButton);
        Assert.AreEqual(test.Controller.State.Tasks.Single().Id, test.Controller.State.SelectedTaskId);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
        window.TaskNameBox.Text = "阅读两章";
        test.Click(window.RenameTaskButton);
        Assert.AreEqual("阅读两章", test.Controller.State.Tasks.Single().Title);
        test.Click(window.CompleteTaskButton);
        Assert.IsTrue(test.Controller.State.Tasks.Single().IsCompleted);
        Assert.IsNull(test.Controller.State.SelectedTaskId);
        test.Click(window.CompleteTaskButton);
        Assert.IsFalse(test.Controller.State.Tasks.Single().IsCompleted);
        window.HideCompletedCheck.IsChecked = true;
        test.Click(window.CompleteTaskButton);
        Assert.AreEqual(0, window.TaskList.Items.Count);
        window.HideCompletedCheck.IsChecked = false;
        window.TaskList.SelectedIndex = 0;
        test.Confirm = false;
        test.Click(window.DeleteTaskButton);
        Assert.AreEqual(1, test.Controller.State.Tasks.Length);
        test.Confirm = true;
        test.Click(window.DeleteTaskButton);
        Assert.AreEqual(0, test.Controller.State.Tasks.Length);
        Assert.AreEqual(Visibility.Visible, window.EmptyTasksText.Visibility);
    }

    [STATestMethod]
    public void FailedSaves_KeepAddRenamePresetDraftsAndSelectionForRetry()
    {
        var store = new TrackingStore();
        using var test = new WorkbenchTest(store);
        var window = test.Window;
        store.FailState = true;
        window.NewTaskBox.Text = "不能丢失的新任务";
        test.Click(window.AddTaskButton);
        Assert.AreEqual("不能丢失的新任务", window.NewTaskBox.Text);
        store.FailState = false;
        test.Click(window.AddTaskButton);
        object selected = window.TaskList.SelectedItem!;
        window.TaskNameBox.Text = "重命名草稿";
        store.FailState = true;
        test.Click(window.RenameTaskButton);
        Assert.AreSame(selected, window.TaskList.SelectedItem);
        Assert.AreEqual("重命名草稿", window.TaskNameBox.Text);
        Assert.AreEqual("不能丢失的新任务", test.Controller.State.Tasks.Single().Title);
        window.WorkbenchTabs.SelectedIndex = 2;
        window.PresetNameBox.Text = "方案草稿";
        window.PresetFocusBox.Text = "45";
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("方案草稿", window.PresetNameBox.Text);
        Assert.AreEqual("45", window.PresetFocusBox.Text);
        store.FailState = false;
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("方案草稿", test.Controller.State.Presets.Last().Name);
        test.Click(window.RetryButton);
        Assert.AreEqual(Visibility.Collapsed, window.ErrorPanel.Visibility);
    }

    [STATestMethod]
    public void RunningAndPausedFocus_LockCurrentTaskButBreakAllowsNextTarget()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.NewTaskBox.Text = "本轮";
        test.Click(window.AddTaskButton);
        test.Click(window.SelectTaskButton);
        test.Controller.Start(25, false);
        Assert.IsFalse(window.RenameTaskButton.IsEnabled);
        Assert.IsFalse(window.DeleteTaskButton.IsEnabled);
        Assert.IsFalse(window.SelectTaskButton.IsEnabled);
        Assert.IsFalse(window.FreeFocusButton.IsEnabled);
        test.Controller.PauseOrResume();
        Assert.IsFalse(window.CompleteTaskButton.IsEnabled);
        window.NewTaskBox.Text = "下轮";
        test.Click(window.AddTaskButton);
        Assert.IsTrue(window.RenameTaskButton.IsEnabled);
        Assert.IsFalse(window.SelectTaskButton.IsEnabled);
        test.Controller.Reset();
        test.Controller.Start(5, true);
        Assert.IsTrue(window.SelectTaskButton.IsEnabled);
        test.Click(window.SelectTaskButton);
        Assert.AreEqual("下轮", test.Controller.State.Tasks.Single(task => task.Id == test.Controller.State.SelectedTaskId).Title);
        Assert.IsNull(test.Controller.Active);
    }

    [STATestMethod]
    public void RealPresetButtons_KeepBuiltInsReadOnlyValidateSaveApplyAndDeleteWithoutStarting()
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        window.WorkbenchTabs.SelectedIndex = 2;
        Assert.AreEqual(2, window.PresetList.Items.Count);
        Assert.AreEqual(Enum.GetValues<FocusSoundKind>().Length, window.PresetFocusSoundSelector.Items.Count);
        Assert.IsFalse(window.SavePresetButton.IsEnabled);
        Assert.IsFalse(window.DeletePresetButton.IsEnabled);
        window.PresetNameBox.Text = new string('名', 61);
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual(2, window.PresetList.Items.Count);
        window.PresetNameBox.Text = "深度阅读";
        window.PresetFocusBox.Text = "0";
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual("0", window.PresetFocusBox.Text);
        window.PresetFocusBox.Text = "180";
        window.PresetRestBox.Text = "1";
        window.PresetFocusSoundSelector.SelectedValue = FocusSoundKind.WoodTap;
        window.PresetRestSoundSelector.SelectedValue = FocusSoundKind.Arpeggio;
        test.Click(window.SaveAsPresetButton);
        Assert.AreEqual(3, window.PresetList.Items.Count);
        Assert.IsTrue(window.SavePresetButton.IsEnabled);
        window.PresetNameBox.Text = "深度阅读修改";
        test.Click(window.SavePresetButton);
        test.Click(window.ApplyPresetButton);
        Assert.AreEqual(180, test.Controller.State.FocusMinutes);
        Assert.AreEqual(1, test.Controller.State.RestMinutes);
        Assert.AreEqual(FocusSoundKind.WoodTap, test.Controller.State.FocusSound);
        Assert.AreEqual(FocusSoundKind.Arpeggio, test.Controller.State.RestSound);
        Assert.AreEqual(FocusCountdownState.Idle, test.Controller.Countdown.State);
        test.Controller.Start(1, false);
        Assert.IsFalse(window.ApplyPresetButton.IsEnabled);
        Assert.IsFalse(window.SaveAsPresetButton.IsEnabled);
        Assert.IsFalse(window.DeletePresetButton.IsEnabled);
        test.Controller.Reset();
        test.Click(window.DeletePresetButton);
        Assert.AreEqual(2, test.Controller.State.Presets.Length);
    }

    [STATestMethod]
    public void History_ReadsAllPagesForTotalsKeepsSnapshotsAndDoesNotReadOnTimerUpdates()
    {
        var store = new TrackingStore();
        DateTimeOffset started = new(2026, 10, 24, 23, 59, 45, TimeSpan.Zero);
        store.Inner.AppendHistory(Enumerable.Range(0, 103).Select(index => new FocusSessionRecord(
            index.ToString(), "deleted", "已删除任务原始快照", started, new DateOnly(2026, 10, 24), TimeSpan.Zero,
            started.AddSeconds(30), 1, TimeSpan.FromSeconds(1).Ticks, (FocusSessionOutcome)(index % 3))).ToArray());
        using var test = new WorkbenchTest(store);
        var window = test.Window;
        window.HistoryRangeSelector.SelectedIndex = 2;
        window.WorkbenchTabs.SelectedIndex = 1;
        Wait(window.PendingHistory);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        StringAssert.Contains(window.HistorySummaryText.Text, "00:01:43");
        StringAssert.Contains(window.HistorySummaryText.Text, "完成 35 轮");
        StringAssert.Contains(window.TaskHistorySummaryText.Text, "已删除任务原始快照");
        StringAssert.Contains((string)window.HistoryList.Items[0], "跨日，归开始日");
        Assert.IsTrue(store.Reads >= 3);
        test.Click(window.NextHistoryButton);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        test.Click(window.NextHistoryButton);
        Assert.AreEqual(3, window.HistoryList.Items.Count);
        Assert.IsFalse(window.NextHistoryButton.IsEnabled);
        test.Click(window.PreviousHistoryButton);
        Assert.AreEqual(50, window.HistoryList.Items.Count);
        int reads = store.Reads;
        for (int i = 0; i < 10; i++) test.Controller.Refresh();
        Drain();
        Assert.AreEqual(reads, store.Reads, "普通计时通知不能反复读取全部历史。");
        store.FailHistory = true;
        test.Click(window.RefreshHistoryButton);
        Wait(window.PendingHistory);
        Assert.AreEqual(50, window.HistoryList.Items.Count, "失败应保留已显示记录和页码。");
        Assert.AreEqual(Visibility.Visible, window.ErrorPanel.Visibility);
        store.FailHistory = false;
        test.Click(window.RefreshHistoryButton);
        Wait(window.PendingHistory);
        Assert.AreEqual(Visibility.Collapsed, window.ErrorPanel.Visibility);
    }

    [STATestMethod]
    [DataRow(1d)]
    [DataRow(1.25d)]
    [DataRow(1.5d)]
    [DataRow(2d)]
    public void OffscreenLayout_EmptyAndLongContentKeepPrimaryActionsReachable(double scale)
    {
        using var test = new WorkbenchTest();
        var window = test.Window;
        foreach (Size size in new[] { new Size(600, 420), new Size(780, 560) })
        {
            Layout(window, size, scale, root =>
            {
                Assert.AreEqual(Visibility.Visible, window.EmptyTasksText.Visibility);
                Inside(window.AddTaskButton, root);
                Inside(window.SelectTaskButton, root);
                Inside(window.DeleteTaskButton, root);
            });
        }
        window.NewTaskBox.Text = new string('长', 120);
        test.Click(window.AddTaskButton);
        test.Click(window.SelectTaskButton);
        foreach (Size size in new[] { new Size(600, 420), new Size(780, 560) })
        {
            Layout(window, size, scale, root =>
            {
                Inside(window.CurrentTargetText, root);
                Inside(window.TaskList, root);
                Inside(window.TaskNameBox, root);
                Inside(window.CompleteTaskButton, root);
                Assert.IsTrue(window.TaskList.ActualHeight >= 25);
            });
            window.WorkbenchTabs.SelectedIndex = 1;
            Wait(window.PendingHistory);
            Layout(window, size, scale, root =>
            {
                Inside(window.RefreshHistoryButton, root);
                Inside(window.EmptyHistoryText, root);
                Inside(window.NextHistoryButton, root);
            });
            window.WorkbenchTabs.SelectedIndex = 2;
            window.PresetNameBox.Text = new string('方', 60);
            Layout(window, size, scale, root =>
            {
                Inside(window.PresetList, root);
                Inside(window.ApplyPresetButton, root);
                Inside(window.SaveAsPresetButton, root);
                Inside(window.DeletePresetButton, root);
            });
            window.WorkbenchTabs.SelectedIndex = 0;
        }
    }

    private static void Layout(Window window, Size size, double scale, Action<FrameworkElement> verify)
    {
        var root = (FrameworkElement)window.Content;
        root.Margin = new Thickness(0);
        using var source = new FocusCountdownUiTests.OffscreenSource(root);
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        var available = new Size(size.Width - 32, size.Height - 64);
        root.Measure(available);
        root.Arrange(new Rect(new Point(), available));
        root.UpdateLayout();
        Drain();
        verify(root);
        string? directory = Environment.GetEnvironmentVariable("DESKTOPORGANIZER_FOCUS_QA_DIR");
        if (directory is not null && scale == 1)
        {
            Directory.CreateDirectory(directory);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth,
                (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(directory,
                $"workbench-{((FocusWorkbenchWindow)window).WorkbenchTabs.SelectedIndex}-{size.Width}.png"));
            encoder.Save(output);
        }
    }
    private static void Inside(FrameworkElement element, FrameworkElement root)
    {
        Rect bounds = element.TransformToAncestor(root).TransformBounds(new Rect(element.RenderSize));
        Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0 && bounds.Left >= -0.1 && bounds.Top >= -0.1 &&
            bounds.Right <= root.ActualWidth + 0.1 && bounds.Bottom <= root.ActualHeight + 0.1,
            $"{element.Name}: {bounds}; available {root.RenderSize}");
    }
    private static void Drain() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    private static void Wait(Task task)
    {
        var timeout = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(10)) { Drain(); Thread.Sleep(1); }
        Assert.IsTrue(task.IsCompleted, "离线UI操作须在10秒内完成。");
        task.GetAwaiter().GetResult();
        Drain();
    }

    private sealed class WorkbenchTest : IDisposable
    {
        private readonly SynchronizationContext? _previous = SynchronizationContext.Current;
        public bool Confirm { get; set; } = true;
        public FocusWorkspaceController Controller { get; }
        public FocusWorkbenchWindow Window { get; }
        public StudyDayCoordinator? Study { get; }
        public ManualFocusTimeProvider Clock { get; } = new();
        public WorkbenchTest(IFocusWorkspaceStore? store = null, bool withPlan = false, DailyStudyPlanStore? plans = null)
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Controller = new(new FocusCountdown(Clock), store ?? new MemoryFocusWorkspaceStore(), Clock);
            if (withPlan)
            {
                var settings = new StudyAssistantSettings(null);
                Study = new(Controller, plans ?? new DailyStudyPlanStore(null), new StudyAssistantClient(settings), settings, Clock);
            }
            Window = new(Controller, _ => Confirm, study: Study);
            Wait(Window.PendingAction);
        }
        public void Click(Button button)
        {
            Assert.IsTrue(button.IsEnabled, $"操作须可用：{button.Name}");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Wait(Window.PendingAction);
            Wait(Window.PendingHistory);
        }
        public void Dispose()
        {
            Window.Close();
            Controller.Shutdown();
            Wait(Controller.FlushAsync());
            SynchronizationContext.SetSynchronizationContext(_previous);
        }
    }
    private sealed class TrackingStore : IFocusWorkspaceStore
    {
        public MemoryFocusWorkspaceStore Inner { get; } = new();
        public bool FailState { get; set; }
        public bool FailHistory { get; set; }
        public int Reads { get; private set; }
        public FocusWorkspaceLoadResult Load() => Inner.Load();
        public void SaveState(FocusWorkspaceState next) { if (FailState) throw new IOException("模拟状态保存失败"); Inner.SaveState(next); }
        public void SaveCheckpoint(FocusCheckpoint next) => Inner.SaveCheckpoint(next);
        public void AppendHistory(IReadOnlyCollection<FocusSessionRecord> records) => Inner.AppendHistory(records);
        public FocusHistoryPage ReadHistory(DateOnly? fromDate = null, DateOnly? toDate = null, int skip = 0, int take = 50)
        {
            Reads++;
            if (FailHistory) throw new IOException("模拟历史读取失败");
            return Inner.ReadHistory(fromDate, toDate, skip, take);
        }
    }
}
