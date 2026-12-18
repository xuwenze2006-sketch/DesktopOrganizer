namespace DesktopOrganizer;

public sealed partial class DesktopPetWidget
{
    private FocusCountdownState _studyPose;
    private bool _stretchAfterClose;
    private bool _highFiveInvited;
    private PetTemperament _highFiveTemperament;

    internal bool SupportsStudyCompanion => _characterId == "black-haired" || UsesRealtime;
    internal bool? AnimateCompanion { get; set; }
    private bool CompanionMotionEnabled => AnimateCompanion ?? SystemParameters.ClientAreaAnimation;
    private bool HoldStudyFrame => _clipName == "readPaused" || (_clipName == "readLoop" && !CompanionMotionEnabled);
    internal bool IsAwaitingHighFive => _highFiveInvited && _clipName == "highFiveHold" &&
        (_renderedFrame is null || _renderedFrame.Clip == "highFiveHold");
    internal bool IsHighFiveInProgress => _highFiveInvited || IsHighFiveClip(_clipName);
    internal event Action? HighFiveDismissed;

    private string StudyRestPose => SupportsStudyCompanion ? _studyPose switch
    {
        FocusCountdownState.Running => "readLoop",
        FocusCountdownState.Paused => "readPaused",
        _ => "idle"
    } : "idle";

    private static bool IsHighFiveClip(string name) => name.StartsWith("highFive", StringComparison.Ordinal);
    private static bool IsCompanionClip(string name) => name.StartsWith("read", StringComparison.Ordinal)
        || name == "stretch" || IsHighFiveClip(name);

    internal void SetStudyPose(FocusCountdownState state, bool isBreak)
    {
        var next = isBreak ? FocusCountdownState.Idle : state;
        if (next == _studyPose) return;
        bool hadBook = _studyPose is FocusCountdownState.Running or FocusCountdownState.Paused;
        _studyPose = next;
        SendRealtimePose();
        _stretchAfterClose = false;
        if (!SupportsStudyCompanion || !_active) return;
        if (!IsVisible) { ResetIdle(); return; }
        if (_dragging || _fallFrame is not null || _clipName == "raisedEnd") return;

        bool animate = CompanionMotionEnabled;
        _stretchAfterClose = animate && hadBook && next == FocusCountdownState.Completed;
        // A timer update never takes the offered palm away from the user's pointer.
        // The gesture's exit always consults the latest timer state.
        if (IsHighFiveInProgress) return;
        switch (next)
        {
            case FocusCountdownState.Running:
                RequestClip(animate && !hadBook ? "readOpen" : "readLoop");
                break;
            case FocusCountdownState.Paused:
                RequestClip("readPaused");
                if (UsesRealtime) ShowExpression("listen");
                break;
            default:
                if (hadBook) RequestClip(animate ? "readClose" : "idle");
                if (UsesRealtime && hadBook && next == FocusCountdownState.Completed) ShowExpression("celebrate");
                break;
        }
    }

    internal bool BeginHighFive(PetTemperament temperament)
    {
        if (!SupportsStudyCompanion || !_active || !IsVisible || _dragging || _fallFrame is not null) return false;
        if (_highFiveInvited) return true;
        _pendingExpression = null;
        _highFiveInvited = true;
        _highFiveTemperament = temperament;
        if (CompanionMotionEnabled) RequestClip(temperament == PetTemperament.Playful ? "highFivePlayfulRaise" : "highFiveRaise");
        else StartClip("highFiveHold");
        return true;
    }

    internal Rect HighFivePalmBounds
    {
        get
        {
            var body = CharacterBounds;
            if (_renderedFrame is { } frame)
            {
                // Use the actual projected palm as soon as she offers it. The estimate
                // lets an open chat make room while the arm is still rising.
                double x = frame.Clip == "highFiveHold" ? frame.PalmX : .70;
                double y = frame.Clip == "highFiveHold" ? frame.PalmY : .19;
                return new Rect(body.X + body.Width*(x-.050), body.Y + body.Height*(y-.060),
                    body.Width*.100, body.Height*.120);
            }
            // The forward-facing palm on the 256-pixel sprite fallback.
            return new Rect(body.X + body.Width * 147 / 256, body.Y + body.Height * 72 / 256,
                body.Width * 22 / 256, body.Height * 30 / 256);
        }
    }

    internal bool TryHighFive(Point widgetPoint)
    {
        if (!IsAwaitingHighFive || !HighFivePalmBounds.Contains(widgetPoint) || !ContainsCharacterPoint(widgetPoint))
            return false;
        _highFiveInvited = false;
        StartClip(CompanionMotionEnabled ? "highFiveHit" : AfterCompanionGesture());
        return true;
    }

    private void DismissHighFive()
    {
        if (!_highFiveInvited) return;
        _highFiveInvited = false;
        HighFiveDismissed?.Invoke();
    }

    private string AfterCompanionGesture() => _stretchAfterClose ? "readClose" : StudyRestPose;

    private string FinishClosingBook()
    {
        if (!_stretchAfterClose) return StudyRestPose;
        _stretchAfterClose = false;
        return "stretch";
    }

    private int CurrentClipDelay()
    {
        // highFiveHold is one stationary, tappable frame. Its timer is also the invitation timeout.
        if (_clipName == "highFiveHold") return _highFiveTemperament switch
        {
            PetTemperament.Focused => 4000,
            PetTemperament.Playful => 4500,
            _ => 5000
        };
        var timings = VPetAnimation.GetClip(_characterId, _clipName).Milliseconds;
        int delay = timings[_step];
        if (_renderedFrame is not null)
            return Math.Max(1,(int)Math.Round((double)delay*RealtimeClipDuration/timings.Sum()));
        return _clipName == "highFiveRaise" && _highFiveTemperament == PetTemperament.Focused
            ? Math.Max(32, delay * 3 / 4) : delay;
    }
}
