namespace DesktopOrganizer;

public sealed partial class DesktopPetWidget
{
    private DesktopPetRealtimeRenderer? _renderer;
    private RealtimePetFrame? _renderedFrame;
    private bool _rendererFailed;
    private bool _firstFrameDrawn;
    private double _lookX, _lookY;
    private string? _expression;
    private string? _pendingExpression;
    private long _expressionSequence;
    private Point? _lastNotifiedCrown;

    private bool UsesRealtime => _characterId == DesktopPetCatalog.RealtimePartnerId;

    internal bool Speaking { get; private set; }
    internal void SetSpeaking(bool speaking)
    {
        if (Speaking == speaking) return;
        Speaking = speaking;
        if (UsesRealtime) SendRealtimePose();
    }

    internal void ShowExpression(string cue)
    {
        if (!_active || !IsVisible || _dragging || _fallFrame is not null || IsHighFiveInProgress) return;
        if (!UsesRealtime || _rendererFailed)
        {
            Reply(CompanionMotionEnabled);
            return;
        }
        if (!AllowsExpression)
        {
            if (_clipName.StartsWith("sleep", StringComparison.Ordinal))
                RequestClip(StudyRestPose);
            else if (_clipName is not ("touchStart" or "touchLoop" or "touchEnd" or "wave" or "look" or "sway"))
                return;
            // The touch that opened the bubble can still be finishing when its reply arrives.
            _pendingExpression = cue;
            return;
        }
        ResetInteractionPacing();
        _expression = cue;
        _expressionSequence++;
        SendRealtimePose();
    }

    private bool AllowsExpression => _clipName is "idle" or "stretch" || _clipName.StartsWith("read", StringComparison.Ordinal);

    internal event Action? RealtimePalmPresented;
    internal event Action<string>? RealtimeStatus;
    internal event Action? SpeechAnchorChanged;

    internal Rect SpeechAnchorBounds
    {
        get
        {
            var body = CharacterBounds;
            if (_renderedFrame?.Crown is not { } projected) return body;
            var motion = CharacterMotionTransform;
            var crown = motion.Transform(new Point(body.Left + projected.X * body.Width,
                body.Top + projected.Y * body.Height));
            double bottom = motion.Transform(new Point(body.Left + body.Width / 2, body.Bottom)).Y;
            // The existing placement code uses the top centre above the character and the feet below it.
            return new Rect(crown.X - body.Width / 2, crown.Y, body.Width, Math.Max(1, bottom - crown.Y));
        }
    }

    private void ReleaseRenderer()
    {
        _renderer?.Dispose();
        _renderer = null;
        _renderedFrame = null;
        _lookX = _lookY = 0;
        _expression = null;
        _pendingExpression = null;
        _expressionSequence = 0;
        _rendererFailed = false;
        _firstFrameDrawn = false;
        if (_lastNotifiedCrown.HasValue)
        {
            _lastNotifiedCrown = null;
            SpeechAnchorChanged?.Invoke();
        }
    }

    private void UpdateRealtimeRenderer()
    {
        if (!UsesRealtime || !_active || !IsVisible)
        {
            if (_renderer is not null || _renderedFrame is not null || _rendererFailed) ReleaseRenderer();
            return;
        }
        if (_rendererFailed || !IsLoaded || PresentationSource.FromVisual(this) is not HwndSource source) return;
        _renderer ??= new DesktopPetRealtimeRenderer(source.Handle, PresentRealtimeFrame, () =>
        {
            ReleaseRenderer();
            _rendererFailed = true;
            RealtimeStatus?.Invoke("PET3D FALLBACK");
            InvalidateVisual();
            UpdateTimer();
        });
        SendRealtimePose();
    }

    internal void PresentRealtimeFrame(RealtimePetFrame frame)
    {
        if (!UsesRealtime || !_active || !IsVisible) return;
        bool first = _renderedFrame is null;
        bool palmWasShown = _renderedFrame?.Clip == "highFiveHold";
        _renderedFrame = frame;
        InvalidateVisual();
        if (first) UpdateTimer();
        var bounds = SpeechAnchorBounds;
        var crown = new Point(bounds.Left + bounds.Width / 2, bounds.Top);
        // Ignore breathing and subpixel settling; follow meaningful motion without chasing every frame.
        if (_lastNotifiedCrown is not { } previous || (crown - previous).LengthSquared >= 4)
        {
            _lastNotifiedCrown = crown;
            SpeechAnchorChanged?.Invoke();
        }
        if (!palmWasShown && IsAwaitingHighFive) RealtimePalmPresented?.Invoke();
    }

    private int RealtimeClipDuration => _clipName switch
    {
        "readLoop" => 4800,
        "readTurn" => 2550,
        "highFiveRaise" => _highFiveTemperament == PetTemperament.Focused ? 460 : 560,
        "highFivePlayfulRaise" => 760,
        "highFiveHit" => 335,
        "highFiveLower" => 505,
        "fall" => FallMilliseconds.Sum(),
        _ => VPetAnimation.GetClip(_characterId, _clipName).Milliseconds.Sum()
    };

    private void SendRealtimePose()
    {
        if (_renderer is null) return;
        string study = _studyPose switch
        {
            FocusCountdownState.Running => "reading",
            FocusCountdownState.Paused => "paused",
            _ => "idle"
        };
        _renderer.SetPose(_clipName, !CompanionMotionEnabled, _lookX, _lookY, RealtimeClipDuration, study,
            SceneEnabled ? SceneId : "none", _expression, _expressionSequence, Speaking);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_renderer is null || _dragging || CharacterBounds is not { Width: > 0, Height: > 0 } body) return;
        Point at = e.GetPosition(this);
        _lookX = Math.Round(Math.Clamp(2 * (at.X-body.X)/body.Width-1, -1, 1), 2);
        _lookY = Math.Round(Math.Clamp(1-2 * (at.Y-body.Y)/body.Height, -1, 1), 2);
        SendRealtimePose();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _lookX = _lookY = 0;
        SendRealtimePose();
    }
}
