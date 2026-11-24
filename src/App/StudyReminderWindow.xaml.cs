namespace DesktopOrganizer;

internal enum StudyReminderChoice { Dismiss, Start, Snooze }

internal partial class StudyReminderWindow : Window
{
    internal StudyReminderChoice Choice { get; private set; } = StudyReminderChoice.Dismiss;

    internal StudyReminderWindow(StudyBlock block, string petCharacterId)
    {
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
