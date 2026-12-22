using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    public static readonly SizeF CannonSize = new(180, 160);

    public static void DrawCannon(Graphics g, in Pose pose)
    {
        var state = g.Save();
        g.TranslateTransform(47, 7);
        DrawRider(g, pose, Wardrobe.Pirate);
        g.Restore(state);
    }

    private static void DrawRider(Graphics g, Pose rider, int id)
    {
        rider.Style = id - 2;
        rider.Walk = .2f;
        rider.Wave = 0;
        var p = Dress(rider);
        var c = p.Outfit!;
        g.InterpolationMode = InterpolationMode.Bilinear;
        int style = 1 + c.ShoeTexture(id);
        var rig = Rigs[style];
        var leg = p.Textures!.DisplayLeg(style, c, 0);
        SeatedLeg(1);
        switch (id)
        {
            case Wardrobe.Police: PatrolCar(g, p.Phase, p.Time); break;
            case 2: CandyCane(g, p.Time); break;
            case Wardrobe.Pirate: CannonBall(g, p.Time); break;
            case Wardrobe.Bunny: Champagne(g, p.Time); break;
            case Wardrobe.Nurse: Injector(g, p.Time); break;
            case Wardrobe.Stewardess: Jet(g, p.Time); break;
        }
        SeatedLeg(-1);
        DrawBody(g, p, id, 79, 0);

        void SeatedLeg(int side)
        {
            float length = Math.Clamp(c.Legs, 80, 200) / 100f;
            float hip = 52 + side * 6 * (1 + c.LegSpacing / 100f) + c.HorizontalOffset * .3f;
            float knee = hip + 20 * length;
            float y = 81 - side * 3;
            float ankle = knee + (5 + side * 4 + 3 * MathF.Sin(p.Time * 2 + side)) * length;
            float lower = y + 18 * length + (id == Wardrobe.Nurse && side > 0 ? 6 : 0);
            float foot = 174 * rig.Scale * (1 + (c.Heel - 100) * .006f);
            // Oberschenkel schräg nach vorn, Unterschenkel pendeln frei.
            if (id == Wardrobe.Police && side < 0 && (c.TwoPiece || c.OutfitStyle == 4))
            {
                var joint = g.Save();
                using var contour = new GraphicsPath();
                contour.AddEllipse(hip-5, 65, 16, 16);
                contour.AddRectangle(new RectangleF(hip+3, 64, 55, 40));
                contour.FillMode = FillMode.Winding;
                g.SetClip(contour, CombineMode.Intersect);
                Part(0, 270, rig.Hip, rig.Knee, hip-4, 74, knee, y, -.94f);
                g.Restore(joint);
            }
            else Part(0, 270, rig.Hip, rig.Knee, hip, 74, knee, y, -.94f);
            Part(270, 550, rig.Knee, rig.Ankle, knee, y - 2, ankle, lower, 0);
            Part(550, 724, rig.Ankle, rig.Ankle, ankle, lower, ankle, lower + foot, 0);

            void Part(int start, int end, int pivot, int next, float x, float top, float tx, float ty, float angle)
            {
                float dx = rig.Scale * MathF.Cos(angle), dy = rig.Scale * MathF.Sin(angle);
                PointF Edge(float cx, float cy, int offset) => new(cx + dx * offset, cy + dy * offset);
                int left = style * 543 - pivot;
                PointF[] corners = { Edge(x, top, left), Edge(x, top, left + 543), Edge(tx, ty + 1, style * 543 - next) };
                g.DrawImage(leg, corners, new RectangleF(0, start * leg.Height / 724f, leg.Width, (end - start + (end == 724 ? 0 : 14)) * leg.Height / 724f),
                    GraphicsUnit.Pixel, side > 0 ? FarLeg.Value : null);
            }
        }
    }

    private static void CannonBall(Graphics g, float time)
    {
        using var fuse = new Pen(Color.SandyBrown, 1.6f);
        g.DrawBezier(fuse, 34, 91, 24, 90, 23, 80, 13, 85);
        for (int i = 0; i < 32; i++)
        {
            float t = (time * 1.8f + i / 32f) % 1;
            float x = 13 - t * 51, y = 85 + t * (11 * MathF.Sin(i * 42) - 5);
            if (i % 3 == 0) Ellipse(g, Color.FromArgb((int)(70 * (1-t)), 187, 184, 176), x, y, 2 + t*5, 2 + t*4);
            else
            {
                using var spark = new Pen(Color.FromArgb((int)(255 * (1-t)), 255, 145 + i*3, 39), .55f);
                g.DrawLine(spark, x, y, x + 3, y + (85-y)*.1f);
            }
        }
        for (int i = 9; i > 0; i--) Ellipse(g, Color.FromArgb(190/i, 255, 162, 34), 13, 85, i, i);
        Ellipse(g, Color.LightYellow, 13, 85, 1.4f, 1.4f);
        using var path = new GraphicsPath();
        path.AddEllipse(26, 74, 58, 58);
        using var metal = new PathGradientBrush(path) {
            CenterPoint = new PointF(39, 90),
            InterpolationColors = new ColorBlend {
                Positions = new[] { 0f, .05f, .26f, .66f, .9f, 1f },
                Colors = new[] { Color.SlateGray, Color.FromArgb(31,39,50), Color.FromArgb(5,9,16),
                    Color.FromArgb(43,54,69), Color.FromArgb(115,137,156), Color.AliceBlue }
            }
        };
        g.FillPath(metal, path);
        using var rim = new Pen(Color.FromArgb(190, 255, 175, 83), .9f);
        g.DrawArc(rim, 26, 74, 58, 58, 165, 51);
    }
}
