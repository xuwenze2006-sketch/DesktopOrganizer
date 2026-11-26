using System.Windows.Data;

namespace DesktopOrganizer;

public partial class StudyPetChatWindow
{
    private const double BubbleWidth = 288;
    private const double MinimumBubbleHeight = 108;
    private const double MaximumBubbleHeight = 228;
    private bool _composing;
    private bool _abovePet = true;
    private bool _compactMeasureQueued;
    private double _tipX = BubbleWidth / 2;
    private Size _fullSize;
    private WindowState _fullState;
    private (IntPtr Handle, int Width, int Height, DpiScale Dpi, bool AbovePet, int Center)? _nativeRegion;

    internal bool IsBubbleMode { get; private set; }
    internal event Action? ExpandRequested;

    private void InitializeBubbleInput()
    {
        // Some Chinese IMEs consume Return as an ordinary key while choosing a candidate.
        MessageBoxInput.AddHandler(TextCompositionManager.PreviewTextInputStartEvent,
            new TextCompositionEventHandler((_, _) => _composing = true), true);
        MessageBoxInput.AddHandler(TextCompositionManager.PreviewTextInputEvent,
            new TextCompositionEventHandler((_, _) => _composing = false), true);
        MessageBoxInput.LostKeyboardFocus += (_, _) => _composing = false;
        SourceInitialized += (_, _) => ApplyBubbleRegion();
        SizeChanged += (_, _) => ApplyBubbleRegion();
        DpiChanged += (_, _) => { ApplyBubbleRegion(); QueueCompactMeasure(); };
        MessageBoxInput.TextChanged += (_, _) => QueueCompactMeasure();
        CompactReply.TargetUpdated += (_, _) => QueueCompactMeasure();
        DraftCard.IsVisibleChanged += (_, _) => QueueCompactMeasure();
        PreferenceCard.IsVisibleChanged += (_, _) => QueueCompactMeasure();
        DraftText.SizeChanged += (_, _) => QueueCompactMeasure();
        PreferenceText.SizeChanged += (_, _) => QueueCompactMeasure();
    }

    private void BindCompactReply(TextBlock label)
    {
        CompactReply.SetBinding(TextBlock.TextProperty, new Binding(nameof(TextBlock.Text)) { Source = label, NotifyOnTargetUpdated = true });
        CompactScroll.ScrollToTop();
        QueueCompactMeasure();
    }

    private void QueueCompactMeasure()
    {
        if (!IsBubbleMode || _closed || _compactMeasureQueued) return;
        _compactMeasureQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            _compactMeasureQueued = false;
            if (IsBubbleMode && !_closed) MeasureCompactHeight();
        }, DispatcherPriority.Loaded);
    }

    private void MeasureCompactHeight()
    {
        // Measure the wrapped reply, visible confirmation cards and composer at their natural height.
        // A capped window gives the reply a scrolling viewport while keeping its editor in reach.
        var root = (FrameworkElement)Content;
        root.Measure(new Size(BubbleWidth, double.PositiveInfinity));
        double maximum = DraftCard.Visibility == Visibility.Visible ? 320 : MaximumBubbleHeight;
        double target = Math.Clamp(Math.Ceiling(root.DesiredSize.Height), MinimumBubbleHeight, maximum);
        if (Height != target) Height = target;
        root.InvalidateMeasure();
    }

    internal static bool ShouldSubmit(bool bubbleMode, Key key, ModifierKeys modifiers, bool composing) =>
        !composing && key == Key.Enter &&
        (modifiers == ModifierKeys.Control || (bubbleMode && modifiers == ModifierKeys.None));

    internal void SetBubbleMode(bool enabled, string? openingText = null)
    {
        // Keep the message the user clicked in the same conversation as their follow-up.
        if (enabled && _request is null && !string.IsNullOrWhiteSpace(openingText) &&
            !string.Equals(openingText, CompactReply.Text, StringComparison.Ordinal))
        {
            AddBubble(openingText);
            _history.Add(("assistant", openingText));
            if (_history.Count > 12) _history.RemoveAt(0);
        }
        if (IsBubbleMode == enabled) return;
        IsBubbleMode = enabled;
        if (enabled)
        {
            _fullState = WindowState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
            _fullSize = WindowState != WindowState.Normal && !RestoreBounds.IsEmpty
                ? RestoreBounds.Size : new Size(ActualWidth > 0 ? ActualWidth : Width, ActualHeight > 0 ? ActualHeight : Height);
            WindowState = WindowState.Normal;
            MinWidth = MinHeight = 1;
            ResizeMode = ResizeMode.NoResize;
            WindowStyle = WindowStyle.None;
            Width = BubbleWidth;
            // Keep the timetable and its confirmation outside the scrolling conversation.
            PlanCards.Children.Remove(PreferenceCard);
            CompactTurn.Children.Add(PreferenceCard);
        }
        else
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (handle != IntPtr.Zero) SetWindowRgn(handle, IntPtr.Zero, true);
            _nativeRegion = null;
            CompactTurn.Children.Remove(PreferenceCard);
            PlanCards.Children.Add(PreferenceCard);
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 340;
            MinHeight = 390;
            Width = _fullSize.Width;
            Height = _fullSize.Height;
            WindowState = _fullState;
            ConversationScroll.ScrollToEnd();
        }

        ShowInTaskbar = !enabled;
        var fullOnly = enabled ? Visibility.Collapsed : Visibility.Visible;
        var compactOnly = enabled ? Visibility.Visible : Visibility.Collapsed;
        FullHeader.Visibility = NextActions.Visibility = ConversationScroll.Visibility = fullOnly;
        MakePlanButton.Visibility = RememberButton.Visibility = fullOnly;
        BubbleHeader.Visibility = BubbleTail.Visibility = CompactScroll.Visibility = compactOnly;
        ApplyChatAppearance(enabled);
        ChatSurface.BorderThickness = new Thickness(enabled ? 1 : 0);
        ChatSurface.CornerRadius = new CornerRadius(enabled ? 12 : 0);
        ChatGrid.Margin = enabled ? new Thickness(12, 8, 12, 9) : new Thickness(14, 10, 14, 12);
        MessageBoxInput.MinHeight = enabled ? 32 : 44;
        MessageBoxInput.MaxHeight = enabled ? 62 : 90;
        MessageBoxInput.ToolTip = enabled ? "Enter 发送，Shift+Enter 换行" : "输入消息或今天的可用时间，Ctrl+Enter 发送";
        Grid.SetColumnSpan(MessageBoxInput, enabled ? 1 : 2);
        Grid.SetRow(ComposerActions, enabled ? 4 : 5);
        Grid.SetColumn(ComposerActions, enabled ? 1 : 0);
        Grid.SetColumnSpan(ComposerActions, enabled ? 1 : 2);
        ComposerActions.VerticalAlignment = enabled ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        ComposerActions.Margin = enabled ? new Thickness(0, 0, 3, 0) : new Thickness(0, 7, 0, 0);
        SetBubbleAnchor(_abovePet, _tipX);
        if (enabled) MeasureCompactHeight();
        if (IsVisible) MessageBoxInput.Focus();
    }

    internal void SetBubbleAnchor(bool abovePet, double tipX)
    {
        _abovePet = abovePet;
        _tipX = tipX;
        if (!IsBubbleMode) { ChatSurface.Margin = default; return; }
        double edge = Math.Min(17, Width / 2);
        double tip = Math.Clamp(tipX, edge, Width - edge);
        ChatSurface.Margin = abovePet ? new Thickness(0, 0, 0, 8) : new Thickness(0, 8, 0, 0);
        BubbleTail.Margin = new Thickness(tip - BubbleTail.Width / 2, 0, 0, 0);
        BubbleTail.VerticalAlignment = abovePet ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        BubbleTailDirection.ScaleY = abovePet ? 1 : -1;
        ApplyBubbleRegion();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (IsBubbleMode && !_composing && e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
            return;
        }
        base.OnPreviewKeyDown(e);
    }

    private void ExpandChat_Click(object sender, RoutedEventArgs e) => ExpandRequested?.Invoke();
    private void CloseBubble_Click(object sender, RoutedEventArgs e) => Hide();

    // Clip the native window as well as the drawing, so the area beside the tail belongs to the desktop.
    // AllowsTransparency cannot be changed after the same HWND has been shown as a standard chat window.
    private void ApplyBubbleRegion()
    {
        if (!IsBubbleMode) return;
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int X(double x) => (int)Math.Round(x * dpi.DpiScaleX);
        int Y(double y) => (int)Math.Round(y * dpi.DpiScaleY);
        int w = X(Width), h = Y(Height), tail = Y(8);
        if (w < 2 || h <= tail) return;
        int middle = X(BubbleTail.Margin.Left + BubbleTail.Width / 2);
        var geometry = (handle, w, h, dpi, _abovePet, middle);
        if (_nativeRegion is { } applied && applied.Equals(geometry)) return;
        var body = CreateRoundRectRgn(0, _abovePet ? 0 : tail, w + 1, (_abovePet ? h - tail : h) + 1, X(24), Y(24));
        if (body == IntPtr.Zero) return;
        int baseY = _abovePet ? h - tail - 1 : tail + 1;
        NativeBubblePoint[] points = [new(middle - X(8), baseY), new(middle, _abovePet ? h : 0), new(middle + X(8), baseY)];
        var triangle = CreatePolygonRgn(points, points.Length, 1);
        try
        {
            if (triangle != IntPtr.Zero && CombineRgn(body, body, triangle, 2) != 0 &&
                SetWindowRgn(handle, body, true) != 0)
            {
                body = IntPtr.Zero; // Ownership transferred to Windows.
                _nativeRegion = geometry;
            }
        }
        finally
        {
            if (triangle != IntPtr.Zero) DeleteObject(triangle);
            if (body != IntPtr.Zero) DeleteObject(body);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeBubblePoint(int x, int y)
    {
        public readonly int X = x, Y = y;
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr CreatePolygonRgn(NativeBubblePoint[] points, int count, int fillMode);
    [DllImport("gdi32.dll")] private static extern int CombineRgn(IntPtr destination, IntPtr first, IntPtr second, int mode);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
}
