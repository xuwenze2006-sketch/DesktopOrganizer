namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class FocusCountdownTests
{
    [TestMethod]
    public void DelayedRefresh_UsesElapsedTimeAndCompletesOnlyOnce()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        Assert.IsTrue(timer.Start(25, isBreak: false));
        clock.Advance(TimeSpan.FromMinutes(24) + TimeSpan.FromSeconds(59.2));
        timer.Refresh();
        Assert.AreEqual("00:01", timer.DisplayTime);
        Assert.AreEqual(FocusCountdownState.Running, timer.State);

        clock.Advance(TimeSpan.FromMinutes(3));
        timer.Refresh();
        Assert.AreEqual(FocusCountdownState.Completed, timer.State);
        Assert.AreEqual(TimeSpan.Zero, timer.Remaining);
        Assert.AreEqual("00:00", timer.DisplayTime);
        Assert.AreEqual(1, timer.CompletedFocusRounds);
        timer.Refresh();
        timer.PauseOrResume();
        Assert.AreEqual(1, timer.CompletedFocusRounds);
        Assert.AreEqual(FocusCountdownState.Completed, timer.State);
    }

    [TestMethod]
    public void PauseResume_DoesNotConsumePausedTimeOrRestartDuration()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(45, isBreak: false);
        clock.Advance(TimeSpan.FromMinutes(10));
        timer.PauseOrResume();
        Assert.AreEqual(FocusCountdownState.Paused, timer.State);
        Assert.AreEqual("35:00", timer.DisplayTime);
        Assert.IsFalse(timer.Start(5, isBreak: true), "活动计时不能被误点预设覆盖。");
        clock.Advance(TimeSpan.FromHours(3));
        timer.Refresh();
        Assert.AreEqual("35:00", timer.DisplayTime);
        timer.PauseOrResume();
        clock.Advance(TimeSpan.FromMinutes(5));
        timer.Refresh();
        Assert.AreEqual("30:00", timer.DisplayTime);
    }

    [TestMethod]
    public void ResetAndBreak_DoNotAwardFocusRounds()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(25, isBreak: false);
        Assert.IsFalse(timer.Start(45, isBreak: false));
        clock.Advance(TimeSpan.FromMinutes(10));
        timer.Reset();
        clock.Advance(TimeSpan.FromHours(1));
        timer.Refresh();
        Assert.AreEqual(FocusCountdownState.Idle, timer.State);
        Assert.AreEqual(0, timer.CompletedFocusRounds);
        timer.Start(5, isBreak: true);
        clock.Advance(TimeSpan.FromMinutes(5));
        timer.Refresh();
        Assert.IsTrue(timer.IsBreak);
        Assert.AreEqual(FocusCountdownState.Completed, timer.State);
        Assert.AreEqual(0, timer.CompletedFocusRounds);
        timer.Start(25, isBreak: false);
        clock.Advance(TimeSpan.FromMinutes(25));
        timer.PauseOrResume();
        Assert.AreEqual(FocusCountdownState.Completed, timer.State, "到时后按暂停仍应完成本轮。");
        timer.Reset();
        Assert.AreEqual(1, timer.CompletedFocusRounds, "结束计时保留本次运行的完成轮数。");
    }

    [TestMethod]
    [DataRow(59, false, 0)]
    [DataRow(60, false, 1)]
    [DataRow(180, false, 1)]
    [DataRow(60, true, 0)]
    public void ResetBeforeNextRefresh_CountsElapsedFocusOnlyOnce(int elapsedSeconds, bool isBreak, int completedRounds)
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(1, isBreak);
        clock.Advance(TimeSpan.FromSeconds(elapsedSeconds));

        timer.Reset();

        Assert.AreEqual(completedRounds, timer.CompletedFocusRounds);
        Assert.AreEqual(FocusCountdownState.Idle, timer.State);
        Assert.AreEqual(TimeSpan.FromMinutes(25), timer.Remaining);
        Assert.IsFalse(timer.IsBreak);
        clock.Advance(TimeSpan.FromHours(1));
        timer.Refresh();
        timer.Reset();
        Assert.AreEqual(completedRounds, timer.CompletedFocusRounds, "结束后的刷新或重复结束不能再次计入轮数。");
    }

    [TestMethod]
    public void ResetWhilePaused_DoesNotCountTimeSpentPaused()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(1, isBreak: false);
        clock.Advance(TimeSpan.FromSeconds(30));
        timer.PauseOrResume();
        clock.Advance(TimeSpan.FromHours(1));

        timer.Reset();

        Assert.AreEqual(0, timer.CompletedFocusRounds);
        Assert.AreEqual(FocusCountdownState.Idle, timer.State);
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(181)]
    public void InvalidDuration_IsRejectedWithoutChangingState(int minutes)
    {
        var timer = new FocusCountdown(new ManualFocusTimeProvider());
        Assert.IsFalse(timer.Start(minutes, isBreak: false));
        Assert.AreEqual(FocusCountdownState.Idle, timer.State);
    }

    [TestMethod]
    public void EndTime_UsesLocalDateAndMovesAfterPauseWithoutChangingCountdown()
    {
        var clock = new ManualFocusTimeProvider { UtcNow = new(2026, 10, 20, 15, 50, 0, TimeSpan.Zero) };
        var timer = new FocusCountdown(clock);
        Assert.AreEqual(string.Empty, timer.EndTimeHint);
        timer.Start(25, isBreak: false);
        Assert.AreEqual("预计明天 00:15 结束", timer.EndTimeHint);
        clock.Advance(TimeSpan.FromMinutes(5));
        timer.PauseOrResume();
        Assert.AreEqual("20:00", timer.DisplayTime);
        Assert.AreEqual("继续后重新估算结束时刻", timer.EndTimeHint);
        clock.Advance(TimeSpan.FromMinutes(20));
        timer.PauseOrResume();
        Assert.AreEqual("预计今天 00:35 结束", timer.EndTimeHint);
        clock.Advance(TimeSpan.FromMinutes(20));
        timer.Refresh();
        Assert.AreEqual(string.Empty, timer.EndTimeHint);
        Assert.AreEqual(1, timer.CompletedFocusRounds);
    }

    [TestMethod]
    public void WallClockOrTimezoneChange_OnlyChangesEstimateNotRemainingTime()
    {
        var clock = new ManualFocusTimeProvider();
        var timer = new FocusCountdown(clock);
        timer.Start(30, isBreak: false);
        Assert.AreEqual("预计今天 08:30 结束", timer.EndTimeHint);
        clock.UtcNow = clock.UtcNow.AddHours(1);
        timer.Refresh();
        Assert.AreEqual("30:00", timer.DisplayTime);
        Assert.AreEqual("预计今天 09:30 结束", timer.EndTimeHint);
        clock.TimeZone = TimeZoneInfo.Utc;
        Assert.AreEqual("预计今天 01:30 结束", timer.EndTimeHint);
        clock.Advance(TimeSpan.FromMinutes(1));
        timer.Refresh();
        Assert.AreEqual("29:00", timer.DisplayTime);
        Assert.AreEqual("预计今天 01:30 结束", timer.EndTimeHint);
    }

    [TestMethod]
    public void EndTime_AcrossDaylightSavingTransition_UsesTheFutureUtcOffset()
    {
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2026, 1, 1), new DateTime(2026, 12, 31),
            TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 3, 1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 11, 1));
        var clock = new ManualFocusTimeProvider
        {
            UtcNow = new(2026, 3, 1, 1, 50, 0, TimeSpan.Zero),
            TimeZone = TimeZoneInfo.CreateCustomTimeZone("Test-DST", TimeSpan.Zero, "Test-DST", "Standard", "Daylight", [rule])
        };
        var timer = new FocusCountdown(clock);
        timer.Start(25, isBreak: false);
        Assert.AreEqual("预计今天 03:15 结束", timer.EndTimeHint);
        Assert.AreEqual("25:00", timer.DisplayTime);
    }
}

internal sealed class ManualFocusTimeProvider : TimeProvider
{
    private long _timestamp;
    public DateTimeOffset UtcNow { get; set; } = new(2026, 10, 20, 0, 0, 0, TimeSpan.Zero);
    public TimeZoneInfo TimeZone { get; set; } = TimeZoneInfo.CreateCustomTimeZone("Test-UTC+08", TimeSpan.FromHours(8), "Test-UTC+08", "Test-UTC+08");
    public override DateTimeOffset GetUtcNow() => UtcNow;
    public override TimeZoneInfo LocalTimeZone => TimeZone;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance(TimeSpan elapsed)
    {
        _timestamp += elapsed.Ticks;
        UtcNow += elapsed;
    }
}
