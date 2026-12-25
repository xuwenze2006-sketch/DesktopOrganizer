using System.Windows;
using System.Windows.Input;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class PetWorkshopPlacementTests
{
    [STATestMethod]
    [DataRow(920, 690)]
    [DataRow(750, 530)]
    public void Drag_UsesPreviewCoordinatesAndTheFinalReleasePoint(int width, int height)
    {
        using var f = new Stage(width, height);
        var picker = f.Picker;
        Point at = f.CharacterPixel();
        var start = f.Pet.CharacterBounds;
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(-50, -30));
        Assert.AreEqual(start.Left - 50, f.Pet.CharacterBounds.Left, .01);
        Assert.AreEqual(start.Top - 30, f.Pet.CharacterBounds.Top, .01);
        Assert.IsTrue(picker.HasUnappliedChanges);
        Assert.IsFalse(picker.TryZoomStage(f.CharacterPixel(), 120));
        picker.MoveStageGesture(at + new Vector(-63, -42), released: true);
        Assert.IsFalse(picker.CancelStageDrag());
        Assert.AreEqual(-63d, picker.CharacterX.Value, .01);
        Assert.AreEqual(-42d, picker.CharacterY.Value, .01);
        Assert.AreEqual(0d, f.Saved.CharacterShiftX);
        Assert.AreEqual(0d, f.Saved.CharacterShiftY);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    [DataRow("escape")]
    [DataRow("lost")]
    [DataRow("hidden")]
    public void Cancel_DiscardsOnlyTheCurrentMoveAndIgnoresLateRelease(string reason)
    {
        using var f = new Stage();
        var picker = f.Picker;
        picker.CharacterScale.Value = .85;
        picker.CharacterX.Value = -13;
        var at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(-100, -75));
        Assert.AreNotEqual(-13d, picker.CharacterX.Value);
        if (reason == "lost")
            f.Pet.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.LostMouseCaptureEvent });
        else if (reason == "hidden") picker.PreviewStage.Visibility = Visibility.Collapsed;
        else Assert.IsTrue(picker.CancelStageDrag());
        picker.MoveStageGesture(at, released: true);
        Assert.IsFalse(picker.CancelStageDrag());
        Assert.AreEqual(-13d, picker.CharacterX.Value);
        Assert.AreEqual(0d, picker.CharacterY.Value);
        Assert.AreEqual(.85, picker.CharacterScale.Value);
        Assert.IsTrue(picker.HasUnappliedChanges);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    public void CharacterOnly_RejectsBackgroundAndFailedCapture()
    {
        using var f = new Stage();
        var picker = f.Picker;
        var background = f.FindPixel(p => f.Pet.ContainsOpaquePoint(p) && !f.Pet.ContainsCharacterPoint(p));
        var transparent = f.FindPixel(p => !f.Pet.ContainsOpaquePoint(p));
        foreach (var point in new[] { background, transparent })
        {
            Assert.IsFalse(picker.TryStartStageGesture(point, () => throw new InvalidOperationException("捕获了背景")));
            Assert.IsFalse(picker.TryZoomStage(point, 120));
        }
        Assert.IsFalse(picker.TryStartStageGesture(f.CharacterPixel(), () => false));
        picker.MoveStageGesture(new Point(220, 70), released: true);
        Assert.IsFalse(picker.HasUnappliedChanges);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
    }

    [STATestMethod]
    public void CaptureOrReleaseAfterSliderEdit_DoesNotMoveTheEditedCharacter()
    {
        using var f = new Stage();
        var picker = f.Picker;
        Assert.IsFalse(picker.TryStartStageGesture(f.CharacterPixel(), () =>
        {
            picker.CharacterX.Value = -40;
            return true;
        }));
        var at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(-55, -60));
        picker.CharacterX.Value = -20;
        picker.CharacterY.Value = 5;
        picker.MoveStageGesture(at, released: true);
        Assert.AreEqual(-20d, picker.CharacterX.Value);
        Assert.AreEqual(5d, picker.CharacterY.Value);
        Assert.IsFalse(picker.CancelStageDrag());
    }

    [STATestMethod]
    public void FullStageDuo_ZoomOutResizesOnFirstNotch()
    {
        using var f = new Stage();
        var picker = f.Picker;
        picker.Characters.SelectedValue = DesktopPetCatalog.SunsetDuoId;
        picker.CharacterScale.Value = 1.4;
        picker.UpdateLayout();
        Assert.IsTrue(picker.TryZoomStage(f.CharacterPixel(), -120));
        Assert.AreEqual(.95, picker.CharacterScale.Value, .001);
        Assert.AreEqual(342, f.Pet.CharacterBounds.Width, .01);
    }

    [STATestMethod]
    public void TapWhileAdjustingShowsTheReplyButDraggingKeepsTheControlsOpen()
    {
        using var f = new Stage();
        var picker = f.Picker;
        picker.PositionView.IsChecked = true;
        picker.PositionView.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.IsFalse(picker.InteractionTools.IsVisible);
        Point at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(-40, 0), released: true);
        Assert.IsTrue(picker.PositionTools.IsVisible);
        at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at, released: true);
        Assert.IsTrue(picker.InteractionTools.IsVisible);
        Assert.IsTrue(picker.RepeatAction.IsEnabled);
    }

    [STATestMethod]
    public void WithoutBackground_OnlyTapInteracts()
    {
        using var f = new Stage(scene: false);
        var picker = f.Picker;
        Point at = f.CharacterPixel();
        Assert.IsFalse(picker.TryZoomStage(at, -120));
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(80, 0), released: true);
        Assert.AreEqual("idle", f.Pet.CurrentClip);
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at, released: true);
        Assert.AreEqual("touchLoop", f.Pet.CurrentClip);
        Assert.IsFalse(picker.HasUnappliedChanges);
    }

    [STATestMethod]
    public void ZoomAndDrag_RespectBoundsAndStartFromRenderedPositionAtEdge()
    {
        using var f = new Stage();
        var picker = f.Picker;
        Assert.IsTrue(picker.TryZoomStage(f.CharacterPixel(), 120));
        Assert.AreEqual(1.05, picker.CharacterScale.Value, .001);
        Assert.IsTrue(picker.TryZoomStage(f.CharacterPixel(), 2400));
        Assert.AreEqual(1.6, picker.CharacterScale.Value);
        picker.CharacterX.Value = 240;
        var start = f.Pet.CharacterBounds.Left;
        Point at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(at + new Vector(-50, 0), released: true);
        Assert.AreEqual(start - 50, f.Pet.CharacterBounds.Left, .01);
        at = f.CharacterPixel();
        Assert.IsTrue(picker.TryStartStageGesture(at, () => true));
        picker.MoveStageGesture(new Point(-1000, 1000), released: true);
        Assert.AreEqual(0d, f.Pet.CharacterBounds.Left, .01);
        Assert.AreEqual(360d, f.Pet.CharacterBounds.Bottom, .01);
        Assert.IsTrue(picker.TryZoomStage(f.CharacterPixel(), -3600));
        Assert.AreEqual(.5, picker.CharacterScale.Value);
        Assert.AreEqual(1d, f.Saved.CharacterScale);
    }

    private sealed class Stage : IDisposable
    {
        internal DesktopPetLayoutInfo Saved { get; } = new() { SceneId = "tree-grass", CharacterId = "pixelpaws" };
        internal DesktopPetPicker Picker { get; }
        internal DesktopPetWidget Pet => Picker.PreviewStage.Children.OfType<DesktopPetWidget>().Single();
        private readonly FocusCountdownUiTests.OffscreenSource _source;

        internal Stage(int width = 920, int height = 690, bool scene = true)
        {
            Picker = new DesktopPetPicker(Saved.CharacterId, true, scene, Saved);
            _source = new(Picker);
            Picker.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
            Picker.Measure(new Size(width, height));
            Picker.Arrange(new Rect(0, 0, width, height));
            Picker.UpdateLayout();
        }

        internal Point CharacterPixel() => FindPixel(Pet.ContainsCharacterPoint);
        internal Point FindPixel(Func<Point, bool> predicate)
        {
            for (int x = 1; x < Pet.ActualWidth; x += 5)
            for (int y = 1; y < Pet.ActualHeight; y += 5)
                if (predicate(new Point(x, y))) return new Point(x, y);
            throw new InvalidOperationException("没有找到目标像素。");
        }

        public void Dispose()
        {
            Picker.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
            _source.Dispose();
        }
    }
}
