using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Legs = new(() => LoadSheet("WalkerLegs.png"));
    // Gelenkpositionen im 2172 × 724 Pixel großen Bildstreifen.
    private record struct Rig(int Hip, int Knee, int Ankle, float Scale);
    private static readonly Rig[] Rigs =
    {
        new(249, 226, 216, .045f),
        new(778, 760, 760, .057f),
        new(1310, 1285, 1287, .057f),
        new(1860, 1830, 1844, .057f)
    };

    private static readonly Lazy<ImageAttributes> FarLeg = new(() =>
    {
        var shade = new ImageAttributes();
        shade.SetColorMatrix(new ColorMatrix { Matrix00 = .73f, Matrix11 = .73f, Matrix22 = .76f });
        return shade;
    });

    private static void DrawLegs(Graphics g, in Pose p, int style, float top)
    {
        var mode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var rig = Rigs[style];
        var image = p.Textures?.Leg(style, p.Outfit!) ?? Legs.Value;
        int sourceX = p.Textures == null ? style * 543 : 0;
        float foot = 174 * rig.Scale * (1 + ((p.Outfit?.Heel ?? 100) - 100) * .006f);
        float thickness = Math.Clamp(p.Outfit?.Thickness ?? 100, 60, 200) / 100f;
        float spread = thickness * (style == 0 ? 5 : 3.6f) * (1 - .8f * p.Walk);
        var points = new PointF[3];
        for (int side = 1; side >= -1; side -= 2)
        {
            float stride = -side * MathF.Sin(p.Phase) * p.Walk;
            float lift = MathF.Max(0, -side * MathF.Cos(p.Phase)) * p.Walk;
            float hop = MathF.Min(5, p.Hop) * (side > 0 ? 1 : .2f);
            float hip = 55 + side * spread;
            if (style != 0 && p.Outfit?.Corset == true)
                hip = 55 + side * 4.8f * Math.Min(1.45f, thickness);
            float ankle = hip + stride * 10 - hop * 1.5f;
            float ankleY = 114 - foot - lift * 5 - hop;
            float knee = (hip + ankle) / 2 + lift * 5 + hop;
            float kneeY = top + (ankleY - top) * .49f - stride * lift * 2;
            var shade = side > 0 ? FarLeg.Value : null;

            // Die Schnittkanten bleiben waagerecht und überlappen sich leicht.
            // So folgt der Stoff dem Knie, während die Sohle beim Auftreten flach bleibt.
            Segment(0, 270, hip, top, knee, kneeY, rig.Hip, rig.Knee);
            Segment(270, 550, knee, kneeY, ankle, ankleY, rig.Knee, rig.Ankle);
            Segment(550, 724, ankle, ankleY, ankle, ankleY + foot, rig.Ankle, rig.Ankle);

            void Segment(int start, int end, float x, float y, float nextX, float nextY, int pivot, int nextPivot)
            {
                int left = style * 543;
                float origin = x - (pivot - left) * rig.Scale;
                points[0] = new(origin, y);
                points[1] = new(origin + 543 * rig.Scale, y);
                points[2] = new(nextX - (nextPivot - left) * rig.Scale, nextY + (end == 724 ? 0 : .8f));
                g.DrawImage(image, points, new RectangleF(sourceX, start, 543, end - start + (end == 724 ? 0 : 14)),
                    GraphicsUnit.Pixel, shade);
            }
        }
        g.InterpolationMode = mode;
    }
}
