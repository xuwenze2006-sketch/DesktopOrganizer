namespace DesktopOrganizer;

/// <summary>一次入口放置的障碍快照。只使用桌面坐标，不读取控件或文件系统。</summary>
internal sealed class FolderPortalPlacementPolicy(IEnumerable<Rect> obstacles)
{
    private const double CollapsedHeight = 112;
    private const double Clearance = 7;
    private const double ScanStep = 44;
    private readonly Rect[] _obstacles = obstacles.ToArray();

    public static double DisplayHeight(FolderPortalInfo portal) =>
        portal.IsCollapsed ? CollapsedHeight : portal.Height;

    public static Rect Bounds(FolderPortalInfo portal) =>
        new(portal.X, portal.Y, portal.Width, DisplayHeight(portal));

    public static IEnumerable<Rect> PortalBounds(IEnumerable<FolderPortalInfo> portals, string? excludedId = null)
    {
        foreach (FolderPortalInfo portal in portals)
        {
            if (!IsExcluded(portal, excludedId)) yield return Bounds(portal);
        }
    }

    private static bool IsExcluded(FolderPortalInfo portal, string? excludedId) =>
        !string.IsNullOrWhiteSpace(excludedId) &&
        string.Equals(portal.Id, excludedId, StringComparison.OrdinalIgnoreCase);

    // 网格寻找空位时会逐格调用。直接遍历，避免为每个候选格创建委托和迭代器。
    public static bool Intersects(List<FolderPortalInfo> portals, Rect bounds, string? excludedId)
    {
        foreach (FolderPortalInfo portal in portals)
        {
            if (!IsExcluded(portal, excludedId) && bounds.IntersectsWith(Bounds(portal))) return true;
        }
        return false;
    }

    public static bool Contains(List<FolderPortalInfo> portals, Point point)
    {
        foreach (FolderPortalInfo portal in portals)
        {
            if (Bounds(portal).Contains(point)) return true;
        }
        return false;
    }

    public bool IsAvailable(Rect candidate)
    {
        // 仅放置入口时留白。图标拖放和鼠标命中使用实际可见边界。
        candidate.Inflate(Clearance, Clearance);
        foreach (Rect obstacle in _obstacles)
        {
            if (candidate.IntersectsWith(obstacle)) return false;
        }
        return true;
    }

    public Point? FindAvailablePosition(DesktopGeometry geometry, double width, double height)
    {
        foreach (DesktopMonitorRegion monitor in geometry.Monitors.OrderByDescending(m => m.IsPrimary))
        {
            Rect area = monitor.WorkArea;
            for (double y = area.Top + 70; y + height <= area.Bottom; y += ScanStep)
            {
                for (double x = area.Left + 24; x + width <= area.Right; x += ScanStep)
                {
                    if (IsAvailable(new Rect(x, y, width, height))) return new Point(x, y);
                }
            }
        }
        return null;
    }
}
