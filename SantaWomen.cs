using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Die drei Weihnachtsfrauen: rotes Samtkleid mit Geschenk, grüne Elfe mit Lolli, gestreiftes Kleid mit Türkranz.
/// Gleicher Aufbau (Beine mit Knie, Kleid, Haare, Kopf), Unterschiede stehen im <see cref="Look"/>.
/// </summary>
internal static partial class SantaArt
{
    public const int WomanStyles = 3;

    private enum HairStyle { Long, Braid, Curls }
    private enum Prop { Gift, Lollipop, Wreath }

    private sealed record Look(Color Cloth, Color ClothDark, Color ClothLight, Color Hair, Color HairDark, Color HairLight,
        Color Tights, bool StripedTights, Color Boot, Color BootLight, Color Iris, Color Glove, HairStyle Style, Prop Prop, bool StripedDress, bool Elf);

    private static readonly Color ShadeWhite = Color.FromArgb(214, 218, 230);

    private static readonly Look[] Looks =
    {
        new(Color.FromArgb(200, 24, 38), Color.FromArgb(128, 10, 24), Color.FromArgb(242, 84, 88),
            Color.FromArgb(112, 62, 36), Color.FromArgb(70, 36, 22), Color.FromArgb(178, 112, 66),
            Color.FromArgb(246, 238, 232), false, Color.FromArgb(176, 18, 32), Color.FromArgb(236, 96, 100),
            Color.FromArgb(110, 66, 34), White, HairStyle.Long, Prop.Gift, false, false),
        new(Color.FromArgb(26, 128, 66), Color.FromArgb(10, 74, 38), Color.FromArgb(92, 190, 116),
            Color.FromArgb(238, 196, 98), Color.FromArgb(190, 138, 54), Color.FromArgb(255, 232, 164),
            White, true, Color.FromArgb(18, 104, 52), Color.FromArgb(92, 190, 116),
            Color.FromArgb(40, 130, 90), Color.FromArgb(206, 32, 41), HairStyle.Braid, Prop.Lollipop, false, true),
        new(Color.FromArgb(206, 28, 42), Color.FromArgb(140, 14, 28), Color.FromArgb(240, 90, 92),
            Color.FromArgb(184, 72, 30), Color.FromArgb(126, 40, 18), Color.FromArgb(236, 132, 72),
            Color.FromArgb(200, 28, 42), false, Color.FromArgb(246, 246, 250), White,
            Color.FromArgb(52, 110, 170), White, HairStyle.Curls, Prop.Wreath, true, false),
    };

    public static void DrawWoman(Graphics g, in Pose p)
    {
        var k = Looks[(p.Style % WomanStyles + WomanStyles) % WomanStyles];
        float swing = MathF.Sin(p.Phase) * p.Walk;
        float bob = -MathF.Abs(MathF.Cos(p.Phase)) * 1.6f * p.Walk - (1 - p.Walk) * (MathF.Sin(p.Time * 2.2f) * 0.35f + 0.35f);
        float shrink = 1 - p.Hop * 0.03f;
        for (int i = 3; i >= 1; i--) Ellipse(g, Color.FromArgb(26, 0, 0, 0), 55, 114, (11 + i * 4) * shrink, 2 + i * 1.1f);

        var s = g.Save();
        g.TranslateTransform(0, -p.Hop);
        // Haar und Stoff schwingen den Schritten nach
        float sway = MathF.Sin(p.Time * 2.4f) * 0.7f - MathF.Sin(p.Phase - 0.6f) * 2 * p.Walk + p.Hop * 0.15f;

        WomanLeg(g, k, 57, 74 + bob, p.Phase + MathF.PI, p.Walk, p.Hop, back: true);
        WomanLeg(g, k, 53.5f, 74 + bob, p.Phase, p.Walk, p.Hop, back: false);

        g.TranslateTransform(0, bob);
        HairBack(g, k, sway);

        // hinterer Arm: winkt, hält das Geschenk mit oder schwingt
        if (p.Wave > 0) WomanArm(g, k, 59, 46, 64 + 6 * p.Wave, 56 - 8 * p.Wave, 70 + (12 + MathF.Sin(p.Time * 9) * 4) * p.Wave, 62 - 31 * p.Wave, back: true);
        else if (k.Prop == Prop.Gift) WomanArm(g, k, 59, 46, 64, 56, 73, 57, back: true);
        else WomanArm(g, k, 59, 46, 61 + swing * 3, 55, 62 + swing * 8, 64, back: true);

        Dress(g, k, swing + p.Flare * 1.5f, p.Flare);
        if (k.Prop == Prop.Gift) WomanGift(g, 79, 53 + swing * 0.6f);
        if (k.Prop == Prop.Wreath) Wreath(g, 69 + swing, 77, sway);
        WomanHead(g, k, 57, 28, p);
        HairFront(g, k, sway);
        WomanHat(g, k, 57, 28, p, sway);   // zuletzt, damit die Haare den Namen nicht verdecken

        // vorderer Arm
        switch (k.Prop)
        {
            case Prop.Gift: WomanArm(g, k, 50, 46, 55, 58, 69, 58, back: false); break;
            case Prop.Lollipop:
                Lollipop(g, 74, 50 + swing * 0.5f);
                WomanArm(g, k, 50, 46, 54, 58, 68, 55 + swing * 0.5f, back: false);
                break;
            default: WomanArm(g, k, 50, 46, 54, 57, 64 + swing, 64, back: false); break;
        }
        g.Restore(s);
    }

    // ------------------------------------------------------------ Beine

    private static void WomanLeg(Graphics g, Look k, float hipX, float hipY, float phase, float walk, float hop, bool back)
    {
        float ax = hipX + MathF.Sin(phase) * 10 * walk + (back ? 1 : -1) * (1 - walk) - MathF.Min(hop, 5) * (back ? 1.6f : 0.2f);
        float lift = MathF.Max(0, MathF.Cos(phase)) * 6 * walk + MathF.Min(hop, 5) * (back ? 1.1f : 0.2f);
        float ay = 107 - lift;
        // Knie aus Ober- und Unterschenkellänge
        const float L = 17.2f;
        float dx = ax - hipX, dy = ay - hipY, d = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        float bend = MathF.Sqrt(MathF.Max(0.3f, L * L - d * d / 4));
        float kx = hipX + dx / 2 + dy / d * bend, ky = hipY + dy / 2 - dx / d * bend;

        var tights = back ? Shade(k.Tights, 0.86f) : k.Tights;
        Limb(g, tights, 7.4f, hipX, hipY, kx, ky);
        Limb(g, tights, 6.2f, kx, ky, ax, ay);
        if (k.StripedTights)
        {
            using var stripe = new Pen(back ? DarkRed : Red, 7.4f) { DashPattern = new[] { 0.36f, 0.36f } };
            g.DrawLine(stripe, hipX, hipY, kx, ky);
            stripe.Width = 6.4f;
            stripe.DashPattern = new[] { 0.42f, 0.42f };
            g.DrawLine(stripe, kx, ky, ax, ay);
        }
        else if (!back)
            using (var shine = new Pen(Color.FromArgb(70, 255, 255, 255), 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(shine, kx + 1.2f, ky + 2, ax + 1.2f, ay - 6);

        var boot = back ? Shade(k.Boot, 0.78f) : k.Boot;
        float top = k.Elf ? 0.86f : 0.45f;   // Stiefelschaft bis zur halben Wade, Elfenschuhe nur bis zum Knöchel
        float bx = kx + (ax - kx) * top, by = ky + (ay - ky) * top;
        if (!k.Elf) Limb(g, boot, 7.6f, bx, by, ax, ay);

        var s = g.Save();
        g.TranslateTransform(ax, ay);
        g.RotateTransform(lift * 3 * (MathF.Sin(phase) < 0 ? 1 : -0.6f));
        using (var foot = new GraphicsPath())
        {
            if (k.Elf)
            {
                foot.AddLine(-4, -5, 3.5f, -5);
                foot.AddBezier(3.5f, -5, 5, 0, 13, 2, 15, -5);
                foot.AddBezier(17, -4, 17, 4, 9, 5.5f, 3, 5.5f);
                foot.AddLine(-4.5f, 5.5f, -4.5f, 0);
            }
            else
            {
                foot.AddLine(-3.8f, -3, 3.8f, -3);
                foot.AddBezier(3.8f, -1, 5, 2, 9.5f, 2, 10.5f, 5.5f);
                foot.AddLine(3, 5.5f, 0, 3.5f);
                foot.AddLine(-2, 5.5f, -4.3f, 5.5f);
            }
            foot.CloseFigure();
            using var b = new SolidBrush(boot);
            g.FillPath(b, foot);
            if (!k.StripedDress) { } else Outline(g, foot);   // weiße Stiefel brauchen eine Kontur
        }
        if (k.Elf) { Ellipse(g, Gold, 15.3f, -6, 2.1f, 2.1f); Ellipse(g, Color.FromArgb(255, 240, 180), 14.7f, -6.6f, 0.7f, 0.7f); }
        g.Restore(s);

        if (!back && !k.Elf)
            using (var shine = new Pen(Color.FromArgb(k.StripedDress ? 0 : 120, k.BootLight), 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                g.DrawLine(shine, bx + 1.6f, by + 3, ax + 1.4f, ay - 2);
        // Fellrand quer zum Bein
        float lx = ax - kx, ly = ay - ky, ll = MathF.Max(1, MathF.Sqrt(lx * lx + ly * ly));
        lx /= ll; ly /= ll;
        Fluff(g, bx - ly * 3.6f, by + lx * 3.6f, bx, by + 0.4f, bx + ly * 3.6f, by - lx * 3.6f, 2.2f, 4, back);
        if (k.StripedDress && !back) Bow(g, bx + 3, by + 3.5f, 0.55f, Red, DarkRed);
    }

    // ------------------------------------------------------------ Kleid

    private static void Dress(Graphics g, Look k, float swing, float flare)
    {
        float l = 37 - swing - flare * 7, r = 75 + swing + flare * 7, hem = 82 - flare * 2.5f;
        using var bodice = new GraphicsPath();
        bodice.AddBezier(48, 42, 46, 48, 48, 55, 49, 60);
        bodice.AddLine(49, 60, 62, 60);
        bodice.AddBezier(62, 60, 64, 55, 66, 50, 61.5f, 42);
        bodice.CloseFigure();
        using var skirt = new GraphicsPath();
        skirt.AddBezier(49, 59, 47, 67, 41, 74, l, hem);
        skirt.AddBezier(l, hem, 46, hem + 5, 65, hem + 5, r, hem);
        skirt.AddBezier(r, hem, 71, 74, 65, 67, 62, 59);
        skirt.CloseFigure();

        // Samt: Licht von rechts oben, dunkle linke Seite
        using (var b = new LinearGradientBrush(new RectangleF(30, 40, 52, 50), k.ClothDark, k.Cloth, 0f))
        {
            b.InterpolationColors = new ColorBlend
            {
                Colors = new[] { k.ClothDark, k.Cloth, k.ClothLight, k.Cloth, k.ClothDark },
                Positions = new[] { 0f, 0.36f, 0.6f, 0.74f, 1f },
            };
            g.FillPath(b, skirt);
            g.FillPath(b, bodice);
        }
        var s = g.Save();
        g.SetClip(skirt, CombineMode.Intersect);
        if (k.StripedDress)
        {
            using var w = new SolidBrush(Color.FromArgb(245, White));
            for (int i = 0; i < 6; i++)
            {
                float a = (i + 0.1f) / 6, c = (i + 0.6f) / 6, x0 = 49, x1 = 62;
                g.FillPolygon(w, new PointF[] { new(x0 + (x1 - x0) * a, 59), new(x0 + (x1 - x0) * c, 59), new(l + (r - l) * c, hem + 6), new(l + (r - l) * a, hem + 6) });
            }
        }
        // Falten: dunkle Senke mit hellem Grat daneben
        using (var dark = new Pen(Color.FromArgb(k.StripedDress ? 45 : 95, k.ClothDark), 2.4f) { StartCap = LineCap.Round })
        using (var light = new Pen(Color.FromArgb(k.StripedDress ? 50 : 75, 255, 255, 255), 1.1f) { StartCap = LineCap.Round })
            foreach (float t in new[] { 0.22f, 0.42f, 0.62f, 0.82f })
            {
                float x0 = 50 + 11 * t, x1 = l + (r - l) * t;
                g.DrawBezier(dark, x0, 63, x0 + (x1 - x0) * 0.3f, 69, x1 + 1, 75, x1, hem + 4);
                g.DrawBezier(light, x0 + 1.8f, 64, x0 + 2 + (x1 - x0) * 0.3f, 69, x1 + 3, 75, x1 + 2.2f, hem + 4);
            }
        g.Restore(s);
        if (k.StripedDress)
        {
            s = g.Save();
            g.SetClip(bodice, CombineMode.Intersect);
            using var w = new Pen(Color.FromArgb(245, White), 2.1f);
            for (float x = 48; x < 67; x += 4.3f) g.DrawBezier(w, x, 41, x + 1.5f, 47, x + 1.2f, 54, x * 0.75f + 14, 61);
            g.Restore(s);
        }
        Outline(g, skirt);
        Outline(g, bodice);

        Fluff(g, l, hem, 56, hem + 7, r, hem, 3.1f, 15, false);
        // Gürtel
        if (k.StripedDress)
        {
            Round(g, Red, 48, 57.6f, 15, 4, 1.4f);
            Bow(g, 57, 59.5f, 0.85f, Red, DarkRed);
        }
        else
        {
            Round(g, Black, 48, 57.4f, 15, 4.6f, 1.3f);
            Round(g, Gold, 55, 56.5f, 6.4f, 6.4f, 1.3f);
            Round(g, Black, 56.7f, 58.3f, 3, 2.8f, 0.6f);
        }
        // Kragen
        if (k.Elf)
        {
            using var b = new SolidBrush(Red);
            for (int i = 0; i < 4; i++) g.FillPolygon(b, new PointF[] { new(46 + i * 4.6f, 41), new(51.4f + i * 4.6f, 41), new(48.8f + i * 4.6f, 48.5f) });
            for (int i = 0; i < 3; i++) Ellipse(g, Gold, 58, 49.5f + i * 2.8f, 0.9f, 0.9f);
        }
        Fluff(g, 47.5f, 41.5f, 55, 45.5f, 62.5f, 41.5f, 2.7f, 7, false);
    }

    // ------------------------------------------------------------ Arme

    private static void WomanArm(Graphics g, Look k, float x1, float y1, float ex, float ey, float x2, float y2, bool back)
    {
        var c = back ? k.ClothDark : k.Cloth;
        using (var path = new GraphicsPath())
        {
            path.AddLine(x1, y1, ex, ey);
            path.AddLine(ex, ey, x2, y2);
            if (!back)
                using (var o = new Pen(Line, 7.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round }) g.DrawPath(o, path);
            using var pen = new Pen(c, 6.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawPath(pen, path);
            if (k.StripedDress)
                using (var w = new Pen(back ? ShadeWhite : White, 6.2f) { LineJoin = LineJoin.Round, DashPattern = new[] { 0.32f, 0.4f } }) g.DrawPath(w, path);
            else if (!back)
                using (var hi = new Pen(Color.FromArgb(120, k.ClothLight), 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(hi, x1 + 1, y1 - 0.5f, ex + 1, ey - 1.6f);
        }
        float dx = x2 - ex, dy = y2 - ey, len = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        dx /= len; dy /= len;
        var glove = back ? Shade(k.Glove, 0.86f) : k.Glove;
        Ellipse(g, Line, x2 + dx * 4.6f, y2 + dy * 4.6f, 3.6f, 3.6f);
        Ellipse(g, glove, x2 + dx * 4.6f, y2 + dy * 4.6f, 3.1f, 3.1f);
        Fluff(g, x2 - dy * 2.8f, y2 + dx * 2.8f, x2, y2, x2 + dy * 2.8f, y2 - dx * 2.8f, 2.1f, 4, back);
    }

    // ------------------------------------------------------------ Haare

    private static void HairBack(Graphics g, Look k, float h)
    {
        switch (k.Style)
        {
            case HairStyle.Long:
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(54, 18, 42, 18, 41, 30, 40 + h * 0.3f, 37);
                    path.AddBezier(40 + h * 0.3f, 37, 34 + h * 0.6f, 43, 41 + h, 48, 35 + h * 1.2f, 55);
                    path.AddBezier(35 + h * 1.2f, 55, 33 + h * 1.4f, 60, 37 + h * 1.5f, 63, 34 + h * 1.8f, 68);
                    path.AddBezier(34 + h * 1.8f, 68, 45 + h, 68, 51, 62, 53, 50);
                    path.CloseFigure();
                    using var b = new SolidBrush(k.HairDark);
                    g.FillPath(b, path);
                    Outline(g, path);
                }
                break;
            case HairStyle.Curls:
                for (int i = 0; i < 9; i++)
                {
                    float t = i / 8f, x = 47 - MathF.Sin(t * 2.6f) * 5 + h * t, y = 24 + t * 23;
                    Ellipse(g, k.HairDark, x, y, 6.4f, 5.2f);
                }
                break;
            case HairStyle.Braid:
                Ellipse(g, k.HairDark, 49, 29, 6, 10);
                break;
        }
    }

    private static void HairFront(Graphics g, Look k, float h)
    {
        switch (k.Style)
        {
            case HairStyle.Long:
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(58, 21, 51, 23, 53, 32, 50 + h * 0.3f, 38);
                    path.AddBezier(50 + h * 0.3f, 38, 52 + h * 0.7f, 44, 46 + h, 48, 48 + h * 1.3f, 56);
                    path.AddBezier(48 + h * 1.3f, 56, 46 + h * 1.4f, 60, 43 + h * 1.5f, 61, 41 + h * 1.6f, 62);
                    path.AddBezier(41 + h * 1.6f, 62, 43 + h, 55, 37 + h, 51, 42 + h * 0.7f, 44);
                    path.AddBezier(42 + h * 0.7f, 44, 45, 38, 42, 34, 44, 26);
                    path.AddBezier(44, 26, 46, 20, 52, 18, 58, 21);
                    path.CloseFigure();
                    using var b = new LinearGradientBrush(new RectangleF(34, 17, 26, 48), k.Hair, k.HairDark, 75f);
                    g.FillPath(b, path);
                    Strands(g, k, h);
                }
                break;
            case HairStyle.Curls:
                for (int i = 0; i < 7; i++)
                {
                    float t = i / 6f, x = 50 - t * 2.5f + MathF.Sin(i * 2.1f) * 2.2f + h * t, y = 23 + t * 25;
                    Ellipse(g, k.Hair, x, y, 5, 4.5f);
                    using var curl = new Pen(Color.FromArgb(200, k.HairLight), 1.1f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                    g.DrawArc(curl, x - 3, y - 2.8f, 5.6f, 5, 170, 170);
                }
                break;
            case HairStyle.Braid:
                using (var path = new GraphicsPath())
                {
                    path.AddBezier(59, 20, 52, 23, 53, 31, 50, 39);
                    path.AddBezier(50, 39, 44, 39, 43, 30, 46, 24);
                    path.CloseFigure();
                    using var b = new SolidBrush(k.Hair);
                    g.FillPath(b, path);
                }
                using (var shine = new Pen(k.HairLight, 1.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) g.DrawBezier(shine, 54, 23, 49, 26, 49, 31, 48, 37);
                // spitzes Elfenohr
                using (var b = new SolidBrush(Skin)) g.FillPolygon(b, new PointF[] { new(53.5f, 34), new(45.5f, 27), new(54.5f, 29) });
                // geflochtener Zopf über die Schulter
                for (int i = 0; i < 7; i++)
                {
                    float t = i / 6f, x = 47.5f - t * 2 + h * t * 1.6f, y = 40 + t * 22, r = 4 - t * 1.1f;
                    Tilted(g, k.HairDark, x + (i % 2 == 0 ? 0.9f : -0.9f), y + 0.6f, r + 0.5f, 2.9f, i % 2 == 0 ? 35 : -35);
                    Tilted(g, i % 2 == 0 ? k.Hair : k.HairLight, x + (i % 2 == 0 ? 0.9f : -0.9f), y, r, 2.4f, i % 2 == 0 ? 35 : -35);
                }
                Ellipse(g, k.Hair, 45.5f + h * 1.7f, 67, 2.2f, 3.4f);
                Bow(g, 45.5f + h * 1.6f, 64, 0.6f, Red, DarkRed);
                break;
        }
    }

    private static void Strands(Graphics g, Look k, float h)
    {
        using var light = new Pen(Color.FromArgb(220, k.HairLight), 1.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var dark = new Pen(Color.FromArgb(150, k.HairDark), 1) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawBezier(light, 52, 23, 45, 30, 50, 37, 45 + h * 0.6f, 45);
        g.DrawBezier(light, 45 + h * 0.6f, 45, 42 + h, 50, 47 + h, 53, 45 + h * 1.4f, 59);
        g.DrawBezier(light, 49, 23, 44, 28, 47, 33, 46, 37);
        g.DrawBezier(dark, 54, 24, 49, 31, 51, 36, 48 + h * 0.6f, 43);
        g.DrawBezier(dark, 48 + h * 0.6f, 43, 43 + h, 49, 48 + h, 52, 46.5f + h * 1.3f, 58);
    }

    // ------------------------------------------------------------ Kopf

    private static void WomanHead(Graphics g, Look k, float x, float y, in Pose p)
    {
        Limb(g, Shade(Skin, 0.93f), 5, x - 1, y + 9, x - 1.5f, y + 14);   // Hals
        using (var face = new GraphicsPath())
        {
            face.AddBezier(x - 8, y - 6, x - 9, y + 4, x - 5, y + 9, x + 2, y + 11);
            face.AddBezier(x + 2, y + 11, x + 6, y + 10.5f, x + 8, y + 7, x + 9, y + 3.5f);
            face.AddBezier(x + 9, y + 3.5f, x + 11.2f, y + 2.6f, x + 9.6f, y + 0.6f, x + 9.2f, y - 2);   // kleine Nase
            face.AddLine(x + 9.2f, y - 2, x + 9, y - 7);
            face.CloseFigure();
            using var b = new LinearGradientBrush(new RectangleF(x - 10, y - 8, 22, 20), Color.FromArgb(240, 190, 158), Color.FromArgb(255, 222, 196), 0f);
            g.FillPath(b, face);
        }
        Ellipse(g, Color.FromArgb(95, 240, 100, 110), x + 1, y + 4.8f, 2.8f, 1.9f);
        bool blink = p.Time % 3.3f < 0.13f;
        using (var lash = new Pen(Color.FromArgb(50, 28, 24), 1.15f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            Eye(x + 2, 2.2f); Eye(x + 7.4f, 1.7f);
            void Eye(float ex, float w)
            {
                if (blink) { g.DrawArc(lash, ex - w, y - 1, 2 * w, 2, 10, 160); return; }
                Ellipse(g, Color.White, ex, y + 0.6f, w, 2.1f);
                Ellipse(g, k.Iris, ex + 0.4f, y + 0.7f, w * 0.68f, 1.8f);
                Ellipse(g, Black, ex + 0.5f, y + 0.8f, w * 0.38f, 1.1f);
                Ellipse(g, Color.White, ex + 0.9f, y, 0.5f, 0.5f);
                g.DrawArc(lash, ex - w - 0.2f, y - 1.9f, 2 * w + 0.4f, 3.6f, 185, 170);
            }
            g.DrawLine(lash, x - 0.2f, y - 0.4f, x - 1.4f, y - 0.9f);   // äußere Wimper
        }
        using (var lip = new SolidBrush(Color.FromArgb(198, 36, 52)))
        using (var mouth = new GraphicsPath())
        {
            mouth.AddBezier(x + 2.4f, y + 5.6f, x + 4, y + 6.4f, x + 6, y + 6.3f, x + 7.6f, y + 5.2f);
            mouth.AddBezier(x + 7.6f, y + 5.2f, x + 6.6f, y + 8.6f, x + 4, y + 8.6f, x + 2.4f, y + 5.6f);
            g.FillPath(lip, mouth);
        }
    }

    /// <summary>Mütze in kleinerem Maßstab, mit höherem Rand für den Namen.</summary>
    private static void WomanHat(Graphics g, Look k, float x, float y, in Pose p, float h)
    {
        var s = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(0.84f, 0.84f);
        Hat(g, 0, 1, p.Time, h * 0.4f, k.Cloth, k.ClothDark, band: false);
        g.TranslateTransform(0.5f, -8.5f);
        g.RotateTransform(-4);
        Fluff(g, -13, 0, 0, 0.5f, 13, 0, 5.6f, 8, false);
        if (!string.IsNullOrEmpty(p.Name)) NameOnBand(g, p.Name, k.ClothDark, p.Mirror);
        g.Restore(s);
    }

    private static readonly Dictionary<string, GraphicsPath> NamePaths = new();   // nur im UI-Thread benutzt

    /// <summary>Name auf dem Mützenrand, auf die Breite eingepasst; bei Blick nach links zurückgespiegelt, damit er lesbar bleibt.</summary>
    private static void NameOnBand(Graphics g, string name, Color c, bool mirror)
    {
        if (!NamePaths.TryGetValue(name, out var path))
        {
            if (NamePaths.Count > 40) { foreach (var old in NamePaths.Values) old.Dispose(); NamePaths.Clear(); }
            path = new GraphicsPath();
            using var family = new FontFamily("Segoe UI");
            path.AddString(name, family, (int)FontStyle.Bold, 20, PointF.Empty, StringFormat.GenericTypographic);
            var b = path.GetBounds();
            if (b.Width > 0 && b.Height > 0)
            {
                float k = MathF.Min(32 / b.Width, 8.4f / b.Height);
                using var m = new Matrix();
                m.Scale(k, k);
                m.Translate(-b.X - b.Width / 2, -b.Y - b.Height / 2);
                path.Transform(m);
            }
            NamePaths[name] = path;
        }
        var s = g.Save();
        if (mirror) g.ScaleTransform(-1, 1);
        using var br = new SolidBrush(c);
        g.FillPath(br, path);
        g.Restore(s);
    }

    // ------------------------------------------------------------ Zubehör

    private static void WomanGift(Graphics g, float x, float y)
    {
        Round(g, Line, x - 8.6f, y - 6.6f, 17.2f, 15.2f, 1.6f);
        Round(g, Color.FromArgb(206, 32, 41), x - 8, y - 6, 16, 14, 1.2f);
        Round(g, Color.FromArgb(60, 255, 255, 255), x - 8, y - 6, 16, 3.5f, 1.2f);
        Round(g, White, x - 1.7f, y - 6, 3.4f, 14, 0.4f);
        Round(g, White, x - 8, y - 0.6f, 16, 3, 0.4f);
        Bow(g, x, y - 7.5f, 0.85f, White, ShadeWhite);
    }

    private static void Lollipop(Graphics g, float x, float y)
    {
        Limb(g, White, 1.7f, x, y + 10, x + 1, y - 8);
        var s = g.Save();
        g.TranslateTransform(x + 1.4f, y - 14);
        Ellipse(g, Line, 0, 0, 7.6f, 7.6f);
        Ellipse(g, White, 0, 0, 7, 7);
        using (var b = new SolidBrush(Red))
            for (int i = 0; i < 5; i++)
            {
                // gebogene Strahlen: Spiralmuster
                using var path = new GraphicsPath();
                path.AddBezier(0, 0, 2.5f, -2, 5, -2, 6.9f, 0.6f);
                path.AddBezier(6.9f, 0.6f, 6.6f, 2.4f, 5.9f, 3.6f, 5, 4.8f);
                path.AddBezier(5, 4.8f, 4.5f, 1.5f, 2, 0.4f, 0, 0);
                g.FillPath(b, path);
                g.RotateTransform(72);
            }
        Ellipse(g, Color.FromArgb(120, 255, 255, 255), -2.4f, -3, 2, 1.3f);
        g.Restore(s);
    }

    private static void Wreath(Graphics g, float x, float y, float sway)
    {
        var s = g.Save();
        g.TranslateTransform(x, y - 8);
        g.RotateTransform(sway * 2);
        g.TranslateTransform(0, 8);
        using (var ring = new Pen(Color.FromArgb(16, 76, 40), 5.6f)) g.DrawEllipse(ring, -7, -7, 14, 14);
        for (int i = 0; i < 14; i++)
        {
            float a = i * MathF.Tau / 14;
            Tilted(g, i % 2 == 0 ? Color.FromArgb(40, 140, 70) : Color.FromArgb(24, 104, 52), MathF.Cos(a) * 7, MathF.Sin(a) * 7, 3.6f, 1.7f, a * 180 / MathF.PI + 50);
        }
        for (int i = 0; i < 6; i++)
        {
            float a = i * MathF.Tau / 6 + 0.3f;
            Ellipse(g, i % 2 == 0 ? Color.FromArgb(230, 40, 48) : Gold, MathF.Cos(a) * 7, MathF.Sin(a) * 7, 1.3f, 1.3f);
        }
        Bow(g, 0, 7.5f, 0.8f, Red, DarkRed);
        g.Restore(s);
    }

    private static void Bow(Graphics g, float x, float y, float k, Color c, Color dark)
    {
        var s = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(k, k);
        using (var b = new SolidBrush(c))
        using (var d = new SolidBrush(dark))
        {
            g.FillPolygon(d, new PointF[] { new(0, 0), new(-4.5f, 8), new(-1.5f, 7.4f), new(0.6f, 1) });
            g.FillPolygon(d, new PointF[] { new(0, 0), new(4.5f, 8), new(1.8f, 7.4f), new(-0.6f, 1) });
            using var loops = new GraphicsPath();
            loops.AddBezier(0, 0, -4, -6, -8, -4, -7, 0);
            loops.AddBezier(-7, 0, -8, 4, -4, 4, 0, 0);
            loops.StartFigure();
            loops.AddBezier(0, 0, 4, -6, 8, -4, 7, 0);
            loops.AddBezier(7, 0, 8, 4, 4, 4, 0, 0);
            g.FillPath(b, loops);
            Outline(g, loops);
            g.FillEllipse(d, -1.7f, -1.9f, 3.4f, 3.6f);
        }
        g.Restore(s);
    }

    /// <summary>Flauschiger Fellbesatz entlang einer Kurve: überlappende Bällchen, unten leicht schattiert.</summary>
    private static void Fluff(Graphics g, float x1, float y1, float cx, float cy, float x2, float y2, float r, int count, bool back)
    {
        using var shade = new SolidBrush(back ? Color.FromArgb(188, 192, 206) : Color.FromArgb(200, 206, 222));
        using var main = new SolidBrush(back ? Color.FromArgb(222, 224, 232) : White);
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < count; i++)
            {
                float t = count == 1 ? 0.5f : i / (count - 1f), u = 1 - t;
                float x = u * u * x1 + 2 * u * t * cx + t * t * x2, y = u * u * y1 + 2 * u * t * cy + t * t * y2;
                float q = r * (i % 2 == 0 ? 1 : 0.88f);
                if (pass == 0) g.FillEllipse(shade, x - q - 0.3f, y - q + 0.5f, 2 * q + 0.6f, 2 * q + 0.5f);
                else g.FillEllipse(main, x - q, y - q, 2 * q, 2 * q);
            }
    }

    private static Color Shade(Color c, float f) => Color.FromArgb(c.A, (int)(c.R * f), (int)(c.G * f), (int)(c.B * f));
}
