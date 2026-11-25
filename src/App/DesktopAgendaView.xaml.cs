using System.Globalization;

namespace DesktopOrganizer;

internal partial class DesktopAgendaView : UserControl
{
    private DesktopAgendaSnapshot? _snapshot;
    private bool _expanded;

    public DesktopAgendaView() => InitializeComponent();

    internal event Action? OpenPlanRequested;
    internal event Action? StartSuggestedRequested;

    internal void RenderGuidance(string? message, string? startLabel)
    {
        bool hasMessage = !string.IsNullOrWhiteSpace(message);
        bool canStart = !string.IsNullOrWhiteSpace(startLabel);
        GuidanceText.Text = message ?? string.Empty;
        GuidanceText.Visibility = hasMessage ? Visibility.Visible : Visibility.Collapsed;
        StartSuggestedButton.Content = startLabel;
        StartSuggestedButton.Visibility = canStart ? Visibility.Visible : Visibility.Collapsed;
        GuidancePanel.Visibility = hasMessage || canStart ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Render(DesktopAgendaSnapshot snapshot)
    {
        bool canExpand = snapshot.AllRows.Count > snapshot.Rows.Count;
        if (_snapshot?.Date != snapshot.Date || (_expanded && !canExpand))
        {
            _expanded = false;
            AgendaScroll.ScrollToTop();
        }
        _snapshot = snapshot;
        DayLabel.Text = snapshot.Date.ToString("M月d日 ddd", CultureInfo.GetCultureInfo("zh-CN"));
        bool hasRows = snapshot.Rows.Count > 0;
        var rows = _expanded ? snapshot.AllRows : snapshot.Rows;
        if (AgendaRows.ItemsSource is not IReadOnlyList<DesktopAgendaRow> displayed || !displayed.SequenceEqual(rows))
            AgendaRows.ItemsSource = rows;
        AgendaRows.Visibility = hasRows ? Visibility.Visible : Visibility.Collapsed;
        ExpandDayButton.Visibility = canExpand ? Visibility.Visible : Visibility.Collapsed;
        ExpandDayButton.Content = _expanded ? "收起" : $"展开全天（{snapshot.AllRows.Count} 项）";
        OpenPlanButton.Content = !hasRows && snapshot.Note is null ? "安排今天" : "查看计划";
        AgendaNote.Text = snapshot.Note ?? (hasRows ? string.Empty : "今天还没有安排。");
        AgendaNote.Visibility = string.IsNullOrWhiteSpace(AgendaNote.Text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ExpandDay_Click(object sender, RoutedEventArgs e)
    {
        if (_snapshot is not { } snapshot || snapshot.AllRows.Count <= snapshot.Rows.Count) return;
        _expanded = !_expanded;
        AgendaScroll.ScrollToTop();
        Render(snapshot);
    }

    private void OpenPlan_Click(object sender, RoutedEventArgs e) => OpenPlanRequested?.Invoke();

    private void StartSuggested_Click(object sender, RoutedEventArgs e)
    {
        if (StartSuggestedButton.Visibility == Visibility.Visible && StartSuggestedButton.IsEnabled)
            StartSuggestedRequested?.Invoke();
    }
}
