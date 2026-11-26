namespace DesktopOrganizer
{
    /// <summary>角色配套静态图层；冻结位图和命中缓存跨控件复用。</summary>
    internal static class DesktopPetScene
    {
        internal const double Size = 360;
        internal sealed record Layer(BitmapSource Image, byte[] Alpha);
        private static readonly Lazy<Layer> Back = new(() => Load("background.png"));
        private static readonly Lazy<Layer> Front = new(() => Load("foreground.png"));
        private static readonly Lazy<Layer> Sunset = new(() => Load("Assets/Scenes/SunsetDuo/background.png", fullPath: true));
        private static readonly Lazy<Layer> SunsetCard = new(() => Load("Assets/Pets/SunsetDuo/preview.png", fullPath: true));
        private static readonly Lazy<Layer> Tiananmen = new(() => Load("Assets/Scenes/Tiananmen/background.png", fullPath: true));
        private static readonly Lazy<BitmapSource> PlazaBackdrop = new(() => SoftenDistantPlaza(Tiananmen.Value.Image));
        private static readonly Lazy<Layer> PinkCard = new(() => Load("Assets/Pets/PinkHaired/preview.png", fullPath: true));
        internal static Layer Background => Back.Value;
        internal static Layer Foreground => Front.Value;
        internal static Layer SunsetPreview => SunsetCard.Value;
        internal static Layer PinkPreview => PinkCard.Value;
        internal sealed record Scene(string Id, string Name);
        internal static IReadOnlyList<Scene> BuiltInScenes { get; } = Array.AsReadOnly(new Scene[]
            { new("tree-grass", "树与草地"), new("tiananmen", "透明夕阳城楼"), new("sunset", "夕阳城楼") });
        private sealed record SceneSnapshot(DesktopPetLibrary.Snapshot Source, IReadOnlyList<Scene> Scenes);
        private static SceneSnapshot? _sceneSnapshot;
        internal static IReadOnlyList<Scene> Scenes
        {
            get
            {
                var source = DesktopPetLibrary.Shared.ReadSnapshot();
                var cached = Volatile.Read(ref _sceneSnapshot);
                if (cached is not null && ReferenceEquals(cached.Source, source)) return cached.Scenes;
                var next = CreateScenes(source);
                Volatile.Write(ref _sceneSnapshot, next);
                return next.Scenes;
            }
        }
        private static SceneSnapshot CreateScenes(DesktopPetLibrary.Snapshot source) => new(source,
            Array.AsReadOnly(BuiltInScenes.Concat(source.Assets.Where(a => a.Kind == "scene").Select(a => new Scene(a.Id, a.Name)))
                .Select(s => s with { Name = source.DisplayName(s.Id, s.Name) }).ToArray()));
        internal static string DefaultId(string characterId) => characterId switch
        { "pink-haired" => "tiananmen", DesktopPetCatalog.SunsetDuoId => "sunset", _ => "tree-grass" };
        internal static string ResolveId(string? sceneId, string characterId) => sceneId is "tree-grass" or "tiananmen" or "sunset"
            ? sceneId : sceneId is not null && DesktopPetLibrary.Shared.FindAsset(sceneId)?.Kind == "scene"
                ? sceneId : DefaultId(characterId);
        internal static Layer GetBackground(string sceneId) => sceneId switch
        { "tree-grass" => Background, "tiananmen" => Tiananmen.Value, "sunset" => Sunset.Value,
            _ => DesktopPetLibrary.Shared.GetImage(sceneId) };
        internal static BitmapSource GetBackdrop(string sceneId, bool realtime) =>
            realtime && sceneId == "tiananmen" ? PlazaBackdrop.Value : GetBackground(sceneId).Image;

        private static BitmapSource SoftenDistantPlaza(BitmapSource source)
        {
            // Filter premultiplied colours so transparent pixels cannot bleed into the roofline.
            // Restore the original silhouette and keep the brickwork at the character's feet in focus.
            int width = source.PixelWidth, height = source.PixelHeight, stride = width * 4;
            var premultiplied = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            var reduced = new TransformedBitmap(premultiplied, new ScaleTransform(1.0 / 6, 1.0 / 6));
            var enlarged = new TransformedBitmap(reduced,
                new ScaleTransform((double)width / reduced.PixelWidth, (double)height / reduced.PixelHeight));
            var softened = new FormatConvertedBitmap(enlarged, PixelFormats.Bgra32, null, 0);
            var original = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[stride * height];
            original.CopyPixels(pixels, stride, 0);
            int rows = (int)(height * .74);
            var distant = new byte[stride * rows];
            softened.CopyPixels(new Int32Rect(0, 0, width, rows), distant, stride, 0);
            for (int y = 0; y < rows; y++)
            {
                double depth = Math.Clamp((.74 - (y + .5) / height) / .16, 0, 1);
                depth *= depth * (3 - 2 * depth);
                int texture = (int)(128 * depth);
                int haze = (int)(8 * depth);
                // Local golden air light in BGR order, fading out toward the paving.
                for (int i = y * stride; i < (y + 1) * stride; i += 4)
                {
                    if (pixels[i + 3] == 0 || distant[i + 3] == 0) continue;
                    pixels[i] = Blend(pixels[i], distant[i], 173, texture, haze);
                    pixels[i + 1] = Blend(pixels[i + 1], distant[i + 1], 200, texture, haze);
                    pixels[i + 2] = Blend(pixels[i + 2], distant[i + 2], 226, texture, haze);
                }
            }
            var result = BitmapSource.Create(width, height, source.DpiX, source.DpiY, PixelFormats.Bgra32,
                null, pixels, stride);
            result.Freeze();
            return result;

            static byte Blend(int original, int soft, int air, int texture, int haze) =>
                (byte)((original * (256 - texture - haze) + soft * texture + air * haze + 128) >> 8);
        }
        internal static bool ContainsScenePoint(Point point, Size size, string sceneId)
        {
            if (size.Width <= 0 || size.Height <= 0 || point.X < 0 || point.Y < 0 || point.X >= size.Width || point.Y >= size.Height) return false;
            Layer back = GetBackground(sceneId);
            int x = (int)(point.X * back.Image.PixelWidth / size.Width), y = (int)(point.Y * back.Image.PixelHeight / size.Height);
            int alpha = back.Alpha[y * back.Image.PixelWidth + x];
            if (sceneId != "tree-grass") return alpha > 32;
            int fx = (int)(point.X * Foreground.Image.PixelWidth / size.Width), fy = (int)(point.Y * Foreground.Image.PixelHeight / size.Height);
            return alpha + Foreground.Alpha[fy * Foreground.Image.PixelWidth + fx] * (255 - alpha) / 255 > 32;
        }
        internal static bool HasForeground(string characterId) => characterId is not ("pink-haired" or DesktopPetCatalog.SunsetDuoId);
        internal static Layer BackgroundFor(string characterId) => characterId switch
        {
            "pink-haired" => Tiananmen.Value,
            DesktopPetCatalog.SunsetDuoId => Sunset.Value,
            _ => Background
        };
        internal static string NameFor(string characterId) => Scenes.First(s => s.Id == DefaultId(characterId)).Name;

        internal static bool ContainsOpaquePoint(Point point, Size size, string characterId = DesktopPetWidget.CatCharacterId)
        {
            if (size.Width <= 0 || size.Height <= 0 || point.X < 0 || point.Y < 0 ||
                point.X >= size.Width || point.Y >= size.Height) return false;
            Layer background = BackgroundFor(characterId);
            int x = (int)(point.X * background.Image.PixelWidth / size.Width);
            int y = (int)(point.Y * background.Image.PixelHeight / size.Height);
            int index = y * background.Image.PixelWidth + x;
            int back = background.Alpha[index];
            if (!HasForeground(characterId)) return back > 32;
            return back + Foreground.Alpha[index] * (255 - back) / 255 > 32;
        }

        private static Layer Load(string name, bool fullPath = false)
        {
            using Stream stream = VPetAnimation.OpenResource(fullPath ? name : "Assets/Scenes/TreeGrass/" + name);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            converted.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
            var alpha = new byte[bitmap.PixelWidth * bitmap.PixelHeight];
            for (int i = 0; i < alpha.Length; i++) alpha[i] = pixels[i * 4 + 3];
            return new Layer(bitmap, alpha);
        }
    }
}
