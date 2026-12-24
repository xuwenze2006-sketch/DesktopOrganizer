using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopOrganizer.Tests;

[TestClass]
public sealed class RealtimePetBackdropTests
{
    [STATestMethod]
    public void PlazaDepthSoftensDistantTilesButPreservesTheCutoutAndNearPaving()
    {
        using var fixture = new DesktopPetTests.Fixture();
        var original = DesktopPetScene.GetBackground("tiananmen").Image;
        var backdrop = DesktopPetScene.GetBackdrop("tiananmen", realtime: true);
        Assert.IsTrue(backdrop.IsFrozen);
        Assert.AreSame(backdrop, DesktopPetScene.GetBackdrop("tiananmen", realtime: true));
        Assert.AreSame(original, DesktopPetScene.GetBackdrop("tiananmen", realtime: false));
        foreach (string scene in new[] { "sunset", "tree-grass" })
            Assert.AreSame(DesktopPetScene.GetBackground(scene).Image, DesktopPetScene.GetBackdrop(scene, realtime: true));

        int width = original.PixelWidth, height = original.PixelHeight;
        Assert.AreEqual(width, backdrop.PixelWidth);
        Assert.AreEqual(height, backdrop.PixelHeight);
        var before = Pixels(original);
        var after = Pixels(backdrop);
        for (int i = 3; i < before.Length; i += 4)
            if (before[i] != after[i]) Assert.Fail($"Silhouette changed at pixel {i / 4}.");
        int paving = width * 4 * (height * 3 / 4);
        Assert.IsTrue(before.AsSpan(paving).SequenceEqual(after.AsSpan(paving)));
        Assert.IsTrue(TileContrast(after) < TileContrast(before) * .8, "Distant tile detail must recede behind the cap.");

        long TileContrast(byte[] pixels)
        {
            long total = 0;
            for (int y = height * 38 / 100; y < height * 46 / 100; y++)
                for (int x = width * 38 / 100; x < width * 73 / 100; x++)
                {
                    int i = (y * width + x) * 4 + 1;
                    total += Math.Abs(pixels[i] - pixels[i + 4]) + Math.Abs(pixels[i] - pixels[i + width * 4]);
                }
            return total;
        }
    }

    private static byte[] Pixels(BitmapSource image)
    {
        var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
        converted.CopyPixels(pixels, image.PixelWidth * 4, 0);
        return pixels;
    }
}
