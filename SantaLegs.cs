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
        new(278, 262, 265, .045f),
        new(830, 778, 787, .057f),
        new(1336, 1320, 1298, .057f),
        new(1846, 1805, 1810, .057f),
        new(4*543+278, 4*543+255, 4*543+255, .057f),
        new(5*543+256, 5*543+236, 5*543+244, .057f),
        new(6*543+284, 6*543+260, 6*543+261, .057f)
    };

    private static readonly Lazy<ImageAttributes> FarLeg = new(() =>
    {
        var shade = new ImageAttributes();
        shade.SetColorMatrix(new ColorMatrix { Matrix00 = .73f, Matrix11 = .73f, Matrix22 = .76f });
        return shade;
    });

    private static void DrawLegs(Graphics g, in Pose p, int style, float top, bool skating = false, float ground = 114, bool swinging = false)
    {
        var mode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.Bilinear;
        if (p.Outfit != null && p.Textures != null)
            style = style == 0 ? 0 : 1 + p.Outfit.ShoeTexture(p.Style + 2);
        var rig = Rigs[style];
        bool bunny = style != 0 && p.Style == Wardrobe.Bunny - 2;
        bool cat = style != 0 && p.Style == Wardrobe.Cat - 2;
        var image = p.Textures?.DisplayLeg(style, p.Outfit!, (p.Style == Wardrobe.Police - 2 || p.Style == Wardrobe.Cyber - 2) ? Wardrobe.Police : cat ? Wardrobe.Cat : bunny ? Wardrobe.Bunny : 0) ?? Legs.Value;
        float scaleY = image.Height / 724f;
        int sourceX = p.Textures == null ? style * 543 : 0;
        float foot = 174 * rig.Scale * (1 + ((p.Outfit?.Heel ?? 100) - 100) * .006f);
        float thickness = Math.Clamp(p.Outfit?.Thickness ?? 100, 60, 200) / 100f;
        float spread = thickness * (style == 0 ? 5 : 3.6f) * (1 - .8f * p.Walk);
        var points = new PointF[3];
        for (int side = 1; side >= -1; side -= 2)
        {
            float stride = -side * MathF.Sin(p.Phase) * p.Walk * (p.StepScale > 0 ? p.StepScale : 1);
            float lift = MathF.Max(0, -side * MathF.Cos(p.Phase)) * p.Walk * (p.LiftScale > 0 ? p.LiftScale : 1);
            float hop = MathF.Min(5, p.Hop) * (side > 0 ? 1 : .2f);
            float hip = 55 + side * spread;
            if (cat)
                hip = 55 + side * 6.3f;
            // Der Rock der Hexe verdeckt die Hüftgelenke. Ihre Grundbreite darf
            // beim Gehen nicht mit der normalen Schrittverengung schrumpfen.
            else if (style != 0 && p.Style == Wardrobe.Witch - 2)
                hip = 55 + side * (6 + 1.3f * p.CorsetFit) * Math.Min(1.45f, thickness);
            else if (style != 0 && p.Style == Wardrobe.Pirate - 2)
                hip = 52.4f + side * 6.8f;
            else if (style != 0 && (p.Style == Wardrobe.Police - 2 || p.Style == Wardrobe.Cyber - 2))
                hip = 55.4f + side * 7.1f * (1 + (p.Outfit!.Hips - 100) * .002f);
            else if (p.Style >= Wardrobe.Nurse - 2)
                hip = 55 + side * 7.3f;
            else if (bunny)
                hip = 54 + side * 5.5f;
            else if (style != 0)
            {
                // Auch im Festkleid bleibt der Hüftabstand beim Laufen erhalten.
                float width = Math.Min(1.45f, thickness);
                hip = 55 + side * width * (5.5f + 1.8f * p.CorsetFit);
            }
            // Den Abstand um die Körpermitte skalieren, danach beide Beine gemeinsam verschieben.
            float center = bunny ? 54 : p.Style == Wardrobe.Pirate - 2 ? 52.4f : 55;
            float spacing = Math.Clamp(p.Outfit?.LegSpacing ?? 0, -20, 20) / 100f;
            hip += (hip - center) * spacing;
            hip += (p.Outfit?.HorizontalOffset ?? 0) * (style == 0 ? .43f : .30f);
            float ankle = hip + stride * 10 - hop * 1.5f;
            if (skating) ankle = hip + side * (6 + 4 * MathF.Sin(p.Time * 3));
            float ankleY = skating ? 106 : ground - foot - (skating ? 0 : lift * 5 + hop);
            float knee = (hip + ankle) / 2 + lift * 5 + hop;
            float kneeY = top + (ankleY - top) * .49f - stride * lift * 2;
            if (swinging)
            {
                // Zwei starre Glieder pro Bein. Die Füße folgen dem Pendel zeitversetzt.
                float length = Math.Max(10, (ground - top - foot) / 2);
                float swing = MathF.Sin(p.Phase - .5f * side);
                float thigh = .40f + .22f * side + .16f * swing;
                float shin = -.64f + .24f * side + .22f * swing;
                knee = hip + length * MathF.Sin(thigh);
                kneeY = top + length * MathF.Cos(thigh);
                ankle = knee + length * MathF.Sin(shin);
                ankleY = kneeY + length * MathF.Cos(shin);
            }
            var shade = side > 0 ? FarLeg.Value : null;

            // Die Schnittkanten bleiben waagerecht und überlappen sich leicht.
            // So folgt der Stoff dem Knie, während die Sohle beim Auftreten flach bleibt.
            if (swinging)
            {
                // Die Biegung auf einen kurzen Abschnitt um die Kniescheibe verteilen.
                float ax = knee + .2f * (hip - knee), ay = kneeY + .2f * (top - kneeY);
                float bx = knee + .2f * (ankle - knee), by = kneeY + .2f * (ankleY - kneeY);
                int a = (int)MathF.Round(.8f * rig.Knee + .2f * rig.Hip);
                int b = (int)MathF.Round(.8f * rig.Knee + .2f * rig.Ankle);
                Segment(0, 216, hip, top, ax, ay, rig.Hip, a);
                float mid = .25f * (ax + 2 * knee + bx);
                Segment(216, 270, ax, ay, mid, kneeY, a, rig.Knee);
                Segment(270, 326, mid, kneeY, bx, by, rig.Knee, b);
                Segment(326, 550, bx, by, ankle, ankleY, b, rig.Ankle);
            }
            else
            {
                Segment(0, 270, hip, top, knee, kneeY, rig.Hip, rig.Knee);
                Segment(270, 550, knee, kneeY, ankle, ankleY, rig.Knee, rig.Ankle);
            }
            if (skating) Skate(g, p.Textures!.RollerBoot(p.Outfit!), ankle, p.Time, side > 0);
            else Segment(550, 724, ankle, ankleY, ankle, ankleY + foot, rig.Ankle, rig.Ankle);

            void Segment(int start, int end, float x, float y, float nextX, float nextY, int pivot, int nextPivot)
            {
                int left = style * 543;
                float origin = x - (pivot - left) * rig.Scale;
                points[0] = new(origin, y);
                points[1] = new(origin + 543 * rig.Scale, y);
                points[2] = new(nextX - (nextPivot - left) * rig.Scale, nextY + (end == 724 ? 0 : .8f));
                g.DrawImage(image, points, new RectangleF(sourceX, start * scaleY, Math.Min(543, image.Width), (end - start + (end == 724 ? 0 : 14)) * scaleY),
                    GraphicsUnit.Pixel, shade);
            }
        }
        g.InterpolationMode = mode;
    }
}
