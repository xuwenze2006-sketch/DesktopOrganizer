namespace DesktopOrganizer;

internal static class StudyReminderScreen
{
    private const double Margin = 16;

    internal static void Place(StudyReminderWindow window, Window organizer, DesktopGeometry geometry,
        Point petPosition, IntPtr organizerHandle, IntPtr desktopHost)
    {
        var foreground = NativeMethods.GetForegroundApplicationMonitorName(organizerHandle, desktopHost);
        var monitor = SelectMonitor(geometry, foreground, petPosition);
        var work = monitor.WorkArea;
        window.Left = organizer.Left + Math.Max(work.Left, work.Right - window.Width - Margin);
        window.Top = organizer.Top + Math.Max(work.Top, work.Bottom - window.Height - Margin);

        if (!geometry.HasMixedDpi || PresentationSource.FromVisual(organizer) is null) return;

        // The desktop canvas and this new top-level window can have different DPI transforms.
        var pixels = new Rect(organizer.PointToScreen(work.TopLeft), organizer.PointToScreen(work.BottomRight));
        var bounds = PixelBounds(pixels, new Size(window.Width, window.Height), monitor.DpiX, monitor.DpiY);
        window.Loaded += (_, _) => NativeMethods.SetDesktopWindowBounds(new WindowInteropHelper(window).Handle,
            bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    internal static DesktopMonitorRegion SelectMonitor(DesktopGeometry geometry, string? foreground, Point petPosition)
        => geometry.Monitors.FirstOrDefault(m => string.Equals(m.DeviceName, foreground, StringComparison.OrdinalIgnoreCase))
            ?? geometry.FindMonitorForPoint(petPosition);

    internal static Int32Rect PixelBounds(Rect work, Size windowSize, uint dpiX, uint dpiY)
    {
        var scaleX = dpiX / 96d;
        var scaleY = dpiY / 96d;
        return new Int32Rect(
            (int)Math.Round(Math.Max(work.Left, work.Right - (windowSize.Width + Margin) * scaleX)),
            (int)Math.Round(Math.Max(work.Top, work.Bottom - (windowSize.Height + Margin) * scaleY)),
            (int)Math.Round(windowSize.Width * scaleX), (int)Math.Round(windowSize.Height * scaleY));
    }
}
