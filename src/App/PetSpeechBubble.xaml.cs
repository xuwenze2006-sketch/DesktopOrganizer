using System.Globalization;

namespace DesktopOrganizer;

internal partial class PetSpeechBubble : UserControl
{
    private readonly DispatcherTimer _expiry;
    internal string Message { get; private set; } = string.Empty;
    internal event Action? ReplyRequested;

    public PetSpeechBubble()
    {
        InitializeComponent();
        _expiry = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        _expiry.Tick += (_, _) => Dismiss();
        ReplyButton.MouseEnter += (_, _) => _expiry.Stop();
        ReplyButton.MouseLeave += (_, _) => { if (IsVisible) _expiry.Start(); };
        Unloaded += (_, _) => Dismiss();
        IsVisibleChanged += (_, args) => { if (args.NewValue is false) Dismiss(); };
    }

    internal void Present(string text, Rect character, Rect workArea)
    {
        string line = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length == 0) { Dismiss(); return; }
        Message = text;
        const int maxElements = 50;
        var starts = StringInfo.ParseCombiningCharacters(line);
        ReplyText.Text = starts.Length <= maxElements ? line : line[..starts[maxElements]].TrimEnd() + "…";
        Visibility = Visibility.Visible;
        if (!IsVisible) { Dismiss(); return; }
        Reposition(character, workArea);
        if (Visibility != Visibility.Visible) return;

        _expiry.Stop();
        _expiry.Interval = TimeSpan.FromSeconds(4 + Math.Min(starts.Length, maxElements) * .16);
        if (!ReplyButton.IsMouseOver) _expiry.Start();
    }

    private void ReplyButton_Click(object sender, RoutedEventArgs e) => ReplyRequested?.Invoke();

    internal bool ContainsReplyPoint(UIElement root, Point point)
    {
        if (!ReplyButton.IsVisible || ReplyButton.RenderSize.Width <= 0 || ReplyButton.RenderSize.Height <= 0) return false;
        var local = root.TranslatePoint(point, this);
        return new Rect(RenderSize).Contains(local) &&
            new Rect(ReplyButton.RenderSize).Contains(TranslatePoint(local, ReplyButton));
    }

    internal void Reposition(Rect character, Rect workArea)
    {
        if (Visibility != Visibility.Visible) return;
        if (character.IsEmpty || character.Width <= 0 || character.Height <= 0 ||
            workArea.IsEmpty || workArea.Width <= 0 || workArea.Height <= 0)
        {
            Dismiss();
            return;
        }

        // Measure the content directly. The control's previous desktop margin does not describe its size.
        var available = new Size(Math.Min(280, workArea.Width), workArea.Height);
        // The tail is an overlay; its previous horizontal offset must not widen a short new reply.
        Tail.Margin = default;
        Frame.Measure(available);
        Width = Math.Min(Frame.DesiredSize.Width, available.Width);
        Height = Math.Min(Frame.DesiredSize.Height, available.Height);
        double headX = character.Left + character.Width / 2;
        double x = Math.Clamp(headX - Width / 2, workArea.Left, workArea.Right - Width);
        const double gap = 3;
        double above = character.Top - workArea.Top - gap;
        double below = workArea.Bottom - character.Bottom - gap;
        bool onTop = above >= Height || (below < Height && above >= below);
        double y = Math.Clamp(onTop ? character.Top - gap - Height : character.Bottom + gap,
            workArea.Top, workArea.Bottom - Height);
        Margin = new Thickness(x, y, 0, 0);
        Body.Margin = onTop ? new Thickness(0, 0, 0, 7) : new Thickness(0, 7, 0, 0);
        Tail.VerticalAlignment = onTop ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        TailDirection.ScaleY = onTop ? 1 : -1;
        double end = Math.Max(0, Width - Tail.Width);
        double inset = Math.Min(11, end / 2);
        Tail.Margin = new Thickness(Math.Clamp(headX - x - Tail.Width / 2, inset, end - inset), 0, 0, 0);
    }

    internal void Dismiss()
    {
        _expiry.Stop();
        Visibility = Visibility.Collapsed;
        Message = string.Empty;
        ReplyText.Text = string.Empty;
    }
}
