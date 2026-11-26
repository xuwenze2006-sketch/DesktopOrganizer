namespace DesktopOrganizer;

// Projected ground-plane positions in the character's image. Height is measured
// in the renderer's world units (the standing character is about 2.65 tall).
internal sealed record RealtimePetGround(RealtimePetGround.Sole Left, RealtimePetGround.Sole Right,
    Point Cast, Point[] Stool)
{
    internal readonly record struct Sole(Point Ground, double Height);
    private readonly record struct CastPart(Point Start, Point End, double Radius);
    private CastPart[] Parts { get; init; } = [];

    internal static RealtimePetGround? Read(JsonElement frame)
    {
        if (!frame.TryGetProperty("ground", out var ground) || ground.ValueKind != JsonValueKind.Object ||
            !ground.TryGetProperty("feet", out var feet) || feet.ValueKind != JsonValueKind.Array || feet.GetArrayLength() != 2 ||
            !ground.TryGetProperty("cast", out var cast) || !TryPoint(cast, 2, out var end) ||
            !TrySole(feet[0], out var left) || !TrySole(feet[1], out var right) ||
            !ground.TryGetProperty("stool", out var stool) || stool.ValueKind != JsonValueKind.Array ||
            stool.GetArrayLength() is not (0 or 4)) return null;
        var legs = new Point[stool.GetArrayLength()];
        for (int i = 0; i < legs.Length; i++)
            if (!TryPoint(stool[i], 2, out legs[i])) return null;
        return new(left, right, end, legs) { Parts = ReadCastParts(ground) };
    }

    private static CastPart[] ReadCastParts(JsonElement ground)
    {
        if (!ground.TryGetProperty("castParts", out var parts) || parts.ValueKind != JsonValueKind.Array ||
            parts.GetArrayLength() is < 1 or > 12) return [];
        var result = new CastPart[parts.GetArrayLength()];
        int i = 0;
        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Array || part.GetArrayLength() != 3 ||
                !TryPoint(part[0], 2, out var start) || !TryPoint(part[1], 2, out var end) ||
                !Number(part[2], out var radius) || radius is <= 0 or > .2) return [];
            result[i++] = new(start, end, radius);
        }
        return result;
    }

    private static bool TryPoint(JsonElement value, int count, out Point point)
    {
        point = default;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count ||
            !Number(value[0], out var x) || !Number(value[1], out var y) ||
            Math.Abs(x) > 4 || Math.Abs(y) > 4) return false;
        point = new Point(x, y);
        return true;
    }

    private static bool Number(JsonElement value, out double number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out number) && double.IsFinite(number);
    }

    private static bool TrySole(JsonElement value, out Sole sole)
    {
        sole = default;
        if (!TryPoint(value, 3, out var point) || !Number(value[2], out var height)) return false;
        sole = new Sole(point, Math.Max(0, height));
        return true;
    }

    private static readonly Brush Contact = SoftShadow(155, 46, 32, 31);
    private static readonly Brush CastWarm = SoftShadow(255, 68, 49, 71);
    private static readonly Brush CastGrass = SoftShadow(255, 45, 60, 44);

    private static Brush SoftShadow(byte opacity, byte red, byte green, byte blue)
    {
        var brush = new RadialGradientBrush();
        foreach (var (position, weight) in new[] { (0.0, 1.0), (.43, .71), (.78, .22), (1.0, 0.0) })
            brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(opacity * weight), red, green, blue), position));
        brush.Freeze();
        return brush;
    }

    internal void Draw(DrawingContext dc, Rect body, Size stage, string scene, Brush mask)
    {
        double horizon = scene switch { "tiananmen" => .67, "tree-grass" => .73, "sunset" => .62, _ => 1 };
        if (horizon >= 1 || stage.Height <= 0 || body.Width <= 0 || body.Height <= 0) return;
        Point InStage(Point p) => new(body.X + p.X * body.Width, body.Y + p.Y * body.Height);
        Point left = InStage(Left.Ground), right = InStage(Right.Ground);
        Point basePoint = left + (right - left) * .5;
        double onGround = Math.Clamp((basePoint.Y / stage.Height - horizon) / .035, 0, 1);
        if (onGround <= 0) return;
        dc.PushOpacityMask(mask);
        dc.PushOpacity(onGround);

        // Sunlight casts a broad soft shadow away from the body; the dark, short
        // contact marks beneath the shoes disappear as the feet leave the paving.
        bool grass = scene == "tree-grass";
        var cast = grass ? CastGrass : CastWarm;
        // Group opacity caps the density where a sleeve crosses the torso.
        dc.PushOpacity((grass ? 86 : 108) / 255d);
        if (Parts.Length != 0)
        {
            foreach (var part in Parts)
                DrawCastPart(dc, cast, InStage(part.Start), InStage(part.End), body.Width * part.Radius);
        }
        else
        {
            Vector ray = InStage(Cast) - basePoint;
            double length = Math.Min(ray.Length, body.Width * .49);
            if (length > .1)
            {
                ray.Normalize();
                Point middle = basePoint + ray * (.41 * length);
                dc.PushTransform(new RotateTransform(Math.Atan2(ray.Y, ray.X) * 180 / Math.PI, middle.X, middle.Y));
                dc.DrawEllipse(cast, null, middle, length * .61 + body.Width * .026, body.Height * .022);
                dc.Pop();
            }
        }
        dc.Pop();
        void Footprint(Point point, double height)
        {
            double weight = 1 - Math.Clamp(height / .19, 0, 1);
            if (weight <= 0) return;
            dc.PushOpacity(weight);
            dc.DrawEllipse(Contact, null, point, body.Width * .036, body.Height * .009);
            dc.Pop();
        }
        Footprint(left, Left.Height);
        Footprint(right, Right.Height);
        foreach (var leg in Stool)
            dc.DrawEllipse(Contact, null, InStage(leg), body.Width * .019, body.Height * .006);
        dc.Pop();
        dc.Pop();
    }

    private static void DrawCastPart(DrawingContext dc, Brush brush, Point start, Point end, double radius)
    {
        // Orient the soft volume in floor coordinates before flattening it back
        // onto the paving. Even a forearm pointing at the camera stays foreshortened.
        const double depthScale = .22;
        var axis = new Vector(end.X - start.X, (end.Y - start.Y) / depthScale);
        double length = axis.Length;
        axis = length > .01 ? axis / length : new Vector(1, 0);
        Point center = start + (end - start) * .5;
        var matrix = new Matrix(axis.X, axis.Y * depthScale, -axis.Y, axis.X * depthScale, center.X, center.Y);
        dc.PushTransform(new MatrixTransform(matrix));
        dc.DrawEllipse(brush, null, default, length * .5 + radius, radius);
        dc.Pop();
    }
}
