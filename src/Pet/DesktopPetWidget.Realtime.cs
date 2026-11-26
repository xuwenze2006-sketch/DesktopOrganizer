namespace DesktopOrganizer;

public sealed partial class DesktopPetWidget
{
    private DesktopPetRealtimeRenderer? _renderer;
    private RealtimePetFrame? _renderedFrame;
    private bool _rendererFailed;
    private bool _firstFrameDrawn;
    private double _lookX, _lookY;

    private bool UsesRealtime => _characterId == DesktopPetCatalog.RealtimePartnerId;
    internal event Action? RealtimePalmPresented;
    internal event Action<string>? RealtimeStatus;

    private void ReleaseRenderer()
    {
        _renderer?.Dispose();
        _renderer = null;
        _renderedFrame = null;
        _lookX = _lookY = 0;
        _rendererFailed = false;
        _firstFrameDrawn = false;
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
        _renderer.SetPose(_clipName, !CompanionMotionEnabled, _lookX, _lookY, RealtimeClipDuration, study);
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
