using System.Globalization;

namespace DesktopOrganizer;

internal enum FocusCountdownState { Idle, Running, Paused, Completed }

/// <summary>仅当前会话的计时状态；使用单调时钟，UI 刷新延迟不会延长本轮。</summary>
internal sealed class FocusCountdown(TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private long _startedAt;
    private TimeSpan _remainingAtStart;

    public FocusCountdownState State { get; private set; }
    public bool IsBreak { get; private set; }
    public TimeSpan Duration { get; private set; } = TimeSpan.FromMinutes(25);
    public TimeSpan Remaining { get; private set; } = TimeSpan.FromMinutes(25);
    public int CompletedFocusRounds { get; private set; }
    public string DisplayTime
    {
        get
        {
            int seconds = (int)Math.Ceiling(Remaining.TotalSeconds);
            return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60:00}:{seconds % 60:00}");
        }
    }

    public bool Start(int minutes, bool isBreak)
    {
        if (minutes is < 1 or > 180 || State is FocusCountdownState.Running or FocusCountdownState.Paused)
            return false;
        Duration = Remaining = TimeSpan.FromMinutes(minutes);
        IsBreak = isBreak;
        Resume();
        return true;
    }

    public void Refresh()
    {
        if (State != FocusCountdownState.Running) return;
        TimeSpan elapsed = _clock.GetElapsedTime(_startedAt, _clock.GetTimestamp());
        Remaining = elapsed >= _remainingAtStart ? TimeSpan.Zero : _remainingAtStart - elapsed;
        if (Remaining == TimeSpan.Zero)
        {
            State = FocusCountdownState.Completed;
            if (!IsBreak) CompletedFocusRounds++;
        }
    }

    public void PauseOrResume()
    {
        Refresh();
        if (State == FocusCountdownState.Running) State = FocusCountdownState.Paused;
        else if (State == FocusCountdownState.Paused) Resume();
    }

    public void Reset()
    {
        State = FocusCountdownState.Idle;
        IsBreak = false;
        Duration = Remaining = TimeSpan.FromMinutes(25);
    }

    private void Resume()
    {
        _remainingAtStart = Remaining;
        _startedAt = _clock.GetTimestamp();
        State = FocusCountdownState.Running;
    }
}
