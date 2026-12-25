using System.IO;
using System.Windows;
using System.Windows.Controls;
using Fixture = DesktopOrganizer.Tests.DesktopPathRefreshTests.Fixture;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PushPreviewRecoveryTests
{
    private const string Dragged = "dragged.txt";
    private const string Neighbor = "neighbor.txt";
    private const string Other = "other.txt";

    [STATestMethod]
    [DataRow("remove")]
    [DataRow("move")]
    [DataRow("insert")]
    [DataRow("replace")]
    public void Commit_ChangedLayoutRejectsOldShiftWithoutRewritingCurrentPositions(string change)
    {
        using var f = new Fixture(safeMode: false);
        var (dragged, neighbor) = Begin(f);
        var positions = f.Layout.FreeIcons;
        switch (change)
        {
            case "remove":
                positions.Remove(Other);
                break;
            case "move":
                positions[Neighbor].X = Cell(f, 5).X;
                break;
            case "insert":
                positions.Add("restored.txt", Cell(f, 2));
                break;
            case "replace":
                positions.Remove(Other);
                positions.Add("restored.txt", Cell(f, 2));
                break;
        }

        // 松手流程先取消旧动画，再基于本次拖动的起点重新计算落点。
        f.Invoke("CancelPushPreview", true);
        Preview(f);
        var current = positions.ToDictionary(p => p.Key, p => (p.Value.X, p.Value.Y));
        object[] args = [Dragged, dragged, -1];
        Assert.IsFalse((bool)f.Invoke("TryCommitPushPreview", args)!);
        Assert.AreEqual(0, (int)args[2]);
        Assert.HasCount(current.Count, positions);
        foreach (var (name, point) in current)
            Assert.AreEqual(point, (positions[name].X, positions[name].Y));
        Assert.AreEqual(positions[Neighbor].X, Canvas.GetLeft(neighbor));
        Assert.AreEqual(positions[Neighbor].Y, Canvas.GetTop(neighbor));
        Assert.IsNull(f.Field<object?>("_pushPreviewPositions"));
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Cancel_ReturnsNeighborToLatestModelEvenAfterLeavingPreview(bool leave)
    {
        using var f = new Fixture(safeMode: false);
        var (_, neighbor) = Begin(f);
        if (leave)
        {
            var empty = Cell(f, 8);
            f.Invoke("UpdatePushPreview", empty.X, empty.Y);
        }
        var latest = f.Layout.FreeIcons[Neighbor] = Cell(f, 6);
        f.Invoke("CancelPushPreview", true);
        f.Invoke("EndPushPreviewSession");
        Assert.AreEqual(latest.X, Canvas.GetLeft(neighbor));
        Assert.AreEqual(latest.Y, Canvas.GetTop(neighbor));
        Assert.IsFalse(neighbor.HasAnimatedProperties);
    }

    [STATestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void Commit_ValidPreviewMovesOnlyParticipantsIncludingTemporarySource(bool overflow)
    {
        using var f = new Fixture(safeMode: false);
        var (dragged, _) = Begin(f, overflow);
        var original = f.Layout.FreeIcons[Other];
        object[] args = [Dragged, dragged, -1];
        Assert.IsTrue((bool)f.Invoke("TryCommitPushPreview", args)!);
        Assert.AreEqual(1, (int)args[2]);
        Assert.AreEqual(Cell(f, 1).X, f.Layout.FreeIcons[Dragged].X);
        Assert.AreEqual(Cell(f, 2).X, f.Layout.FreeIcons[Neighbor].X);
        Assert.AreSame(original, f.Layout.FreeIcons[Other]);
    }

    private static (Border Dragged, Border Neighbor) Begin(Fixture f, bool overflow = false)
    {
        var workArea = new Rect(0, 0, 1200, 800);
        f.Set("_desktopGeometry", new DesktopGeometry(
        [
            new DesktopMonitorRegion { DeviceName = "TEST", Bounds = workArea, WorkArea = workArea, IsPrimary = true }
        ]));
        f.Layout.IsEditMode = f.Layout.SnapToGrid = f.Layout.PushReflowEnabled = true;
        var visuals = f.Field<Dictionary<string, FrameworkElement>>("_freeIconVisuals");
        Border Add(string name, int column)
        {
            var position = Cell(f, column);
            var path = Path.Combine(f.UserA, name);
            f.Items[name] = path;
            var visual = new Border { Tag = new IconTag { DisplayName = name, FullPath = path } };
            Canvas.SetLeft(visual, position.X);
            Canvas.SetTop(visual, position.Y);
            f.Layout.FreeIcons[name] = position;
            visuals[name] = visual;
            return visual;
        }
        var dragged = Add(Dragged, 0);
        var neighbor = Add(Neighbor, 1);
        Add(Other, 4);
        if (overflow) f.Layout.FreeIcons.Remove(Dragged);
        f.Invoke("BeginPushPreviewSession", dragged);
        Preview(f);
        Assert.AreEqual(Cell(f, 2).X, (double)neighbor.GetAnimationBaseValue(Canvas.LeftProperty));
        return (dragged, neighbor);
    }

    private static void Preview(Fixture f)
    {
        var target = Cell(f, 1);
        f.Invoke("UpdatePushPreview", target.X, target.Y);
    }

    private static IconPosition Cell(Fixture f, int column) =>
        (IconPosition)f.Invoke("GridCellToPosition", column, 0)!;
}
