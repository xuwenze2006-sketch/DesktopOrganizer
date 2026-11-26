using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RealtimePetGroundTests
{
    [STATestMethod]
    public void OnlyThePlantedShoeDarkensThePavingAndTheShadowIsNotACharacterHit()
    {
        using var fixture = new DesktopPetTests.Fixture();
        DesktopPetWidget pet = PreparePlaza(fixture);
        var floating = Frame(1, 1);
        var planted = Frame(0, 1);
        var bare = Capture(fixture, planted with { Ground = null });
        var air = Capture(fixture, floating);
        var ground = Capture(fixture, planted);
        var body = pet.CharacterBounds;
        Point At(double x, double y) => new(body.X + x * body.Width, body.Y + y * body.Height);
        Point left = At(.40, .94), right = At(.63, .94), cast = At(.74, .93);
        Assert.IsTrue(Light(ground, left) + 35 < Light(air, left), "A planted shoe must darken the paving immediately beneath it.");
        Assert.AreEqual(Light(air, right), Light(ground, right), "The opposite shoe is still raised.");
        Assert.IsTrue(Light(air, cast) + 8 < Light(bare, cast), "Even a lifted character casts a soft shadow away from the light.");
        Assert.IsFalse(pet.ContainsCharacterPoint(left));
        Assert.IsFalse(pet.ContainsCharacterPoint(cast));
        if (Environment.GetEnvironmentVariable("DESKTOPORGANIZER_PET_SCENE_PROOF") is { Length: > 0 } directory)
            ExportSceneComparison(fixture, directory);
    }

    [STATestMethod]
    public void ProjectedClothingMovesTheCastWithoutMovingTheContactMarks()
    {
        using var fixture = new DesktopPetTests.Fixture();
        var pet = PreparePlaza(fixture);
        string low = "[[[0.59,0.94],[0.94,0.94],0.06]]";
        string high = "[[[0.59,0.88],[0.94,0.88],0.06]]";
        var first = Capture(fixture, Frame(0, 1, low));
        var second = Capture(fixture, Frame(0, 1, high));
        var body = pet.CharacterBounds;
        Point At(double x, double y) => new(body.X + x * body.Width, body.Y + y * body.Height);
        var firstCast = At(.76, .94);
        var secondCast = At(.76, .88);
        Assert.IsTrue(Light(first, firstCast) + 20 < Light(second, firstCast));
        Assert.IsTrue(Light(second, secondCast) + 20 < Light(first, secondCast));
        Assert.AreEqual(Light(first, At(.4, .94)), Light(second, At(.4, .94)));
        Assert.IsFalse(pet.ContainsCharacterPoint(secondCast));

        var malformed = Capture(fixture, Frame(0, 1, "[[[0.59,0.94],null,0.06]]"));
        var legacy = Capture(fixture, Frame(0, 1));
        CollectionAssert.AreEqual(Pixels(legacy), Pixels(malformed));
    }

    [STATestMethod]
    public void SceneCutoutAndHiddenBackgroundLeaveTheDesktopTransparent()
    {
        using var fixture = new DesktopPetTests.Fixture();
        DesktopPetWidget pet = PreparePlaza(fixture);
        var frame = Frame(0, 0, "[[[0.4,0.94],[0.90,0.94],0.09]]");
        pet.SetComposition("tiananmen", 1, 0, 60);
        var outside = Capture(fixture, frame);
        var control = Capture(fixture, frame with { Ground = null });
        Assert.AreEqual(0, Pixel(control, new Point(247, 342))[3], "The displaced footprints are outside the painted plaza.");
        CollectionAssert.AreEqual(Pixels(control), Pixels(outside), "Shadows must disappear over the transparent desktop.");
        pet.SetSceneEnabled(false);
        fixture.Measure(Scale);
        var isolated = Capture(fixture, frame);
        CollectionAssert.AreEqual(Pixels(Capture(fixture, frame with { Ground = null })), Pixels(isolated));
    }

    private const double Scale = 1.5;

    private static DesktopPetWidget PreparePlaza(DesktopPetTests.Fixture fixture)
    {
        fixture.Enable(DesktopPetCatalog.RealtimePartnerId);
        var pet = fixture.Pet;
        pet.AnimateCompanion = false;
        pet.SetSceneEnabled(true);
        pet.SetComposition("tiananmen");
        fixture.Measure(Scale);
        return pet;
    }

    private static RealtimePetFrame Frame(int leftHeight, int rightHeight, string? castParts = null)
    {
        using var json = JsonDocument.Parse($$$"""
            {"ground":{"feet":[[0.40,0.94,{{{leftHeight}}}],[0.63,0.94,{{{rightHeight}}}]],
                       {{{(castParts is null ? "" : "\"castParts\":" + castParts + ",")}}}
                       "cast":[0.94,0.925],"stool":[]}}
            """);
        var ground = RealtimePetGround.Read(json.RootElement);
        Assert.IsNotNull(ground);
        var pixels = new byte[4 * 4 * 4];
        pixels[2] = pixels[3] = 255;
        var image = BitmapSource.Create(4, 4, 96, 96, PixelFormats.Pbgra32, null, pixels, 16);
        image.Freeze();
        return new(image, pixels, .5, .5, "idle") { Ground = ground };
    }

    private static RenderTargetBitmap Capture(DesktopPetTests.Fixture fixture, RealtimePetFrame frame)
    {
        var pet = fixture.Pet;
        pet.PresentRealtimeFrame(frame);
        fixture.Window.RootGrid.UpdateLayout();
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawDrawing(VisualTreeHelper.GetDrawing(pet));
        var bitmap = new RenderTargetBitmap((int)(pet.ActualWidth * Scale), (int)(pet.ActualHeight * Scale),
            96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return bitmap;
    }

    private static byte[] Pixel(BitmapSource bitmap, Point p)
    {
        var pixel = new byte[4];
        bitmap.CopyPixels(new Int32Rect((int)(p.X * Scale), (int)(p.Y * Scale), 1, 1), pixel, 4, 0);
        return pixel;
    }

    private static int Light(BitmapSource bitmap, Point point) => Pixel(bitmap, point).Take(3).Sum(value => (int)value);

    private static byte[] Pixels(BitmapSource bitmap)
    {
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    private static void ExportSceneComparison(DesktopPetTests.Fixture fixture, string directory)
    {
        DesktopPetWidget pet = fixture.Pet;
        foreach (string pose in new[] { "idle", "raisedLoop" })
        foreach (string version in new[] { "before", "current" })
        {
            string prefix = Path.Combine(directory, version + "-" + pose);
            using var imageFile = File.OpenRead(prefix + ".png");
            var decoded = BitmapFrame.Create(imageFile, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var image = new FormatConvertedBitmap(decoded, PixelFormats.Pbgra32, null, 0);
            image.Freeze();
            using var points = JsonDocument.Parse(File.ReadAllText(prefix + "-anchors.json"));
            bool previous = version == "before";
            var ground = previous ? null : RealtimePetGround.Read(points.RootElement);
            if (!previous) Assert.IsNotNull(ground);
            var frame = new RealtimePetFrame(image, Pixels(image), .5, .5, pose) { Ground = ground };
            // The previous release drew a 168-DIP character at (168,137) on the explicitly chosen plaza.
            // Set the old origin explicitly so that the comparison survives future placement changes.
            pet.SetComposition("tiananmen", 1, 0, previous
                ? 137 - DesktopPetWidget.GetCharacterOffset(DesktopPetCatalog.RealtimePartnerId, true, "tiananmen").Y : 0);
            var bitmap = Capture(fixture, frame);
            Assert.AreEqual(540, bitmap.PixelWidth);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(prefix + "-wpf.png");
            encoder.Save(output);
        }
    }
}
