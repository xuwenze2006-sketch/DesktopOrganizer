using System.Windows;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class DesktopAgendaPlacementTests
{
    [STATestMethod]
    public void CardStaysAtThePrimaryWorkAreaCornerAsItsContentGrows()
    {
        using var f = new DesktopPetTests.Fixture();
        var primary = new DesktopMonitorRegion { IsPrimary = true,
            Bounds = new Rect(250, 0, 500, 650), WorkArea = new Rect(270, 0, 480, 620) };
        // Windows coordinates have already been normalized to virtual-desktop client DIPs.
        var monitors = new DesktopGeometry([new() { Bounds = new Rect(0, 0, 250, 700) }, primary,
            new() { Bounds = new Rect(750, 0, 250, 700) }]);
        f.Set("_desktopGeometry", monitors);
        var card = f.Window.AgendaCard;
        card.Width = 280;
        card.Height = 60;
        card.Visibility = Visibility.Visible;
        f.Invoke("PositionDesktopAgenda");
        var first = MeasureBounds(f);
        Assert.AreEqual(primary.WorkArea.Right - 16, first.Right, 1);
        Assert.AreEqual(primary.WorkArea.Bottom - 16, first.Bottom, 1);

        card.Height = 150;
        var expanded = MeasureBounds(f);
        Assert.AreEqual(first.Bottom, expanded.Bottom, 1);
        Assert.IsTrue(expanded.Top < first.Top);
        Assert.IsTrue(primary.WorkArea.Contains(expanded));
    }

    [STATestMethod]
    public void SmallWorkAreaClampsBothDimensionsAndOnlyVisibleCardClaimsClicks()
    {
        using var f = new DesktopPetTests.Fixture();
        var work = new Rect(60, 20, 230, 100);
        f.Set("_desktopGeometry", new DesktopGeometry([new() { IsPrimary = true,
            Bounds = new Rect(0, 0, 1000, 700), WorkArea = work }]));
        var card = f.Window.AgendaCard;
        card.Width = 350;
        card.Height = 140;
        card.Visibility = Visibility.Visible;
        f.Invoke("PositionDesktopAgenda");
        var area = MeasureBounds(f);
        Assert.IsTrue(work.Contains(area));
        Assert.AreEqual(work.Width - 32, area.Width, 1);
        Assert.AreEqual(work.Height - 32, area.Height, 1);
        double y = area.Top + area.Height / 2;
        Assert.IsTrue(f.Hit(area.Right - 4, y));
        Assert.IsFalse(f.Hit(area.Right + 4, y));
        card.Visibility = Visibility.Collapsed;
        Assert.IsFalse(f.Hit(area.Right - 4, y));
    }

    private static Rect MeasureBounds(DesktopPetTests.Fixture fixture)
    {
        var root = fixture.Window.RootGrid;
        var bounds = fixture.Field<DesktopGeometry>("_desktopGeometry").CanvasBounds;
        root.Measure(bounds.Size);
        root.Arrange(bounds);
        root.UpdateLayout();
        var card = fixture.Window.AgendaCard;
        return new Rect(card.TranslatePoint(new Point(), root), card.RenderSize);
    }
}
