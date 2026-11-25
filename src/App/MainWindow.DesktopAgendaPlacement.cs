namespace DesktopOrganizer;

public partial class MainWindow
{
    private void PositionDesktopAgenda()
    {
        var work = GetPrimaryWorkArea();
        var canvas = _desktopGeometry.CanvasBounds;

        const double inset = 16;
        double insetX = work.Width > 2 * inset ? inset : 0;
        double insetY = work.Height > 2 * inset ? inset : 0;
        AgendaCard.MaxWidth = Math.Max(0, work.Width - 2 * insetX);
        AgendaCard.MaxHeight = Math.Max(0, work.Height - 2 * insetY);
        // Both rectangles use the desktop window's client DIPs, including monitors left of the primary.
        AgendaCard.Margin = new Thickness(0, 0,
            Math.Max(0, canvas.Right - work.Right) + insetX,
            Math.Max(0, canvas.Bottom - work.Bottom) + insetY);
    }

    private bool ContainsDesktopAgendaPoint(Point point)
    {
        if (!AgendaCard.IsVisible || !AgendaCard.IsHitTestVisible ||
            AgendaCard.ActualWidth <= 0 || AgendaCard.ActualHeight <= 0) return false;

        // AgendaCard is an immediate RootGrid child. Use the arranged offset without a visual-tree hit test.
        var offset = VisualTreeHelper.GetOffset(AgendaCard);
        return new Rect(offset.X, offset.Y, AgendaCard.ActualWidth, AgendaCard.ActualHeight).Contains(point);
    }
}
