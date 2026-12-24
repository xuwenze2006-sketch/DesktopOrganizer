namespace DesktopOrganizer;

public partial class MainWindow
{
    private bool _desktopAgendaReady;
    private (DailyStudyPlan Plan, DateOnly Date, int Minute, string? ActiveId, FocusCountdownState State,
        bool HasDraft, string? Error, StudyRecommendation? Suggestion)? _lastAgendaInput;

    private void InitializeDesktopAgenda()
    {
        if (_desktopAgendaReady) return;
        AgendaCard.OpenPlanRequested += () => OpenFocusWorkbench(todayPlan: true);
        AgendaCard.StartSuggestedRequested += StartDesktopAgendaSuggestion;
        _desktopAgendaReady = true;
        RefreshDesktopAgenda();
    }

    private void RefreshDesktopAgenda()
    {
        if (!_desktopAgendaReady || _isClosing || _focusTimerDisposed) return;
        if (_organizerPaused)
        {
            AgendaCard.Visibility = Visibility.Collapsed;
            return;
        }
        if (AgendaCard.Visibility != Visibility.Visible)
        {
            PositionDesktopAgenda();
            AgendaCard.Visibility = Visibility.Visible;
        }
        AgendaCard.OpenPlanButton.IsEnabled = _focusWorkspace.IsInitialized;
        var now = _focusClock.GetLocalNow();
        var plan = _studyDay.Current;
        var active = _focusWorkspace.Active;
        var state = _focusCountdown.State;
        bool hasDraft = _studyDay.Draft is not null;
        var suggestion = _studyDay.CanStartPlannedBlock ? _studyDay.Recommendation : null;
        var input = (plan, DateOnly.FromDateTime(now.DateTime), now.Hour * 60 + now.Minute,
            active?.Id, state, hasDraft, _studyDay.Error, suggestion);
        if (_lastAgendaInput == input) return;
        _lastAgendaInput = input;

        var snapshot = DesktopAgendaSnapshot.Build(plan, now, active, state);
        if (_studyDay.Error is not null)
            snapshot = snapshot with { Note = "请打开今日计划核对日程。" };
        else if (hasDraft)
            snapshot = snapshot with { Note = "有一份草稿等待应用。" };
        AgendaCard.Render(snapshot);
        AgendaCard.RenderGuidance(suggestion is null ? null : StudyRecommendationText.Guidance(suggestion),
            suggestion is null ? null : StudyRecommendationText.StartLabel(suggestion));
    }

    private void StartDesktopAgendaSuggestion()
    {
        if (_isClosing || _organizerPaused || _lastAgendaInput?.Suggestion is not { IsCurrent: true, Minutes: > 0 } shown) return;
        try
        {
            _studyDay.StartRecommended(shown);
            RefreshDesktopAgenda();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            RefreshDesktopAgenda();
            AgendaCard.RenderGuidance($"这段没能开始。{ex.Message}",
                _lastAgendaInput?.Suggestion is { } current ? StudyRecommendationText.StartLabel(current) : null);
        }
    }
}
