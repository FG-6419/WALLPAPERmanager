using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Zeichnet die Weihnachtsfiguren (Weihnachtsmann zu Fuß, Schlitten mit Rentieren) als Vektoren, Blick nach rechts.
/// Keine Bilddateien: jede Pose entsteht aus der Schrittphase, in jeder Größe scharf.
/// </summary>
internal static partial class SantaArt
{
    /// <summary>Zeichenflächen in Einheiten (1 Einheit = 1 Pixel bei Größe 1).</summary>
    public static readonly SizeF WalkerSize = new(110, 122), SleighSize = new(392, 150);
    /// <summary>Standpunkt (Füße) des Läufers in seiner Zeichenfläche.</summary>
    public static readonly PointF WalkerFeet = new(55, 114);

    private static readonly Color
        Red = Color.FromArgb(206, 32, 41), DarkRed = Color.FromArgb(160, 20, 30), White = Color.FromArgb(250, 250, 252),
        Skin = Color.FromArgb(248, 208, 176), Black = Color.FromArgb(38, 34, 38), Gold = Color.FromArgb(240, 190, 60),
        Sack = Color.FromArgb(150, 104, 60), SackDark = Color.FromArgb(112, 74, 40), Green = Color.FromArgb(34, 120, 66),
        Fur = Color.FromArgb(150, 100, 62), FurDark = Color.FromArgb(104, 66, 40), FurLight = Color.FromArgb(206, 168, 128),
        Line = Color.FromArgb(120, 50, 20, 24);

    public struct Pose
    {
        public float Phase;      // Schrittphase (Bogenmaß)
        public float Walk;       // 0 = steht, 1 = läuft
        public float Wave;       // 0 = Arm unten, 1 = winkt
        public float Time;       // Sekunden, für Blinzeln, Bommel, Funkeln
        public bool Gift;        // Geschenk statt Sack (Weihnachtsmann)
        public int Style;        // welche Weihnachtsfrau
        public float Hop;        // Sprunghöhe in Einheiten
        public float Flare;      // 0..1: Rock schwingt bei der Drehung auf
        public bool Mirror;      // wird gespiegelt gezeigt (Blick nach links): Schrift zurückspiegeln
        public string? Name;     // Name auf dem Mützenrand
    }

    // ------------------------------------------------------------ Weihnachtsmann zu Fuß

    public static void DrawWalker(Graphics g, in Pose p)
    {
        float swing = MathF.Sin(p.Phase) * p.Walk;
        float bob = -MathF.Abs(MathF.Cos(p.Phase)) * 2.2f * p.Walk - (1 - p.Walk) * (MathF.Sin(p.Time * 2.2f) * 0.5f + 0.5f);

        // weicher Schatten am Boden
        for (int i = 3; i >= 1; i--) Ellipse(g, Color.FromArgb(26, 0, 0, 0), 53, 114, 17 + i * 4, 2 + i * 1.3f);

        // hinteres Bein zuerst
        Leg(g, 53, 88 + bob, p.Phase + MathF.PI, p.Walk, back: true);

        var s0 = g.Save();
        g.TranslateTransform(0, bob);
        // hinterer Arm
        if (!p.Gift) Arm(g, 47, 62, 40 - swing * 5, 49, back: true);   // hält den Sack über der Schulter
        else Arm(g, 60, 62, 74, 72, back: true);
        if (!p.Gift) SackAt(g, 29, 60 + swing * 0.8f, 18, 21, swing * 3);
        g.Restore(s0);

        Leg(g, 50, 88 + bob, p.Phase, p.Walk, back: false);

        var s = g.Save();
        g.TranslateTransform(0, bob);
        Coat(g);
        if (p.Gift) GiftBox(g, 77, 68 + swing);
        if (p.Wave > 0) WaveArm(g, p);
        HeadAt(g, 56, 37, p.Time, swing);

        // vorderer Arm: schwingt mit oder hält das Geschenk
        float ax = 50 - swing * 10, ay = 79 - MathF.Abs(swing) * 2;
        if (p.Gift) { ax = 70; ay = 75; }
        Arm(g, 51, 62, ax, ay, back: false);
        g.Restore(s);
    }

    /// <summary>Winkender Arm: der hintere, hinter dem Kopf gezeichnet, damit das Gesicht frei bleibt.</summary>
    private static void WaveArm(Graphics g, in Pose p)
    {
        float w = MathF.Sin(p.Time * 9) * 5;
        Arm(g, 64, 62, 72 + (14 + w) * p.Wave, 74 - (36 - MathF.Abs(w) * 0.4f) * p.Wave, back: true);
    }

    private static void Leg(Graphics g, float hipX, float hipY, float phase, float walk, bool back)
    {
        float x = hipX + MathF.Sin(phase) * 11 * walk + (back ? 4 : -4) * (1 - walk);
        float lift = MathF.Max(0, MathF.Cos(phase)) * 6 * walk;
        float y = 109 - lift;
        Limb(g, back ? DarkRed : Red, 11, hipX, hipY, x, y - 5);
        // Stiefel mit Fellrand
        var s = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(-lift * 2.2f * MathF.Sign(MathF.Sin(phase) + 0.01f));
        using (var b = new SolidBrush(Black))
        using (var path = new GraphicsPath())
        {
            path.AddLine(-5.5f, -9, 5, -9);
            path.AddBezier(5, -9, 5, -3, 12, -4, 12.5f, 2);
            path.AddLine(12.5f, 4, -5.5f, 4);
            path.CloseFigure();
            g.FillPath(b, path);
        }
        Round(g, back ? Color.FromArgb(222, 222, 228) : White, -7, -12, 13.5f, 5.5f, 2.7f);
        g.Restore(s);
    }

    private static void Arm(Graphics g, float x1, float y1, float x2, float y2, bool back)
    {
        float dx = x2 - x1, dy = y2 - y1, len = MathF.Max(1, MathF.Sqrt(dx * dx + dy * dy));
        dx /= len; dy /= len;
        Limb(g, back ? DarkRed : Red, 10.5f, x1, y1, x2, y2, outline: !back);
        Limb(g, back ? Color.FromArgb(222, 222, 228) : White, 11, x2 - dy * 1.2f, y2 + dx * 1.2f, x2 + dy * 1.2f, y2 - dx * 1.2f);
        Ellipse(g, Green, x2 + dx * 6, y2 + dy * 6, 5.2f, 5.2f);   // Fäustling
    }

    private static void Coat(Graphics g)
    {
        using var body = new GraphicsPath();
        body.AddBezier(44, 50, 27, 60, 28, 82, 31, 93);
        body.AddBezier(31, 93, 42, 98, 62, 98, 74, 93);
        body.AddBezier(74, 93, 79, 78, 76, 58, 62, 50);
        body.CloseFigure();
        using (var br = new LinearGradientBrush(new RectangleF(26, 48, 54, 52), Color.FromArgb(222, 44, 50), DarkRed, 20f)) g.FillPath(br, body);
        Outline(g, body);
        var s = g.Save();
        g.SetClip(body, CombineMode.Intersect);
        using (var b = new SolidBrush(Black)) g.FillRectangle(b, 20, 75, 66, 7.5f);
        g.Restore(s);
        Round(g, Gold, 58, 73.5f, 11.5f, 10.5f, 2);
        Round(g, Black, 61, 76.3f, 5.5f, 5, 1);
        Round(g, White, 28, 89, 49, 8.5f, 4.2f);        // Fellsaum
        Round(g, White, 60, 52, 6, 22, 3);              // Knopfleiste
    }

    /// <summary>Kopf mit Bart und Mütze; x/y = Gesichtsmitte.</summary>
    private static void HeadAt(Graphics g, float x, float y, float time, float swing)
    {
        Ellipse(g, Skin, x, y, 13.5f, 13);
        // Haar hinten
        Ellipse(g, White, x - 11, y + 3, 5.5f, 8);
        // Bart
        using (var beard = new GraphicsPath())
        {
            beard.AddBezier(x - 9, y + 1, x - 14, y + 14, x - 6, y + 27, x + 5, y + 28);
            beard.AddBezier(x + 5, y + 28, x + 17, y + 24, x + 18, y + 12, x + 14, y + 5);
            beard.AddBezier(x + 14, y + 5, x + 8, y + 9, x - 3, y + 10, x - 9, y + 1);
            beard.CloseFigure();
            using var b = new SolidBrush(White);
            g.FillPath(b, beard);
            using var pen = new Pen(Color.FromArgb(70, 120, 130, 150), 1);
            g.DrawPath(pen, beard);
            g.DrawArc(pen, x - 4, y + 12, 8, 9, 20, 100);
            g.DrawArc(pen, x + 4, y + 14, 8, 8, 30, 100);
        }
        Ellipse(g, Color.FromArgb(110, 240, 110, 110), x + 2, y + 4, 4, 3);
        // Schnurrbart, Nase
        Tilted(g, White, x + 5, y + 8, 6.5f, 3, -14);
        Tilted(g, White, x + 13, y + 7.5f, 5, 2.8f, 18);
        Ellipse(g, Color.FromArgb(236, 130, 112), x + 11.5f, y + 3.5f, 3.7f, 3.3f);
        // Augen (blinzeln alle paar Sekunden)
        bool blink = time % 3.7f < 0.13f;
        using (var pen = new Pen(Black, 1.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            if (blink) { g.DrawLine(pen, x + 3, y - 1, x + 6, y - 1); g.DrawLine(pen, x + 10, y - 1, x + 12.5f, y - 1); }
            else { Ellipse(g, Black, x + 4.8f, y - 1.2f, 1.6f, 2.2f); Ellipse(g, Black, x + 11.2f, y - 1.2f, 1.4f, 2.1f); }
        }
        Hat(g, x, y, time, swing, Red, DarkRed);
    }

    /// <summary>Mütze mit Bommel, der beim Laufen mitschwingt.</summary>
    private static void Hat(Graphics g, float x, float y, float time, float swing, Color cloth, Color clothDark, bool band = true)
    {
        float sway = MathF.Sin(time * 3.1f) * 1.6f + swing * 2.5f;
        float tx = x - 25 + sway * 0.6f, ty = y - 8 + sway;
        using (var hat = new GraphicsPath())
        {
            hat.AddBezier(x - 14, y - 6, x - 10, y - 25, x + 4, y - 29, x + 14, y - 9);
            hat.AddLine(x + 14, y - 9, x - 14, y - 6);
            hat.CloseFigure();
            using var tail = new GraphicsPath();
            tail.AddBezier(x + 3, y - 24, x - 12, y - 31, x - 24, y - 22, tx, ty);
            tail.AddBezier(tx + 3, ty + 1, x - 17, y - 16, x - 13, y - 14, x - 11, y - 9);
            tail.CloseFigure();
            using var b = new SolidBrush(cloth);
            using var d = new SolidBrush(clothDark);
            g.FillPath(d, tail);
            g.FillPath(b, hat);
            Outline(g, tail);
        }
        Ellipse(g, White, tx + 1, ty + 3, 5.2f, 5.2f);
        EllipseLine(g, tx + 1, ty + 3, 5.2f);
        if (!band) return;
        var s = g.Save();
        g.TranslateTransform(x, y - 8);
        g.RotateTransform(-5);
        Round(g, White, -16, -4.5f, 33, 8.5f, 4.2f);
        g.Restore(s);
    }

    private static void SackAt(Graphics g, float x, float y, float rx, float ry, float angle)
    {
        var s = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(18 + angle);
        using (var path = new GraphicsPath())
        {
            path.AddBezier(-4, -ry * 0.9f, -rx * 1.3f, -ry * 0.2f, -rx * 1.1f, ry, 0, ry);
            path.AddBezier(0, ry, rx * 1.1f, ry, rx * 1.2f, -ry * 0.2f, 5, -ry * 0.9f);
            path.AddLine(8, -ry * 1.25f, -7, -ry * 1.25f);
            path.CloseFigure();
            using var b = new LinearGradientBrush(new RectangleF(-rx * 1.4f, -ry * 1.4f, rx * 2.8f, ry * 2.8f), Sack, SackDark, 60f);
            g.FillPath(b, path);
            Outline(g, path);
        }
        Round(g, Gold, -6, -ry * 0.98f, 13, 3.4f, 1.6f);
        // Flicken
        using (var pen = new Pen(Color.FromArgb(150, 220, 180, 120), 1) { DashStyle = DashStyle.Dash }) g.DrawRectangle(pen, -8, 2, 9, 9);
        g.Restore(s);
    }

    private static void GiftBox(Graphics g, float x, float y)
    {
        Round(g, Color.FromArgb(40, 110, 190), x - 11, y - 10, 22, 20, 2);
        Round(g, Gold, x - 2.2f, y - 10, 4.4f, 20, 0.5f);
        Round(g, Gold, x - 11, y - 2.2f, 22, 4.4f, 0.5f);
        using var pen = new Pen(Gold, 2.4f);
        g.DrawEllipse(pen, x - 8, y - 16, 8, 6);
        g.DrawEllipse(pen, x, y - 16, 8, 6);
    }

    // ------------------------------------------------------------ Schlitten mit Rentieren

    public static void DrawSleigh(Graphics g, in Pose p)
    {
        float rock = MathF.Sin(p.Time * 2.4f) * 1.5f;

        // Sternenstaub hinter dem Schlitten
        for (int i = 0; i < 16; i++)
        {
            float life = (p.Time * 0.55f + i / 16f) % 1f;
            float sx = 66 - life * 60, sy = 112 + MathF.Sin(i * 2.4f + p.Time) * 10 + life * 14 - 8;
            float r = (1 - life) * (2.6f + i % 3) * (0.65f + 0.35f * MathF.Sin(p.Time * 11 + i * 1.7f));
            Sparkle(g, Color.FromArgb((int)(230 * (1 - life)), i % 3 == 0 ? Color.White : Color.FromArgb(255, 220, 110)), sx, sy, r);
        }

        // Geschirr
        using (var pen = new Pen(Color.FromArgb(120, 70, 36), 1.8f))
        {
            g.DrawBezier(pen, 176, 88 + rock, 210, 94, 230, 80, 252, 76);
            g.DrawBezier(pen, 250, 74, 290, 84, 310, 74, 336, 70);
        }
        Reindeer(g, 244, 76, p.Phase, p.Time, redNose: false);
        Reindeer(g, 328, 70, p.Phase + 1.1f, p.Time, redNose: true);

        var s = g.Save();
        g.TranslateTransform(0, rock);
        // Kufen
        using (var pen = new Pen(Gold, 3.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            g.DrawLine(pen, 88, 112, 84, 126);
            g.DrawLine(pen, 142, 112, 146, 126);
            using var runner = new GraphicsPath();
            runner.AddLine(60, 126, 160, 126);
            runner.AddBezier(160, 126, 184, 126, 188, 104, 174, 102);
            g.DrawPath(pen, runner);
        }
        // Sack und Geschenke hinten
        SackAt(g, 84, 66, 21, 25, -22);
        GiftBox(g, 108, 68);
        // Weihnachtsmann (Oberkörper) im Schlitten
        var s2 = g.Save();
        g.TranslateTransform(78, 8);
        Coat(g);
        if (p.Wave > 0) WaveArm(g, p);
        HeadAt(g, 56, 37, p.Time, MathF.Sin(p.Phase) * 0.8f);
        Arm(g, 51, 62, 74, 70, back: false);
        g.Restore(s2);
        // Schlittenkasten
        using (var box = new GraphicsPath())
        {
            box.AddBezier(58, 58, 46, 62, 56, 82, 62, 92);
            box.AddBezier(62, 92, 68, 112, 82, 114, 100, 114);
            box.AddLine(100, 114, 140, 114);
            box.AddBezier(140, 114, 168, 114, 180, 98, 176, 76);
            box.AddBezier(176, 76, 174, 66, 162, 68, 164, 76);
            box.AddBezier(164, 76, 158, 88, 140, 86, 120, 86);
            box.AddBezier(120, 86, 92, 86, 78, 82, 72, 62);
            box.AddBezier(72, 62, 69, 54, 62, 54, 58, 58);
            box.CloseFigure();
            using var b = new LinearGradientBrush(new RectangleF(44, 50, 140, 68), Color.FromArgb(216, 40, 48), Color.FromArgb(130, 14, 26), 80f);
            g.FillPath(b, box);
            using var trim = new Pen(Gold, 2.6f) { LineJoin = LineJoin.Round };
            g.DrawPath(trim, box);
            using var deco = new Pen(Color.FromArgb(210, Gold), 1.8f);
            g.DrawBezier(deco, 78, 96, 92, 108, 104, 88, 116, 100);
            g.DrawBezier(deco, 116, 100, 128, 110, 140, 90, 158, 98);
        }
        g.Restore(s);
        // Zügel über dem Schlitten
        using (var pen = new Pen(Color.FromArgb(150, 90, 50), 1.5f))
            g.DrawBezier(pen, 156, 80 + rock, 190, 78, 230, 62, 268, 62);
    }

    private static void Reindeer(Graphics g, float x, float y, float phase, float time, bool redNose)
    {
        var s = g.Save();
        g.TranslateTransform(x, y + MathF.Sin(phase) * 2.2f);
        g.RotateTransform(MathF.Cos(phase) * 2.5f);
        // Beine im Galopp: hinteres Paar dunkler
        for (int i = 0; i < 4; i++)
        {
            bool front = i % 2 == 1, far = i < 2;
            float a = phase + (front ? 0 : 2.4f) + (far ? 0.7f : 0);
            float hx = front ? 14 : -14, kx = hx + MathF.Sin(a) * 9 + (front ? 4 : -2), ky = 20;
            float fx = kx + MathF.Sin(a - 0.9f) * 9 - 2, fy = 33 - MathF.Max(0, MathF.Cos(a)) * 8;
            var c = far ? FurDark : Fur;
            Limb(g, c, 5.5f, hx, 6, kx, ky);
            Limb(g, c, 4, kx, ky, fx, fy);
            Ellipse(g, Black, fx + 1, fy + 1, 3, 2.4f);
        }
        // Schwanz, Rumpf
        Tilted(g, White, -24, -3, 5, 3.4f, 30);
        Ellipse(g, Fur, 0, 0, 24, 12);
        Ellipse(g, FurLight, 2, 6, 16, 5);
        // Hals und Kopf
        Limb(g, Fur, 12, 17, -3, 27, -19);
        Tilted(g, Fur, 33, -23, 11, 7, 14);
        Tilted(g, FurLight, 40, -20, 5.5f, 4.6f, 14);
        Tilted(g, FurDark, 23, -28, 5.5f, 2.6f, 200);   // Ohr
        // Geweih
        using (var pen = new Pen(Color.FromArgb(206, 170, 120), 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
        {
            g.DrawBezier(pen, 28, -29, 24, -38, 16, -40, 15, -50);
            g.DrawLine(pen, 22, -38, 25, -47);
            g.DrawLine(pen, 17, -43, 10, -45);
            g.DrawBezier(pen, 31, -29, 33, -38, 30, -42, 34, -51);
            g.DrawLine(pen, 32, -38, 39, -44);
        }
        // Auge, Nase (vorne leuchtend rot), Halsband
        Ellipse(g, Black, 34, -25.5f, 1.6f, 2);
        if (redNose)
        {
            float glow = 0.75f + 0.25f * MathF.Sin(time * 5);
            Ellipse(g, Color.FromArgb((int)(60 * glow), 255, 60, 40), 45, -20, 8.5f, 8.5f);
            Ellipse(g, Color.FromArgb((int)(90 * glow), 255, 60, 40), 45, -20, 5.6f, 5.6f);
            Ellipse(g, Color.FromArgb(240, 40, 36), 45, -20, 3.5f, 3.5f);
        }
        else Ellipse(g, Black, 44.5f, -20, 2.6f, 2.4f);
        Limb(g, Red, 4.5f, 17, -14, 28, -8);
        Ellipse(g, Gold, 26, -5, 3, 3);
        // Decke mit Goldrand
        using (var blanket = new GraphicsPath())
        {
            blanket.AddBezier(-9, -11.5f, -4, -13, 4, -13, 9, -11.5f);
            blanket.AddLine(9, -11.5f, 10, 4);
            blanket.AddLine(10, 4, -10, 4);
            blanket.CloseFigure();
            using var b = new SolidBrush(Red);
            g.FillPath(b, blanket);
            using var pen = new Pen(Gold, 2);
            g.DrawLine(pen, -10, 4, 10, 4);
        }
        g.Restore(s);
    }

    // ------------------------------------------------------------ Grundformen

    private static void Ellipse(Graphics g, Color c, float x, float y, float rx, float ry)
    {
        using var b = new SolidBrush(c);
        g.FillEllipse(b, x - rx, y - ry, 2 * rx, 2 * ry);
    }

    private static void EllipseLine(Graphics g, float x, float y, float r)
    {
        using var p = new Pen(Color.FromArgb(70, 120, 130, 150), 1);
        g.DrawEllipse(p, x - r, y - r, 2 * r, 2 * r);
    }

    private static void Tilted(Graphics g, Color c, float x, float y, float rx, float ry, float angle)
    {
        var s = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(angle);
        Ellipse(g, c, 0, 0, rx, ry);
        g.Restore(s);
    }

    private static void Limb(Graphics g, Color c, float width, float x1, float y1, float x2, float y2, bool outline = false)
    {
        if (outline)
        {
            using var o = new Pen(Line, width + 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(o, x1, y1, x2, y2);
        }
        using var p = new Pen(c, width) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(p, x1, y1, x2, y2);
    }

    private static void Round(Graphics g, Color c, float x, float y, float w, float h, float r)
    {
        using var p = new GraphicsPath();
        float d = MathF.Min(2 * r, MathF.Min(w, h));
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        using var b = new SolidBrush(c);
        g.FillPath(b, p);
    }

    private static void Outline(Graphics g, GraphicsPath path)
    {
        using var p = new Pen(Line, 1.1f) { LineJoin = LineJoin.Round };
        g.DrawPath(p, path);
    }

    private static void Sparkle(Graphics g, Color c, float x, float y, float r)
    {
        if (r < 0.3f) return;
        float k = r * 0.28f;
        using var b = new SolidBrush(c);
        g.FillPolygon(b, new PointF[] { new(x, y - r), new(x + k, y - k), new(x + r, y), new(x + k, y + k), new(x, y + r), new(x - k, y + k), new(x - r, y), new(x - k, y - k) });
    }
}
