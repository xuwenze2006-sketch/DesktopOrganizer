namespace DesktopOrganizer;

public partial class StudyPetChatWindow
{
    private readonly PetReplyVoice _replyVoice = new();
    private bool _readReplies;
    internal IPetSpeechReader VoiceReader { set => _replyVoice.Reader = value; }

    private void InitializeReplyVoice()
    {
        Replied += message =>
        {
            if (IsVisible && WindowState != WindowState.Minimized) ReadVisibleReply(message);
        };
        _replyVoice.Changed += error =>
        {
            InterruptVoiceButton.Visibility = _replyVoice.Playing ? Visibility.Visible : Visibility.Collapsed;
            VoiceError.Text = error ?? "";
            VoiceError.Visibility = error == null ? Visibility.Collapsed : Visibility.Visible;
            QueueCompactMeasure();
        };
        IsVisibleChanged += (_, _) => { if (!IsVisible) InterruptReplyVoice(); };
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) InterruptReplyVoice(); };
        Closed += (_, _) => _replyVoice.Dispose();
    }

    internal void SetReplyVoice(bool enabled)
    {
        _readReplies = enabled;
        if (!enabled)
        {
            InterruptReplyVoice();
            VoiceError.Visibility = Visibility.Collapsed;
        }
        if (IsBubbleMode) CompactPersonaName.Text = _personality().Name;
    }

    internal void ReadVisibleReply(string message)
    {
        if (!_closed && _readReplies && !string.IsNullOrWhiteSpace(message))
            _replyVoice.Play(GesturePet?.Invoke(), message);
    }

    internal void InterruptReplyVoice() => _replyVoice.Stop();
    private void InterruptVoice_Click(object sender, RoutedEventArgs e) => InterruptReplyVoice();
}
