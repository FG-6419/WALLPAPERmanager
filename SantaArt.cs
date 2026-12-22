using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Die Läufer kombinieren gemalte Oberkörper mit animierten Beinen.
/// Schlitten und Rentiere bewegen sich unabhängig voneinander.
/// </summary>
internal static partial class SantaArt
{
    /// <summary>Zeichenflächen in Einheiten (1 Einheit = 1 Pixel bei Größe 1).</summary>
    public static readonly SizeF WalkerSize = new(110, 122 + Headroom), SleighSize = new(392, 150);
    /// <summary>Standpunkt (Füße) des Läufers in seiner Zeichenfläche.</summary>
    public static readonly PointF WalkerFeet = new(55, 114 + Headroom);
    public const int Headroom = 48;

    private static readonly Color
        DarkRed = Color.DarkRed, Green = Color.DarkGreen, Gold = Color.FromArgb(240, 190, 60);

    public struct Pose
    {
        public Costume? Outfit;
        public Textures? Textures;
        // Zusätzliche Absatzhöhe oberhalb des bisherigen Maximums darf
        // bei kurzen Beinen den Platz für die Kniebewegung nicht verkürzen.
        public float Extension => ((Outfit?.Legs ?? 100) - 100) * .34f
            + Math.Max(0, (Outfit?.Heel ?? 100) - 200) * (174 * .057f * .006f);
        public float CorsetFit => Outfit?.Corset == true ? 1 :
            Style + 2 < Wardrobe.Bunny ? Math.Clamp(Outfit?.Transparency ?? 0, 0, 100) / 100f : 0;
        public float TrayTilt;
        public float StepScale, LiftScale;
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
        float bob = -MathF.Abs(MathF.Cos(p.Phase)) * 2.2f * p.Walk - (1 - p.Walk) * (MathF.Sin(p.Time * 2.2f) * 0.5f + 0.5f);

        // weicher Schatten am Boden
        for (int i = 3; i >= 1; i--) Ellipse(g, Color.FromArgb(26, 0, 0, 0), 53, 114, 17 + i * 4, 2 + i * 1.3f);

        // hinteres Bein zuerst
        DrawLegs(g, p, 0, 85 + bob - p.Extension);
        DrawBody(g, p, p.Gift ? 1 : 0, 94, bob - p.Extension);
    }

    // Schnittkanten im transparenten Bildstreifen in Originalpixeln.
    private static readonly int[] Cuts = { 0, 480, 939, 0, 730, 1400, 2172 };
    private static readonly Lazy<Bitmap> Women = new(() => LoadSheet("Women.png"));
    private static readonly Lazy<Bitmap> Sleigh = new(() => LoadSheet("Sleigh.png"));
    private static readonly Lazy<Bitmap> Deer = new(() => LoadSheet("Reindeer.png"));
    private static readonly Lazy<Bitmap> Bodies = new(() => LoadSheet("Walkers.png"));
    private static Bitmap LoadSheet(string name)
    {
        using var stream = typeof(SantaArt).Assembly.GetManifestResourceStream(name)!;
        using var source = new Bitmap(stream);
        return new Bitmap(source);
    }

    private static void DrawBody(Graphics g, in Pose p, int index, float hem, float bob)
    {
        var state = g.Save();
        float sway = MathF.Sin(p.Phase) * p.Walk;
        g.TranslateTransform(55, hem + bob);
        g.RotateTransform(sway * 1.4f + p.Wave * (4 + 2 * MathF.Sin(p.Time * 5)));
        if (index >= Wardrobe.Nurse)
        {
            float left = index == Wardrobe.Police ? -32 : -38;
            g.InterpolationMode = InterpolationMode.Bilinear;
            float reach = (p.Outfit!.Arms - 100) * .045f;
            float handY = index is Wardrobe.Cyber or Wardrobe.Police ? -19 : index == Wardrobe.Pirate ? -18 : index == Wardrobe.Cat ? -9 : index == Wardrobe.Nurse && !p.Outfit.Clinic ? -18 : -15;
            int item = p.Outfit.Hand(index);
            bool behindHand = item is >= 14 and <= 18;
            if (item is 14 or 15) DrawPoliceItem(g, p, 37 + reach, handY + reach);
            if (item is 16 or 17 or 18) DrawCyberItem(g, p, item, 29 + reach, handY + reach);
            g.DrawImage(p.Textures!.DisplayBody(index, p.Outfit!), new RectangleF(left, -76, 76, 76));
            if (!behindHand) DrawAccessory(g, p, index, (index == Wardrobe.Cyber ? 29 : index == Wardrobe.Police ? 37 : index is Wardrobe.Cat or Wardrobe.Pirate ? 30 : 28) + reach, handY + reach);
            g.Restore(state);
            return;
        }
        if (index is Wardrobe.Witch or Wardrobe.Bunny)
        {
            var witch = p.Textures!.DisplayBody(index, p.Outfit!);
            g.InterpolationMode = InterpolationMode.Bilinear;
            float size = hem - 4;
            g.DrawImage(witch, new RectangleF(-.4f * size, -size, .75f * size, size));
            if (index == Wardrobe.Bunny) DrawAccessory(g, p, index, 22, -19);
            else DrawAccessory(g, p, index, -16, -16);
            g.Restore(state);
            return;
        }
        bool woman = index >= 2;
        Bitmap sheet = p.Textures?.Body(index, p.Outfit!) ?? (woman ? Women.Value : Bodies.Value);
        int slot = woman ? index + 1 : index;
        int width = p.Textures == null ? Cuts[slot + 1] - Cuts[slot] : sheet.Width;
        float center = woman ? index switch { 2 => 416, 3 => 1086, _ => 1775 } : Cuts[slot] + width / 2f;
        bool free = p.Outfit != null && p.Outfit.Hand(index) != 6;
        if (free) center = Cuts[slot] + (woman ? 400 : 350);
        else if (!woman) center = Cuts[slot] + 240;
        float height = hem - 4;
        float scale = height / sheet.Height;
        float w = width * scale;
        var destination = new RectangleF((Cuts[slot] - center) * scale, -height, w, height);
        if (p.Textures != null)
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(p.Textures.DisplayBody(index, p.Outfit!), destination);
        }
        else
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(sheet, destination, new RectangleF(Cuts[slot], 0, width, sheet.Height), GraphicsUnit.Pixel);
        }
        if (free) DrawAccessory(g, p, index, woman ? 28 : 38, woman ? -27 : -34);
        if (p.Wave > 0)
            Sparkle(g, Gold, w / 2 + 3, -height * 0.7f, p.Wave * (4 + MathF.Sin(p.Time * 9)));
        if (index >= 2 && p.Outfit?.Hat != false && !string.IsNullOrEmpty(p.Name))
        {
            g.TranslateTransform(0, -height + 6.6f);
            g.RotateTransform(-14);
            g.ScaleTransform(0.45f, 0.45f);
            NameOnBand(g, p.Name, index == 3 ? Green : DarkRed, p.Mirror);
        }
        g.Restore(state);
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
            g.DrawBezier(pen, 167, 80 + rock, 210, 94, 230, 80, 252, 76);
            g.DrawBezier(pen, 250, 74, 290, 84, 310, 74, 336, 70);
        }
        Reindeer(g, 242, 76, p.Phase, p.Time, redNose: false);
        Reindeer(g, 338, 70, p.Phase + 1.1f, p.Time, redNose: true);
        var state = g.Save();
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(p.Textures?.Body(5, p.Outfit!) ?? Sleigh.Value, new RectangleF(20, 33 + rock, 174, 87));
        if (p.Wave > 0) Sparkle(g, Gold, 119, 41 + rock, p.Wave * (4 + MathF.Sin(p.Time * 9)));
        g.Restore(state);
    }

    private static void Reindeer(Graphics g, float x, float y, float phase, float time, bool redNose)
    {
        var state = g.Save();
        g.TranslateTransform(x, y + MathF.Sin(phase) * 3);
        g.RotateTransform(MathF.Cos(phase) * 3);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var deer = Deer.Value;
        // Unterhalb des Bauchs schwingen Vorder- und Hinterläufe gegenläufig.
        g.DrawImage(deer, new RectangleF(-46, -32, 92, 42), new RectangleF(0, 0, 1536, 701), GraphicsUnit.Pixel);
        float reach = MathF.Sin(phase) * 4;
        g.DrawImage(deer, new PointF[] { new(-46, 9.5f), new(46, 9.5f),
            new(-46 - reach, 28 + MathF.Cos(phase) * 4) },
            new RectangleF(0, 692, 1536, 332), GraphicsUnit.Pixel);
        if (redNose)
        {
            Ellipse(g, Color.FromArgb((int)(65 + 25 * MathF.Sin(time * 5)), 255, 60, 40), 37, -15.5f, 6, 6);
            Ellipse(g, Color.FromArgb(240, 40, 36), 37, -15.5f, 2, 2);
        }
        g.Restore(state);
    }

    private static void Ellipse(Graphics g, Color c, float x, float y, float rx, float ry)
    {
        using var b = new SolidBrush(c);
        g.FillEllipse(b, x - rx, y - ry, 2 * rx, 2 * ry);
    }

    private static void Sparkle(Graphics g, Color c, float x, float y, float r)
    {
        if (r < 0.3f) return;
        float k = r * 0.28f;
        using var b = new SolidBrush(c);
        g.FillPolygon(b, new PointF[] { new(x, y - r), new(x + k, y - k), new(x + r, y), new(x + k, y + k), new(x, y + r), new(x - k, y + k), new(x - r, y), new(x - k, y - k) });
    }
}
