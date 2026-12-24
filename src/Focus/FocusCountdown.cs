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
    public TimeSpan RemainingNow
    {
        get
        {
            if (State != FocusCountdownState.Running) return Remaining;
            TimeSpan elapsed = _clock.GetElapsedTime(_startedAt, _clock.GetTimestamp());
            return elapsed >= _remainingAtStart ? TimeSpan.Zero : _remainingAtStart - elapsed;
        }
    }
    public int CompletedFocusRounds { get; private set; }
    public TimeSpan FocusedTime { get; private set; }
    public event Action? Completed;
    public string EndTimeHint
    {
        get
        {
            if (State == FocusCountdownState.Paused) return "继续后重新估算结束时刻";
            if (State != FocusCountdownState.Running) return string.Empty;
            // 只用于展示；墙上时钟和时区变化不能回写单调计时状态。
            DateTimeOffset utcNow = _clock.GetUtcNow();
            TimeZoneInfo zone = _clock.LocalTimeZone;
            DateTimeOffset now = TimeZoneInfo.ConvertTime(utcNow, zone);
            DateTimeOffset end = TimeZoneInfo.ConvertTime(utcNow + Remaining, zone);
            string day = end.Date == now.Date ? "今天" :
                end.Date == now.Date.AddDays(1) ? "明天" : end.ToString("MM-dd ", CultureInfo.InvariantCulture);
            return $"预计{day} {end.ToString("HH:mm", CultureInfo.InvariantCulture)} 结束";
        }
    }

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
        TimeSpan remaining = RemainingNow;
        if (!IsBreak) FocusedTime += Remaining - remaining;
        Remaining = remaining;
        if (Remaining == TimeSpan.Zero)
        {
            State = FocusCountdownState.Completed;
            if (!IsBreak) CompletedFocusRounds++;
            Completed?.Invoke();
        }
    }

    public void PauseOrResume()
    {
        Refresh();
        if (State == FocusCountdownState.Running) State = FocusCountdownState.Paused;
        else if (State == FocusCountdownState.Paused) Resume();
    }

    public void Reset(bool preserveCompletion = false)
    {
        Refresh();
        // 在最后一次时间读取后决定去向，避免到期与结束操作交错时丢失完成页。
        if (preserveCompletion && State == FocusCountdownState.Completed) return;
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
