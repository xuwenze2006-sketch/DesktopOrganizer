namespace DesktopOrganizer
{
    /// <summary>
    /// 共用一个计时器的桌面角色；素材与授权见 ThirdParty。
    /// </summary>
    public sealed partial class DesktopPetWidget : FrameworkElement
    {
        internal const double WidgetSize = 112;
        internal const string CatCharacterId = "pixelpaws";
        internal const string VPetCharacterId = "vpet";
        private const int CellSize = 200;
        private sealed record Frame(BitmapSource Image, byte[] Alpha);
        private readonly record struct Step(int Frame, double Seconds);
        private static readonly Lazy<Frame[]> Frames = new(LoadFrames);
        internal static BitmapSource CatPreview => Frames.Value[0].Image;
        private static readonly Step[] Idle = [new(0, 12), new(1, .18), new(0, 10), new(1, .18), new(0, 8)];
        private static readonly Step[] Sleep = [new(2, 3), new(3, 3)];
        private static readonly Step[] React = [new(4, .2), new(5, .2), new(4, .2), new(5, .2)];
        private static readonly Step[] Greeting = [new(0, .1), new(1, .22), new(5, .28), new(1, .1), new(0, .12)];
        private static readonly double[] NodDepth = [0, .24, .65, .93, 1, .79, .44, .14];
        private int _nodStep = -1;
        private readonly DispatcherTimer _timer;
        private Step[] _sequence = Idle;
        private bool _repeatCatGesture;
        private int _step;
        private bool _active;
        private bool _dragging;
        private string _characterId = CatCharacterId;
        private string _clipName = "idle";
        private double _idleMilliseconds;
        private int _duoIdleCycles;
        private int _duoAmbientIndex;
        private bool _duoAutomaticRest;
        private int _duoRestCycles;
        private string _afterWake = "idle";
        private string? _pendingClip;
        private static readonly int[] FallMilliseconds = [32, 24, 24, 24, 24, 24];
        private VPetAnimation.Frame? _fallFrame;

        internal string CharacterId => _characterId;
        internal string CurrentClip => UsesClips ? _clipName : ReferenceEquals(_sequence, Sleep) ? "sleepLoop"
            : ReferenceEquals(_sequence, React) ? "touchLoop" : ReferenceEquals(_sequence, Greeting) ? "wave" : "idle";
        private bool UsesClips => _characterId != CatCharacterId;
        private bool IsSunsetDuo => _characterId == DesktopPetCatalog.SunsetDuoId;
        internal int CurrentFrame => UsesClips ? _step : _sequence[_step].Frame;
        internal bool AnimationRunning => _timer.IsEnabled;
        internal bool SceneEnabled { get; private set; }
        private string? _sceneId;
        private ImageBrush? _groundMask;
        private double _characterScale = 1, _shiftX, _shiftY;
        internal string SceneId => DesktopPetScene.ResolveId(_sceneId, _characterId);
        internal void SetComposition(string? sceneId, double scale = 1, double x = 0, double y = 0)
        {
            _sceneId = sceneId;
            _characterScale = double.IsFinite(scale) ? Math.Clamp(scale, .5, 1.6) : 1;
            _shiftX = double.IsFinite(x) ? Math.Clamp(x, -240, 240) : 0;
            _shiftY = double.IsFinite(y) ? Math.Clamp(y, -240, 240) : 0;
            SendRealtimePose();
            InvalidateVisual();
        }
        internal VPetAnimation.Frame CurrentVPetFrame => _fallFrame ?? VPetAnimation.GetClip(_characterId, _clipName).Frames[_step];
        internal Matrix CharacterMotionTransform
        {
            get
            {
                Matrix motion = Matrix.Identity;
                if (_nodStep >= 0)
                {
                    // Keep the feet and scenery still; the reply also works with a single imported image.
                    var body = CharacterBounds;
                    motion.ScaleAt(1, 1 - .06 * NodDepth[_nodStep], body.X + body.Width / 2, body.Bottom);
                    return motion;
                }
                // The live rig already lowers its feet when released. The extra
                // downwards translation belongs to the flat sprite animation.
                if (_fallFrame is null || _renderedFrame is not null) return motion;
                Rect bounds = CharacterBounds;
                double progress = (double)_step / (FallMilliseconds.Length - 1);
                double distance = progress * progress;
                bool imported = DesktopPetCatalog.IsImported(_characterId);
                if (!imported) motion.RotateAt(12 * distance, bounds.X + bounds.Width * .5, bounds.Y + bounds.Height * .6);
                motion.Translate(0, bounds.Height * (imported ? .125 : .14) * distance);
                return motion;
            }
        }
        internal static string NormalizeCharacterId(string? id) => DesktopPetCatalog.Find(id).Id;
        internal static double GetCharacterSize(string? id) => NormalizeCharacterId(id) == DesktopPetCatalog.SunsetDuoId
            ? DesktopPetScene.Size : NormalizeCharacterId(id) != CatCharacterId ? 168 : WidgetSize;
        internal static double GetWidgetSize(string? id, bool scene) => scene ? DesktopPetScene.Size : GetCharacterSize(id);
        internal static Vector GetCharacterOffset(string? id, bool scene, string? sceneId = null) =>
            !scene ? default : NormalizeCharacterId(id) switch
            {
                DesktopPetCatalog.SunsetDuoId => default,
                CatCharacterId => new Vector(196, 192),
                DesktopPetCatalog.RealtimePartnerId when sceneId == "tiananmen" => new Vector(168, 124),
                _ => new Vector(168, 137)
            };
        internal Rect CharacterBounds
        {
            get
            {
                Vector offset = GetCharacterOffset(_characterId, SceneEnabled, SceneId);
                double size = GetCharacterSize(_characterId);
                if (SceneEnabled)
                {
                    double scaled = Math.Min(size * _characterScale, DesktopPetScene.Size);
                    offset = new Vector(Math.Clamp(offset.X + (size - scaled) / 2 + _shiftX, 0, DesktopPetScene.Size - scaled),
                        Math.Clamp(offset.Y + size - scaled + _shiftY, 0, DesktopPetScene.Size - scaled));
                    size = scaled;
                }
                return new Rect(offset.X * RenderSize.Width / Width, offset.Y * RenderSize.Height / Height,
                    size * RenderSize.Width / Width, size * RenderSize.Height / Height);
            }
        }

        internal void SetSceneEnabled(bool enabled)
        {
            if (SceneEnabled == enabled) return;
            SceneEnabled = enabled;
            Width = Height = GetWidgetSize(_characterId, enabled);
            SendRealtimePose();
            InvalidateVisual();
        }

        internal void SetCharacter(string? id)
        {
            string normalized = NormalizeCharacterId(id);
            if (_characterId == normalized) return;
            _characterId = normalized;
            Width = Height = GetWidgetSize(normalized, SceneEnabled);
            _dragging = false;
            ResetIdle();
        }

        public DesktopPetWidget()
        {
            Width = Height = WidgetSize;
            Focusable = false;
            _timer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _timer.Tick += (_, _) => AdvanceAnimation();
            Loaded += (_, _) => UpdateRealtimeRenderer();
            Unloaded += (_, _) => ReleaseRenderer();
            IsVisibleChanged += (_, _) =>
            {
                if (!IsVisible) _pendingExpression = null;
                if (!IsVisible && (_highFiveInvited || IsCompanionClip(_clipName))) ResetIdle();
                else if (IsVisible && _active && _clipName == "idle" && StudyRestPose != "idle") StartClip(StudyRestPose);
                else UpdateTimer();
            };
        }

        internal void SetActive(bool active)
        {
            if (_active == active) return;
            _active = active;
            _dragging = false;
            ResetIdle();
        }

        private void ResetIdle()
        {
            _pendingExpression = null;
            DismissHighFive();
            _stretchAfterClose = false;
            _fallFrame = null;
            _nodStep = -1;
            _idleMilliseconds = 0;
            _duoIdleCycles = 0;
            _duoAmbientIndex = 0;
            _duoAutomaticRest = false;
            _duoRestCycles = 0;
            _afterWake = "idle";
            _pendingClip = null;
            _clipName = _active ? StudyRestPose : "idle";
            _sequence = Idle;
            _repeatCatGesture = false;
            _step = 0;
            InvalidateVisual();
            UpdateTimer();
        }

        internal void SetDragging(bool dragging)
        {
            if (_dragging == dragging) return;
            _dragging = dragging;
            _pendingExpression = null;
            DismissHighFive();
            _stretchAfterClose = false;
            ResetInteractionPacing();
            _pendingClip = null;
            _afterWake = "idle";
            if (UsesClips && _active)
            {
                // 双人作为一个整体移动，不套用单人悬挂和摔落动作，保持牵手与脚底衔接。
                if (IsSunsetDuo) StartClip(dragging ? "raisedStart" : "raisedEnd");
                else if (dragging) StartClip("raisedStart");
                else
                {
                    // 从松手时真正显示的悬挂帧开始，避免直接瞬移成趴地姿势。
                    _fallFrame = CurrentVPetFrame;
                    _clipName = "fall";
                    _step = 0;
                    InvalidateVisual();
                    UpdateTimer();
                }
            }
            else ResetIdle();
        }

        internal void ReactToTouch()
        {
            if (!_active || _dragging) return;
            if (UsesClips)
            {
                RequestClip("touchStart");
                if (UsesIdleArtwork()) Reply();
                return;
            }
            StartCatSequence(React);
        }

        internal void Reply(bool? animate = null)
        {
            if (!_active || !IsVisible || _dragging || _fallFrame is not null || _nodStep >= 0 ||
                !(animate ?? SystemParameters.ClientAreaAnimation)) return;
            if (CurrentClip is not ("idle" or "sleepLoop") && !UsesIdleArtwork()) return;
            _nodStep = 0;
            InvalidateVisual();
            UpdateTimer();
        }

        internal void AdvanceAnimation()
        {
            if (!_active || !IsVisible || (_dragging && !UsesClips)) return;
            if (_nodStep >= 0)
            {
                if (++_nodStep >= NodDepth.Length) _nodStep = -1;
                InvalidateVisual();
                UpdateTimer();
                return;
            }
            if (UsesClips)
            {
                if (_fallFrame is not null)
                {
                    if (++_step >= FallMilliseconds.Length) StartClip("raisedEnd");
                    else
                    {
                        InvalidateVisual();
                        UpdateTimer();
                    }
                    return;
                }
                if (HoldStudyFrame) return;
                if (_clipName == "highFiveHold")
                {
                    StartClip(CompanionMotionEnabled ? "highFiveLower" : AfterCompanionGesture());
                    DismissHighFive();
                    return;
                }
                VPetAnimation.Clip clip = VPetAnimation.GetClip(_characterId, _clipName);
                if (_clipName == "idle") _idleMilliseconds += clip.Milliseconds[_step];
                if (++_step >= clip.Frames.Length)
                {
                    string next = _clipName switch
                    {
                        "idle" => NextIdleClip(),
                        "touchStart" => "touchLoop",
                        "touchLoop" => "touchEnd",
                        "touchEnd" or "raisedEnd" or "wave" or "look" or "sway" => TakePendingClip(),
                        "raisedStart" => "raisedLoop",
                        "sleepStart" => "sleepLoop",
                        "sleepLoop" when IsSunsetDuo && _duoAutomaticRest && ++_duoRestCycles >= 2 => "sleepEnd",
                        "sleepEnd" => TakeAfterWake(),
                        "readOpen" or "readTurn" or "stretch" or "highFiveLower" => AfterCompanionGesture(),
                        "readLoop" => "readTurn",
                        "readClose" => FinishClosingBook(),
                        "highFiveRaise" or "highFivePlayfulRaise" => "highFiveHold",
                        "highFiveHit" => "highFiveLower",
                        _ => _clipName
                    };
                    if (next == _clipName)
                    {
                        // 三维渲染按片段名识别切换，连续挥手也要重新起算手势时间。
                        if (next == "wave" && UsesRealtime && _renderer != null)
                        {
                            StartClip("idle");
                            StartClip(next);
                            return;
                        }
                        _step = 0;
                        InvalidateVisual();
                        UpdateTimer();
                    }
                    else StartClip(next);
                    return;
                }
                InvalidateVisual();
                UpdateTimer();
                return;
            }
            if (++_step >= _sequence.Length)
            {
                if (!_repeatCatGesture)
                    _sequence = ReferenceEquals(_sequence, React) || ReferenceEquals(_sequence, Greeting) ? Idle : Sleep;
                _repeatCatGesture = false;
                _step = 0;
            }
            InvalidateVisual();
            UpdateTimer();
        }

        private string NextIdleClip()
        {
            if (!IsSunsetDuo)
            {
                // Give the live character time to change supporting legs between naps.
                int restAfter = UsesRealtime && _renderedFrame is not null && CompanionMotionEnabled ? 120_000 : 30_000;
                return _idleMilliseconds >= restAfter ? "sleepStart" : "idle";
            }
            // 每隔约十秒自然互动一次；轮流招呼、相视、摆手，最后依偎休息。
            if (++_duoIdleCycles < 3) return "idle";
            _duoIdleCycles = 0;
            int action = _duoAmbientIndex++ % 4;
            if (action == 3)
            {
                _duoAutomaticRest = true;
                _duoRestCycles = 0;
                _afterWake = "idle";
            }
            return action switch { 0 => "wave", 1 => "look", 2 => "sway", _ => "sleepStart" };
        }

        internal void LookAtPartner() => PlayDuoInteraction("look");
        internal void SwayHands() => PlayDuoInteraction("sway");

        private void PlayDuoInteraction(string clip)
        {
            if (!IsSunsetDuo || !_active || _dragging) return;
            RequestClip(clip);
        }

        internal void Rest()
        {
            if (!_active || _dragging) return;
            _duoAutomaticRest = false;
            if (UsesClips) RequestClip("sleepStart");
            else StartCatSequence(Sleep);
        }

        internal void Wave()
        {
            if (!_active || _dragging) return;
            if (!UsesClips) { StartCatSequence(Greeting); return; }
            if (!DesktopPetCatalog.IsImported(_characterId)) { ReactToTouch(); return; }
            RequestClip("wave");
            if (UsesIdleArtwork()) Reply();
        }

        private void StartCatSequence(Step[] sequence)
        {
            _repeatCatGesture = false;
            if (ReferenceEquals(_sequence, sequence)) return;
            _sequence = sequence;
            _nodStep = -1;
            _step = 0;
            InvalidateVisual();
            UpdateTimer();
        }

        internal void WakeUp()
        {
            if (!_active || _dragging) return;
            if (UsesClips) RequestClip(StudyRestPose);
            else if (ReferenceEquals(_sequence, Sleep)) ResetIdle();
        }

        internal bool CanPerformGesture => _active && IsVisible && !_dragging && _fallFrame is null &&
            _clipName != "raisedEnd" && !IsHighFiveInProgress;

        // 只有明确说“再来一次”才重复正在播放的动作。后续请求覆盖原有排队，不累积。
        internal bool TryReplayCurrentGesture(string motion)
        {
            if (!UsesClips)
                return _repeatCatGesture = (motion == "wave" && ReferenceEquals(_sequence, Greeting)) ||
                    (motion == "touch" && ReferenceEquals(_sequence, React));
            string? clip = motion switch
            {
                "wave" => _characterId == VPetCharacterId ? "touchStart" : "wave",
                "touch" => IsSunsetDuo ? "look" : "touchStart",
                "sway" when IsSunsetDuo => "sway",
                _ => null
            };
            if (clip == null || (clip != _clipName && !(clip == "touchStart" && _clipName is "touchLoop" or "touchEnd")))
                return false;
            _pendingExpression = null;
            _pendingClip = clip;
            return true;
        }

        // 清掉排队的下一动作，同时回到当前专注计时对应的姿势。
        internal void StopGesture()
        {
            if (!CanPerformGesture) return;
            // 表情可以叠加在待机或陪读上。即使姿势不变，也要通知渲染器结束当前表情。
            if (_expression != null)
            {
                _expression = null;
                _expressionSequence++;
            }
            ResetIdle();
        }

        private void ResetInteractionPacing()
        {
            _idleMilliseconds = 0;
            _duoIdleCycles = 0;
            _duoAutomaticRest = false;
        }

        private void RequestClip(string name)
        {
            _pendingExpression = null;
            if (!IsHighFiveClip(name)) DismissHighFive();
            ResetInteractionPacing();
            bool custom = _characterId.StartsWith("user-", StringComparison.Ordinal);
            if (_clipName != "idle" && UsesIdleArtwork())
            {
                // 缺失动作只是待机素材的别名，不能让用户等它模拟起身或收尾。
                _pendingClip = null;
                _afterWake = "idle";
                if (_clipName != name) StartClip(name);
                return;
            }
            // 唤醒只播一次；连续输入更新下一动作，不重置帧或重新启动计时器。
            if (_clipName == "sleepEnd")
            {
                _afterWake = name;
                return;
            }
            if (_clipName is "sleepStart" or "sleepLoop")
            {
                if (name == "sleepStart") return;
                _afterWake = name;
                StartClip("sleepEnd");
                return;
            }
            bool touching = _clipName is "touchStart" or "touchLoop" or "touchEnd";
            if (touching || _clipName is "wave" or "look" or "sway")
            {
                // 保留当前动作的收尾，只记最后一个请求，避免快速点击积压动作。
                _pendingClip = name == _clipName || (touching && name == "touchStart") ? null : name;
                // 自定义动画时长由素材决定，切换仍即时响应，避免等待数十秒。
                if (custom && _pendingClip is not null) StartClip(TakePendingClip());
                return;
            }
            if (_clipName != name) StartClip(name);
        }

        private bool UsesIdleArtwork() => _characterId.StartsWith("user-", StringComparison.Ordinal) &&
            ReferenceEquals(VPetAnimation.GetClip(_characterId, _clipName), VPetAnimation.GetClip(_characterId, "idle"));

        private string TakePendingClip()
        {
            string next = _pendingClip is null or "idle" ? AfterCompanionGesture() : _pendingClip;
            _pendingClip = null;
            return next;
        }

        private string TakeAfterWake()
        {
            string next = _afterWake;
            _afterWake = "idle";
            return next == "idle" ? AfterCompanionGesture() : next;
        }

        private void StartClip(string name)
        {
            _fallFrame = null;
            _nodStep = -1;
            _clipName = name;
            _step = 0;
            if (name == "idle") _idleMilliseconds = 0;
            if (_pendingExpression is { } cue && AllowsExpression)
            {
                _pendingExpression = null;
                _expression = cue;
                _expressionSequence++;
            }
            InvalidateVisual();
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            _timer.Stop();
            UpdateRealtimeRenderer();
            if (_active && IsVisible && (!_dragging || UsesClips))
            {
                if (HoldStudyFrame) return;
                _timer.Interval = _nodStep >= 0 ? TimeSpan.FromMilliseconds(48) : UsesClips
                    ? TimeSpan.FromMilliseconds(_fallFrame is not null ? FallMilliseconds[_step]
                        : CurrentClipDelay())
                    : TimeSpan.FromSeconds(_sequence[_step].Seconds);
                _timer.Start();
            }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            if (!_active) return;
            if (SceneEnabled)
            {
                var scene = SceneId;
                var image = DesktopPetScene.GetBackdrop(scene, _renderedFrame is not null);
                var stage = new Rect(RenderSize);
                drawingContext.DrawImage(image, stage);
                if (_renderedFrame?.Ground is { } ground && scene is "tiananmen" or "tree-grass" or "sunset")
                {
                    if (_groundMask?.ImageSource != image || _groundMask.Viewport != stage)
                    {
                        _groundMask = new ImageBrush(image) { ViewportUnits = BrushMappingMode.Absolute, Viewport = stage };
                        _groundMask.Freeze();
                    }
                    ground.Draw(drawingContext, CharacterBounds, RenderSize, scene, _groundMask);
                }
                else if (_renderedFrame is null && !IsSunsetDuo && _sceneId is null && _characterScale == 1 && _shiftX == 0 && _shiftY == 0)
                {
                    double xScale = RenderSize.Width / DesktopPetScene.Size;
                    double yScale = RenderSize.Height / DesktopPetScene.Size;
                    bool resting = CurrentClip.StartsWith("sleep", StringComparison.Ordinal) || CurrentClip == "raisedEnd";
                    bool plaza = _characterId == "pink-haired";
                    drawingContext.DrawEllipse(SceneShadow, null, new Point(253.5 * xScale, (plaza ? 294 : 301) * yScale),
                        (plaza ? (resting ? 36 : 23) : (resting ? 72.5 : 33)) * xScale, (plaza ? 3 : 5.5) * yScale);
                }
            }
            Matrix motion = CharacterMotionTransform;
            if (!motion.IsIdentity) drawingContext.PushTransform(new MatrixTransform(motion));
            drawingContext.DrawImage(_renderedFrame?.Image ?? (UsesClips ? CurrentVPetFrame.Image
                : Frames.Value[CurrentFrame].Image), CharacterBounds);
            if (_renderedFrame is { } frame && !_firstFrameDrawn)
            {
                _firstFrameDrawn = true;
                RealtimeStatus?.Invoke($"PET3D FIRST_FRAME {frame.Image.PixelWidth}x{frame.Image.PixelHeight} clip={frame.Clip}");
            }
            if (!motion.IsIdentity) drawingContext.Pop();
            if (SceneEnabled && SceneId == "tree-grass")
                drawingContext.DrawImage(DesktopPetScene.Foreground.Image, new Rect(RenderSize));
        }

        private static readonly Brush SceneShadow = CreateSceneShadow();
        private static Brush CreateSceneShadow()
        {
            var brush = new SolidColorBrush(Color.FromArgb(32, 53, 72, 59));
            brush.Freeze();
            return brush;
        }

        internal bool ContainsOpaquePoint(Point point) =>
            ContainsCharacterPoint(point) || (_active && IsVisible && SceneEnabled &&
                DesktopPetScene.ContainsScenePoint(point, RenderSize, SceneId));

        internal bool ContainsCharacterPoint(Point point)
        {
            if (!_active || !IsVisible || ActualWidth <= 0 || ActualHeight <= 0 ||
                point.X < 0 || point.Y < 0 || point.X >= ActualWidth || point.Y >= ActualHeight)
                return false;

            Rect bounds = CharacterBounds;
            Matrix inverse = CharacterMotionTransform;
            if (!inverse.IsIdentity)
            {
                inverse.Invert();
                point = inverse.Transform(point);
            }
            if (point.X < bounds.Left || point.Y < bounds.Top || point.X >= bounds.Right || point.Y >= bounds.Bottom) return false;
            if (_renderedFrame is { } frame)
            {
                int column = (int)((point.X-bounds.X) * frame.Image.PixelWidth / bounds.Width);
                int row = (int)((point.Y-bounds.Y) * frame.Image.PixelHeight / bounds.Height);
                return frame.Pixels[(row*frame.Image.PixelWidth + column)*4 + 3] > 32;
            }
            BitmapSource bitmap = UsesClips ? CurrentVPetFrame.Image : Frames.Value[CurrentFrame].Image;
            byte[] alpha = UsesClips ? CurrentVPetFrame.Alpha : Frames.Value[CurrentFrame].Alpha;
            int x = (int)((point.X - bounds.X) * bitmap.PixelWidth / bounds.Width);
            int y = (int)((point.Y - bounds.Y) * bitmap.PixelHeight / bounds.Height);
            return alpha[y * bitmap.PixelWidth + x] > 32;
        }

        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) =>
            ContainsOpaquePoint(hitTestParameters.HitPoint)
                ? new PointHitTestResult(this, hitTestParameters.HitPoint)
                : null;

        private static Frame[] LoadFrames()
        {
            var sheet = new BitmapImage(new Uri(
                "pack://application:,,,/DesktopOrganizer;component/Assets/Pets/PixelPawsCat.png"));
            sheet.Freeze();
            var frames = new Frame[6];
            for (int index = 0; index < frames.Length; index++)
            {
                var crop = new CroppedBitmap(sheet,
                    new Int32Rect(index % 3 * CellSize, index / 3 * CellSize, CellSize, CellSize));
                crop.Freeze();
                var pixels = new byte[CellSize * CellSize * 4];
                var bitmap = new FormatConvertedBitmap(crop, PixelFormats.Bgra32, null, 0);
                bitmap.CopyPixels(pixels, CellSize * 4, 0);
                var alpha = new byte[CellSize * CellSize];
                for (int pixel = 0; pixel < alpha.Length; pixel++)
                    alpha[pixel] = pixels[pixel * 4 + 3];
                frames[index] = new Frame(crop, alpha);
            }
            return frames;
        }
    }
}
