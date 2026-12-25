namespace DesktopOrganizer;

// 试听和正式聊天分别持有一个实例。只允许当前这句话控制对应角色的口型。
internal sealed class PetReplyVoice : IDisposable
{
    private IPetSpeechReader? _reader;
    private DesktopPetWidget? _speaker;
    private long _turn;
    internal bool Playing { get; private set; }
    internal event Action<string?>? Changed;
    internal IPetSpeechReader Reader
    {
        set { Stop(); _reader?.Dispose(); _reader = value; }
    }

    internal void Play(DesktopPetWidget? speaker, string message)
    {
        Stop();
        var turn = ++_turn;
        _speaker = speaker;
        Playing = true;
        Changed?.Invoke(null);
        (_reader ??= new PetSpeechReader()).Speak(message, error =>
        {
            if (turn != _turn) return;
            Finish(error);
        }, () =>
        {
            if (turn == _turn) _speaker?.SetSpeaking(true);
        });
    }

    internal void Stop()
    {
        if (!Playing) return;
        _reader?.Stop();
        Finish(null);
    }

    private void Finish(string? error)
    {
        ++_turn;
        Playing = false;
        _speaker?.SetSpeaking(false);
        _speaker = null;
        Changed?.Invoke(error);
    }

    public void Dispose()
    {
        Stop();
        _reader?.Dispose();
        _reader = null;
    }
}
