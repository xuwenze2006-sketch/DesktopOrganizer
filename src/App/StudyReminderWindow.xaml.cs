namespace DesktopOrganizer;

internal enum StudyReminderChoice { Dismiss, Start, Snooze }

internal partial class StudyReminderWindow : Window
{
    private readonly StudyBlock _block;
    internal StudyReminderChoice Choice { get; private set; } = StudyReminderChoice.Dismiss;
    internal StudyRecommendation? DisplayedRecommendation { get; private set; }

    internal StudyReminderWindow(StudyBlock block, string petCharacterId)
    {
        _block = block;
        InitializeComponent();
        string speaker = "桌面伙伴";
        try
        {
            var pet = DesktopPetCatalog.Find(petCharacterId);
            speaker = pet.Name;
            PetPortrait.Source = DesktopPetCatalog.Preview(pet.Id);
        }
        catch (Exception ex) when (DesktopPetLibrary.IsAssetError(ex))
        {
            PortraitFallback.Visibility = Visibility.Visible;
        }
        SpeakerText.Text = $"{speaker} · {(block.IsBreak ? "休息提醒" : "学习提醒")}";
        CueText.Text = block.IsBreak ? "该歇一会儿了，放松一下吧。" : "到学习时间了，一起开始吧。";
        BlockTitle.Text = block.Title;
        TimeText.Text = $"{StudyDayCoordinator.Time(block.StartMinute)}–{StudyDayCoordinator.Time(block.StartMinute + block.Minutes)} · {block.Minutes} 分钟";
        Title = $"{SpeakerText.Text} · {block.Title}";
    }

    internal void UpdateRecommendation(StudyRecommendation next)
    {
        if (DisplayedRecommendation == next) return;
        DisplayedRecommendation = next;
        bool current = next.IsCurrent && next.Block == _block;
        StartButton.IsEnabled = current && next.Minutes > 0;
        SnoozeButton.IsEnabled = current;
        StartButton.Content = StartButton.IsEnabled ? StudyRecommendationText.StartLabel(next) : "本段即将结束";
        if (!current)
        {
            CueText.Text = "刚才的时段已结束，关闭后可查看当前安排。";
            StartButton.Content = "原时段已结束";
        }
        else if (next.Minutes == 0) CueText.Text = "本段剩余不足 1 分钟。";
        else if (next.Minutes < _block.Minutes)
            CueText.Text = $"这段还能{(_block.IsBreak ? "休息" : "学")} {next.Minutes} 分钟。";
        else CueText.Text = _block.IsBreak ? "该歇一会儿了，放松一下吧。" : "到学习时间了，一起开始吧。";
    }

    private void Start_Click(object sender, RoutedEventArgs e) => Choose(StudyReminderChoice.Start);
    private void Snooze_Click(object sender, RoutedEventArgs e) => Choose(StudyReminderChoice.Snooze);
    private void Dismiss_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private void Choose(StudyReminderChoice choice)
    {
        Choice = choice;
        Close();
    }
}
