namespace DesktopOrganizer;

public partial class DesktopPetPicker
{
    private sealed class StageDrag(Point start, Rect bounds, DesktopPetLibrary.Composition before)
    {
        public Point Start { get; } = start;
        public Rect Bounds { get; } = bounds;
        public DesktopPetLibrary.Composition Before { get; } = before;
        public DesktopPetLibrary.Composition Latest { get; set; } = before;
        public bool Moved { get; set; }
    }

    private StageDrag? _stageDrag;

    private void InitializeStageGestures()
    {
        _preview.MouseLeftButtonDown += (_, e) =>
        {
            if (TryStartStageGesture(e.GetPosition(_preview), () => _preview.CaptureMouse() && _preview.IsMouseCaptured))
                e.Handled = true;
        };
        _preview.MouseMove += (_, e) =>
        {
            var at = e.GetPosition(_preview);
            if (_stageDrag is null)
            {
                _preview.Cursor = !_preview.ContainsCharacterPoint(at) ? null :
                    _preview.SceneEnabled ? Cursors.SizeAll : Cursors.Hand;
                return;
            }
            if (!_preview.IsMouseCaptured || e.LeftButton != MouseButtonState.Pressed) CancelStageDrag();
            else MoveStageGesture(at);
            e.Handled = true;
        };
        _preview.MouseLeftButtonUp += (_, e) =>
        {
            if (_stageDrag is null) return;
            if (_preview.IsMouseCaptured) MoveStageGesture(e.GetPosition(_preview), released: true);
            else CancelStageDrag();
            e.Handled = true;
        };
        _preview.LostMouseCapture += (_, _) => CancelStageDrag();
        _preview.IsVisibleChanged += (_, _) => { if (!_preview.IsVisible) CancelStageDrag(); };
        _preview.PreviewMouseWheel += (_, e) =>
        {
            if (_stageDrag is not null || TryZoomStage(e.GetPosition(_preview), e.Delta)) e.Handled = true;
        };
    }

    internal bool TryStartStageGesture(Point at, Func<bool> capture)
    {
        if (_stageDrag is not null || _importCancellation is not null || _refreshing ||
            !_preview.ContainsCharacterPoint(at)) return false;
        var before = CaptureComposition();
        if (!capture()) return false;
        if (!_preview.IsVisible || before != CaptureComposition())
        {
            if (_preview.IsMouseCaptured) _preview.ReleaseMouseCapture();
            return false;
        }
        _stageDrag = new StageDrag(at, _preview.CharacterBounds, before);
        return true;
    }

    internal void MoveStageGesture(Point at, bool released = false)
    {
        if (_stageDrag is not { } drag) return;
        if (!_preview.IsVisible || _refreshing || _importCancellation is not null || CaptureComposition() != drag.Latest)
        {
            CancelStageDrag();
            return;
        }
        // 系统拖动阈值按窗口坐标判断，位移按 Viewbox 内的场景坐标计算。
        if (!drag.Moved)
        {
            Vector distance = _preview.TranslatePoint(at, this) - _preview.TranslatePoint(drag.Start, this);
            drag.Moved = Math.Abs(distance.X) >= SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(distance.Y) >= SystemParameters.MinimumVerticalDragDistance;
        }
        if (drag.Moved && drag.Before.ShowScene)
        {
            // 边缘裁剪可能使滑杆偏移大于实际显示偏移，须从当前可见位置起拖。
            double size = DesktopPetWidget.GetCharacterSize(drag.Before.CharacterId);
            Vector anchor = DesktopPetWidget.GetCharacterOffset(drag.Before.CharacterId, true, drag.Before.SceneId);
            Vector delta = at - drag.Start;
            var bounds = drag.Bounds;
            double left = Math.Clamp(bounds.Left + Math.Round(delta.X), 0, Math.Max(0, _preview.ActualWidth - bounds.Width));
            double top = Math.Clamp(bounds.Top + Math.Round(delta.Y), 0, Math.Max(0, _preview.ActualHeight - bounds.Height));
            double x = left == bounds.Left ? drag.Before.X : left - anchor.X - (size - bounds.Width) / 2;
            double y = top == bounds.Top ? drag.Before.Y : top - anchor.Y - (size - bounds.Height);
            SetStageOffset(x, y);
            drag.Latest = CaptureComposition();
        }
        if (!released) return;
        EndStageGesture();
        if (!drag.Moved && _preview.ContainsCharacterPoint(at) && drag.Before == CaptureComposition())
        {
            if (InteractionTools.Visibility != Visibility.Visible)
            {
                InteractionView.IsChecked = true;
                UpdateStageMode(false);
                PlacementScroll.ScrollToTop();
            }
            RunRehearsal("摸摸头");
        }
    }

    private void SetStageOffset(double x, double y)
    {
        if (CharacterX.Value == x && CharacterY.Value == y) return;
        _refreshing = true;
        try { CharacterX.Value = x; CharacterY.Value = y; }
        finally { _refreshing = false; }
        UpdatePreview();
    }

    private void EndStageGesture()
    {
        // ReleaseMouseCapture 会同步回调 LostMouseCapture。
        _stageDrag = null;
        _preview.Cursor = null;
        if (_preview.IsMouseCaptured) _preview.ReleaseMouseCapture();
    }

    internal bool CancelStageDrag()
    {
        if (_stageDrag is not { } drag) return false;
        EndStageGesture();
        if (!_refreshing && drag.Moved && CaptureComposition() == drag.Latest)
            SetStageOffset(drag.Before.X, drag.Before.Y);
        return true;
    }

    internal bool TryZoomStage(Point at, int delta)
    {
        if (_stageDrag is not null || _refreshing || _importCancellation is not null ||
            !_preview.SceneEnabled || !_preview.ContainsCharacterPoint(at) || delta == 0) return false;
        // 双人素材在 100% 时已占满场景，缩小时从实际显示比例算起。
        double limit = Math.Min(CharacterScale.Maximum, DesktopPetScene.Size / DesktopPetWidget.GetCharacterSize(SelectedCharacterId));
        double scale = Math.Min(limit, CharacterScale.Value);
        if (delta < 0 || scale < limit)
            CharacterScale.Value = Math.Clamp(scale + .05 * delta / Mouse.MouseWheelDeltaForOneLine, CharacterScale.Minimum, limit);
        return true;
    }
}
