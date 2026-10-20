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
    [DataRow(0)]
    [DataRow(-1)]
    [DataRow(181)]
    public void InvalidDuration_IsRejectedWithoutChangingState(int minutes)
    {
        var timer = new FocusCountdown(new ManualFocusTimeProvider());
        Assert.IsFalse(timer.Start(minutes, isBreak: false));
        Assert.AreEqual(FocusCountdownState.Idle, timer.State);
    }
}

internal sealed class ManualFocusTimeProvider : TimeProvider
{
    private long _timestamp;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _timestamp;
    public void Advance(TimeSpan elapsed) => _timestamp += elapsed.Ticks;
}
