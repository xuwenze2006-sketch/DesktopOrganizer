namespace DesktopOrganizer;

internal static class PetChatBubblePlacement
{
    internal static void Place(StudyPetChatWindow chat, MainWindow desktop, Rect character, DesktopMonitorRegion monitor, Rect? obstacle)
    {
        if (character.IsEmpty || monitor.WorkArea.IsEmpty || monitor.WorkArea.Width < 1 || monitor.WorkArea.Height < 1)
            return;

        var size = new Size(chat.Width, chat.Height);
        if (PresentationSource.FromVisual(desktop) is not HwndSource)
        {
            var local = Calculate(character, monitor.WorkArea, size, 1, 1, obstacle);
            chat.Left = (double.IsFinite(desktop.Left) ? desktop.Left : 0) + local.Bounds.X;
            chat.Top = (double.IsFinite(desktop.Top) ? desktop.Top : 0) + local.Bounds.Y;
            chat.SetBubbleAnchor(local.AbovePet, local.TipX);
            return;
        }

        // The desktop canvas and the chat HWND may be using different DPI transforms.
        // Resolve the anchor in screen pixels; the bubble and its tail use the target monitor's DIPs.
        Rect ToScreen(Rect rect) => new(desktop.PointToScreen(rect.TopLeft), desktop.PointToScreen(rect.BottomRight));
        var placement = Calculate(ToScreen(character), ToScreen(monitor.WorkArea), size, monitor.DpiX / 96d, monitor.DpiY / 96d,
            obstacle.HasValue ? ToScreen(obstacle.Value) : null);
        chat.SetBubbleAnchor(placement.AbovePet, placement.TipX);
        var bounds = placement.Bounds;
        if (PresentationSource.FromVisual(chat) is HwndSource source)
        {
            var origin = chat.PointToScreen(new Point());
            var dpi = VisualTreeHelper.GetDpi(chat);
            if (Math.Round(origin.X) == bounds.X && Math.Round(origin.Y) == bounds.Y &&
                Math.Round(chat.ActualWidth * dpi.DpiScaleX) == bounds.Width &&
                Math.Round(chat.ActualHeight * dpi.DpiScaleY) == bounds.Height) return;

            if (NativeMethods.SetDesktopWindowBounds(source.Handle, bounds.X, bounds.Y, bounds.Width, bounds.Height)) return;
        }

        // Give WPF an initial position before the chat has a handle. The host calls Place again on load.
        var relative = desktop.PointFromScreen(new Point(bounds.X, bounds.Y));
        chat.Left = desktop.Left + relative.X;
        chat.Top = desktop.Top + relative.Y;
    }

    internal static (Int32Rect Bounds, bool AbovePet, double TipX) Calculate(
        Rect character, Rect work, Size bubble, double scaleX, double scaleY, Rect? obstacle = null)
    {
        int width = Math.Max(1, (int)Math.Min(Math.Round(bubble.Width * scaleX), Math.Floor(work.Width)));
        int height = Math.Max(1, (int)Math.Min(Math.Round(bubble.Height * scaleY), Math.Floor(work.Height)));
        double headX = character.Left + character.Width / 2;
        double gap = 4 * scaleY;
        double above = character.Top - gap - work.Top;
        double below = work.Bottom - character.Bottom - gap;
        bool abovePet = above >= height || (below < height && above >= below);
        double left = Math.Clamp(headX - width / 2d, work.Left, work.Right - width);
        double Top(bool over) => Math.Clamp(over ? character.Top - gap - height : character.Bottom + gap, work.Top, work.Bottom - height);
        if (obstacle is { } toolbar && (abovePet ? below : above) >= height &&
            toolbar.IntersectsWith(new Rect(left, Top(abovePet), width, height)) &&
            !toolbar.IntersectsWith(new Rect(left, Top(!abovePet), width, height)))
        {
            abovePet = !abovePet;
        }
        double top = Top(abovePet);
        var bounds = new Int32Rect((int)Math.Round(left), (int)Math.Round(top), width, height);
        return (bounds, abovePet, Math.Clamp(headX - bounds.X, 0, width) / scaleX);
    }
}
