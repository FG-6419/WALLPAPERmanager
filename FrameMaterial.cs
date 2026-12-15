using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>Werkstoff der Rahmenleiste. Keins = einfarbig wie bisher; Lack = Rahmenfarbe glänzend.</summary>
public enum PinMaterial { None, Lacquer, Gold, Silver, Chrome, Copper, Brass, Oak, Walnut, Cherry }

/// <summary>Querschnitt der Rahmenleiste: gewölbt, flach mit abgeschrägten Kanten, flach.</summary>
public enum PinProfile { Rounded, Bevel, Flat }

/// <summary>
/// Rechnet die Rahmenleiste eines Elements als Bild mit Werkstoff und Licht (einmal je Größe/Einstellung,
/// danach zwischengespeichert). Ablauf: Fläche der Leiste als Maske (GDI+, kantengeglättet) →
/// Abstand jedes Pixels zur Kante (exakte Distanztransformation) → Höhenprofil → Normale → Licht und Werkstoff.
/// Holzmaserung läuft entlang der Kanten (Linien gleichen Abstands), dadurch ergeben sich an Ecken
/// Gehrungsfugen wie bei echten Leisten – auch bei Kreis, Stern und Herz.
/// </summary>
public static class FrameMaterial
{
    public static readonly PinMaterial[] All = Enum.GetValues<PinMaterial>();
    public static readonly PinProfile[] Profiles = Enum.GetValues<PinProfile>();

    public static string Label(PinMaterial m) => m switch
    {
        PinMaterial.None => "Einfarbig (Rahmenfarbe)",
        PinMaterial.Lacquer => "Lack glänzend (Rahmenfarbe)",
        PinMaterial.Gold => "Gold",
        PinMaterial.Silver => "Silber",
        PinMaterial.Chrome => "Chrom",
        PinMaterial.Copper => "Kupfer",
        PinMaterial.Brass => "Messing",
        PinMaterial.Oak => "Holz: Eiche",
        PinMaterial.Walnut => "Holz: Nussbaum",
        PinMaterial.Cherry => "Holz: Kirsche",
        _ => m.ToString(),
    };

    public static string Label(PinProfile p) => p switch
    {
        PinProfile.Rounded => "Gewölbt",
        PinProfile.Bevel => "Flach mit Fase",
        PinProfile.Flat => "Flach",
        _ => p.ToString(),
    };

    /// <summary>Nutzt der Werkstoff die Rahmenfarbe?</summary>
    public static bool UsesColor(PinMaterial m) => m is PinMaterial.None or PinMaterial.Lacquer;

    /// <summary>Hat dieses Element überhaupt eine Leiste, die mit Werkstoff gezeichnet wird?</summary>
    public static bool Applies(PinItem item) => item.Material != PinMaterial.None && item.FrameStyle != PinFrameStyle.None;

    /// <summary>Schlüssel für Zwischenspeicher: alles, was das Bild der Leiste verändert.</summary>
    public static string Key(PinItem item, int pw, int ph) => FormattableString.Invariant(
        $"{item.Material}|{item.Profile}|{item.FrameStyle}|{item.FrameWidth}|{item.FrameColor}|{item.Shape}|{item.ShapePoints}|{item.ShapeInner}|{pw}x{ph}");

    /// <summary>
    /// Leiste als Bild (32 bpp, vormultipliziertes Alpha, BGRA) über die ganze Elementfläche w×h,
    /// in Pixelgröße w*scale × h*scale. null, wenn es keine Leiste gibt.
    /// </summary>
    public static Bitmap? Render(PinItem item, float w, float h, float scale)
    {
        if (!Applies(item) || w < 4 || h < 4) return null;
        // sehr große Rahmen etwas gröber rechnen (Leiste bleibt scharf genug, spart Zeit und Speicher)
        float maxPx = 3_000_000f;
        if (w * h * scale * scale > maxPx) scale = MathF.Sqrt(maxPx / (w * h));
        int pw = Math.Max(4, (int)MathF.Round(w * scale)), ph = Math.Max(4, (int)MathF.Round(h * scale));

        // 1) Maske der Leiste
        float bandRef;
        var mask = new byte[pw * ph];
        using (var mb = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb))
        {
            using (var g = Graphics.FromImage(mb))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TranslateTransform(pw / 2f, ph / 2f);
                g.ScaleTransform(pw / w, ph / h);
                bandRef = FillBand(g, item, w, h);
            }
            var data = mb.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
            var row = new byte[pw * 4];
            for (int y = 0; y < ph; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < pw; x++) mask[y * pw + x] = row[x * 4 + 3];
            }
            mb.UnlockBits(data);
        }
        if (bandRef <= 0) return null;
        float s = pw / w;   // Pixel je Element-Einheit

        // 2) Abstand zur Kante der Leiste (in Pixeln)
        var dist = Distance(mask, pw, ph);
        var soft = Blur(dist, mask, pw, ph);   // nur für die Neigung

        // 3) Licht und Werkstoff
        var output = new byte[pw * ph * 4];
        var look = Look.For(item);
        float c = Math.Max(1f, bandRef * s * 0.5f);   // halbe Leistenbreite in Pixeln
        float bevel = Math.Clamp(bandRef * s * 0.28f, 1.5f, c);
        var L = Normalize(-0.45f, -0.65f, 0.62f);       // Licht von oben links
        var H = Normalize(L.X, L.Y, L.Z + 1f);
        for (int y = 0; y < ph; y++)
            for (int x = 0; x < pw; x++)
            {
                int i = y * pw + x;
                byte a = mask[i];
                if (a == 0) continue;
                float d = dist[i];
                // Steigung des Profils aus dem Abstand (Gradient der Abstandsfunktion × Ableitung des Profils)
                float gx = (Sample(soft, pw, ph, x + 1, y) - Sample(soft, pw, ph, x - 1, y)) * 0.5f;
                float gy = (Sample(soft, pw, ph, x, y + 1) - Sample(soft, pw, ph, x, y - 1)) * 0.5f;
                float slope = item.Profile switch
                {
                    PinProfile.Rounded => RoundSlope(d, c),
                    PinProfile.Bevel => d < bevel ? 0.9f : 0f,
                    _ => d < 1.2f ? 0.5f : 0f,
                };
                var n = Normalize(-gx * slope, -gy * slope, 1f);
                float lx = (x / s) - w / 2, ly = (y / s) - h / 2;   // Element-Koordinaten (für Muster)
                // Richtung entlang der Leiste (senkrecht zum Abstandsgefälle), einheitlich ausgerichtet: so laufen
                // Maserung und Schliff je Seite durch und stoßen an den Ecken wie Gehrungsfugen aneinander
                float gl = MathF.Sqrt(gx * gx + gy * gy);
                float tx = gl > 1e-4f ? -gy / gl : 1, ty = gl > 1e-4f ? gx / gl : 0;
                if (tx < -1e-3f || (MathF.Abs(tx) <= 1e-3f && ty < 0)) { tx = -tx; ty = -ty; }
                float along = lx * tx + ly * ty, across = -lx * ty + ly * tx;
                var col = look.Shade(n, L, H, along, across, lx, ly);
                float alpha = a / 255f;
                output[i * 4 + 0] = ToByte(col.B * alpha);
                output[i * 4 + 1] = ToByte(col.G * alpha);
                output[i * 4 + 2] = ToByte(col.R * alpha);
                output[i * 4 + 3] = a;
            }

        var bmp = new Bitmap(pw, ph, PixelFormat.Format32bppPArgb);
        var bd = bmp.LockBits(new Rectangle(0, 0, pw, ph), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        for (int y = 0; y < ph; y++) Marshal.Copy(output, y * pw * 4, bd.Scan0 + y * bd.Stride, pw * 4);
        bmp.UnlockBits(bd);
        return bmp;
    }

    /// <summary>Gewölbtes Profil (Viertelkreis bis zur Mitte der Leiste): Steigung abhängig vom Abstand zur Kante.</summary>
    private static float RoundSlope(float d, float c)
    {
        float t = Math.Clamp(d / c, 0, 1);
        // h = sqrt(1-(1-t)^2) → dh/dt = (1-t)/sqrt(1-(1-t)^2); begrenzt, damit die Kante nicht schwarz wird
        float u = 1 - t;
        return Math.Min(2.6f, u / MathF.Sqrt(Math.Max(0.02f, 1 - u * u)) * 1.25f + 0.25f * u);
    }

    /// <summary>Fläche der Leiste weiß füllen (Element-Koordinaten); gibt die typische Leistenbreite zurück.</summary>
    private static float FillBand(Graphics g, PinItem item, float w, float h)
    {
        var style = item.FrameStyle;
        if (item.Shape != PinShape.Rectangle)
        {
            var (bw, bh) = PinShapes.Box(item, w, h);
            float band = style == PinFrameStyle.Passepartout ? PinFrame.PassepartoutOuter(bw, bh, item.WidthK) : PinShapes.BorderWidth(style, bw, bh, item.WidthK);
            if (band <= 0) return 0;
            using var path = new GraphicsPath();
            path.AddPolygon(PinShapes.Outline(item, w, h));
            g.SetClip(path);
            using var pen = new Pen(Color.White, 2 * band) { LineJoin = LineJoin.Round };
            g.DrawPath(pen, path);
            g.ResetClip();
            return band;
        }

        var outer = new RectangleF(-w / 2, -h / 2, w, h);
        float radius = PinFrame.Radius(style, w, h);
        using var ring = new GraphicsPath(FillMode.Alternate);
        AddRounded(ring, outer, radius);
        var ins = PinFrame.Insets(style, w, h, item.WidthK);
        float bandRef;
        if (style == PinFrameStyle.Passepartout)
        {
            float o = PinFrame.PassepartoutOuter(w, h, item.WidthK);
            ring.AddRectangle(RectangleF.Inflate(outer, -o, -o));
            bandRef = o;
        }
        else if (style == PinFrameStyle.Outline)
        {
            float lw = PinFrame.OutlineWidth(w, h, item.WidthK);
            ring.AddRectangle(RectangleF.Inflate(outer, -lw, -lw));
            bandRef = lw;
        }
        else
        {
            var content = new RectangleF(outer.X + ins.L, outer.Y + ins.T, Math.Max(1, w - ins.L - ins.R), Math.Max(1, h - ins.T - ins.B));
            AddRounded(ring, content, PinFrame.InnerRadius(style, w, h, item.WidthK));
            bandRef = Math.Min(Math.Min(ins.L, ins.R), Math.Min(ins.T, ins.B));
        }
        using var b = new SolidBrush(Color.White);
        g.FillPath(b, ring);
        return bandRef;
    }

    private static void AddRounded(GraphicsPath p, RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return; }
        p.StartFigure();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
    }

    // ------------------------------------------------------------ Distanztransformation (Felzenszwalb & Huttenlocher)

    /// <summary>Euklidischer Abstand jedes Leisten-Pixels zum nächsten Pixel außerhalb der Leiste.</summary>
    private static float[] Distance(byte[] mask, int w, int h)
    {
        // mit 1 Pixel Rand rechnen: außerhalb des Bildes ist auch "außerhalb der Leiste" –
        // sonst hätte die Außenkante (sie liegt genau am Bildrand) keinen Abstand 0
        int W = w + 2, Hh = h + 2;
        var pm = new byte[W * Hh];
        for (int y = 0; y < h; y++) Array.Copy(mask, y * w, pm, (y + 1) * W + 1, w);
        var full = DistanceRaw(pm, W, Hh);
        var f = new float[w * h];
        for (int y = 0; y < h; y++) Array.Copy(full, (y + 1) * W + 1, f, y * w, w);
        return f;
    }

    /// <summary>Abstandsfeld leicht weichzeichnen (für die Neigung): Treppenstufen schräger Kanten verschwinden.</summary>
    private static float[] Blur(float[] src, byte[] mask, int w, int h)
    {
        var tmp = new float[src.Length];
        var dst = new float[src.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            var a = pass == 0 ? src : dst;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = 0; int n = 0;
                    for (int k = -2; k <= 2; k++) { int xx = x + k; if (xx >= 0 && xx < w && mask[y * w + xx] > 0) { s += a[y * w + xx]; n++; } }
                    tmp[y * w + x] = n > 0 ? s / n : a[y * w + x];
                }
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float s = 0; int n = 0;
                    for (int k = -2; k <= 2; k++) { int yy = y + k; if (yy >= 0 && yy < h && mask[yy * w + x] > 0) { s += tmp[yy * w + x]; n++; } }
                    dst[y * w + x] = n > 0 ? s / n : tmp[y * w + x];
                }
        }
        return dst;
    }

    private static float[] DistanceRaw(byte[] mask, int w, int h)
    {
        const float Inf = 1e20f;
        var f = new float[w * h];
        for (int i = 0; i < f.Length; i++) f[i] = mask[i] >= 128 ? Inf : 0;
        int n = Math.Max(w, h);
        var buf = new float[n]; var outBuf = new float[n]; var v = new int[n]; var z = new float[n + 1];
        for (int x = 0; x < w; x++)
        {
            for (int y = 0; y < h; y++) buf[y] = f[y * w + x];
            Edt1D(buf, h, outBuf, v, z);
            for (int y = 0; y < h; y++) f[y * w + x] = outBuf[y];
        }
        for (int y = 0; y < h; y++)
        {
            Array.Copy(f, y * w, buf, 0, w);
            Edt1D(buf, w, outBuf, v, z);
            for (int x = 0; x < w; x++) f[y * w + x] = MathF.Sqrt(outBuf[x]);
        }
        // weiche Kante: Pixel am Rand der Maske um den Bedeckungsanteil verschieben
        for (int i = 0; i < f.Length; i++)
            if (mask[i] > 0 && mask[i] < 255) f[i] = Math.Max(0, f[i] - 0.5f + mask[i] / 255f);
        return f;
    }

    private static void Edt1D(float[] f, int n, float[] d, int[] v, float[] z)
    {
        int k = 0;
        v[0] = 0; z[0] = float.NegativeInfinity; z[1] = float.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            float s = Inter(f, q, v[k]);
            while (s <= z[k]) { k--; s = Inter(f, q, v[k]); }   // z[0] = -∞: k bleibt ≥ 0
            k++;
            v[k] = q; z[k] = s; z[k + 1] = float.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            int p = v[k];
            d[q] = (q - p) * (q - p) + f[p];
        }
    }

    private static float Inter(float[] f, int q, int p) => ((f[q] + (float)q * q) - (f[p] + (float)p * p)) / (2f * q - 2f * p);

    private static float Sample(float[] d, int w, int h, int x, int y) =>
        d[Math.Clamp(y, 0, h - 1) * w + Math.Clamp(x, 0, w - 1)];

    // ------------------------------------------------------------ Werkstoffe

    private readonly record struct V3(float X, float Y, float Z);
    private readonly record struct Rgb(float R, float G, float B)
    {
        public static Rgb operator *(Rgb a, float k) => new(a.R * k, a.G * k, a.B * k);
        public static Rgb operator +(Rgb a, Rgb b) => new(a.R + b.R, a.G + b.G, a.B + b.B);
        public static Rgb Lerp(Rgb a, Rgb b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    }

    private static V3 Normalize(float x, float y, float z)
    {
        float l = MathF.Sqrt(x * x + y * y + z * z);
        return new V3(x / l, y / l, z / l);
    }

    private static float Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    private static byte ToByte(float v) => (byte)Math.Clamp((int)(v * 255f + 0.5f), 0, 255);
    private static Rgb FromArgb(int argb) => new(((argb >> 16) & 255) / 255f, ((argb >> 8) & 255) / 255f, (argb & 255) / 255f);

    private sealed class Look
    {
        public PinMaterial Kind;
        public Rgb Base, Dark, Spec;
        public float Shine, SpecK;

        public static Look For(PinItem item) => item.Material switch
        {
            PinMaterial.Lacquer => new Look { Kind = PinMaterial.Lacquer, Base = FromArgb(item.FrameColor), Spec = new(1, 1, 1), Shine = 60, SpecK = 0.75f },
            PinMaterial.Gold => Metal(new(0.86f, 0.66f, 0.24f), new(1.00f, 0.88f, 0.55f), 28),
            PinMaterial.Silver => Metal(new(0.78f, 0.79f, 0.81f), new(1, 1, 1), 32),
            PinMaterial.Chrome => new Look { Kind = PinMaterial.Chrome, Base = new(0.85f, 0.87f, 0.90f), Spec = new(1, 1, 1), Shine = 90, SpecK = 1 },
            PinMaterial.Copper => Metal(new(0.76f, 0.42f, 0.26f), new(1.00f, 0.76f, 0.60f), 26),
            PinMaterial.Brass => Metal(new(0.76f, 0.64f, 0.33f), new(1.00f, 0.93f, 0.66f), 24),
            PinMaterial.Oak => Wood(new(0.78f, 0.60f, 0.38f), new(0.56f, 0.39f, 0.21f)),
            PinMaterial.Walnut => Wood(new(0.46f, 0.30f, 0.19f), new(0.25f, 0.15f, 0.09f)),
            PinMaterial.Cherry => Wood(new(0.70f, 0.36f, 0.22f), new(0.46f, 0.20f, 0.12f)),
            _ => new Look { Kind = PinMaterial.None, Base = FromArgb(item.FrameColor) },
        };

        private static Look Metal(Rgb b, Rgb spec, float shine) => new() { Kind = PinMaterial.Gold, Base = b, Spec = spec, Shine = shine, SpecK = 0.9f };
        private static Look Wood(Rgb light, Rgb dark) => new() { Kind = PinMaterial.Oak, Base = light, Dark = dark, Spec = new(1, 0.97f, 0.9f), Shine = 40, SpecK = 0.22f };

        /// <summary>
        /// Farbe eines Pixels: n = Normale, L/H = Licht/Halbvektor, along/across = Lage entlang bzw. quer zur Leiste,
        /// (x, y) = Lage im Element (alles in Element-Einheiten = Bildschirmpixel).
        /// </summary>
        public Rgb Shade(V3 n, V3 L, V3 H, float along, float across, float x, float y)
        {
            float diff = Math.Max(0, Dot(n, L));
            float spec = MathF.Pow(Math.Max(0, Dot(n, H)), Shine);
            // Spiegelrichtung (Blick von vorn): R.Y < 0 zeigt nach oben ("Himmel")
            float ry = 2 * n.Z * n.Y, rx = 2 * n.Z * n.X;
            switch (Kind)
            {
                case PinMaterial.Chrome:
                {
                    // Umgebung: heller Himmel oben, harter Horizont, dunkler Boden – typische Chrom-Streifen
                    // Flache Stellen spiegeln den hellen Himmel knapp über dem Horizont; nach unten geneigte Kanten den dunklen Boden
                    // Licht kommt von links oben: nach rechts geneigte Flächen spiegeln eher den Boden
                    float t = 0.9f * ry + 0.55f * rx - 0.18f + 0.03f * Noise.Value(along * 0.01f, across * 0.3f);
                    Rgb sky = Rgb.Lerp(new(0.66f, 0.71f, 0.78f), new(0.99f, 1f, 1f), Math.Clamp(-t * 1.6f, 0, 1));
                    Rgb ground = Rgb.Lerp(new(0.36f, 0.35f, 0.34f), new(0.12f, 0.12f, 0.13f), Math.Clamp(t * 1.6f, 0, 1));
                    float horizon = Smooth(-0.06f, 0.06f, t);
                    var env = Rgb.Lerp(sky, ground, horizon);
                    return env * 0.95f + Spec * (spec * SpecK);
                }
                case PinMaterial.Gold:   // Metalle allgemein (Gold, Silber, Kupfer, Messing)
                {
                    float brushed = 0.06f * (Noise.Value(across * 1.7f, along * 0.015f) - 0.5f);   // feiner Schliff entlang der Leiste
                    float env = 0.55f + 0.45f * Math.Clamp(-ry * 0.9f - rx * 0.3f, -1, 1);   // oben heller, unten dunkler
                    var col = Base * (0.10f + 0.62f * diff + 0.22f * env + brushed);
                    return col + Spec * (spec * SpecK) + Base * (0.30f * MathF.Pow(Math.Max(0, Dot(n, H)), Shine * 0.25f));
                }
                case PinMaterial.Oak:   // Hölzer
                {
                    // Maserung: Linien gleichen Abstands zur Kante, leicht gewellt, dazu feine Poren
                    // Jahresringe als Linien entlang der Leiste, sanft gewellt; dazu lange Poren-Striche und Farbschwankung
                    float warp = Noise.Fbm(along * 0.006f, across * 0.04f) * 5f;
                    float g = across * 0.32f + warp;
                    g -= MathF.Floor(g);
                    float line = MathF.Pow(Math.Abs(MathF.Sin(g * MathF.PI)), 8f);
                    float broad = Noise.Fbm(along * 0.003f + 3.1f, across * 0.02f);
                    float pores = Noise.Value(across * 1.4f, along * 0.06f);
                    var wood = Rgb.Lerp(Base, Dark, Math.Clamp(0.08f + line * 0.62f + (broad - 0.5f) * 0.5f + pores * 0.16f, 0, 1));
                    return wood * (0.22f + 0.80f * diff) + Spec * (spec * SpecK);
                }
                case PinMaterial.Lacquer:
                {
                    var col = Base * (0.22f + 0.85f * diff);
                    float env = Smooth(-0.6f, 0.1f, -ry) * 0.18f;   // Spiegelung des hellen Himmels oben
                    return col + new Rgb(env, env, env) + Spec * (spec * SpecK);
                }
                default:
                    return Base * (0.35f + 0.65f * diff);
            }
        }

        private static float Smooth(float a, float b, float x)
        {
            float t = Math.Clamp((x - a) / (b - a), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }

    /// <summary>Einfaches Wert-Rauschen (0..1) und fraktales Rauschen für Maserung und gebürstetes Metall.</summary>
    private static class Noise
    {
        private static float Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (float)0xFFFFFF;
            }
        }

        public static float Value(float x, float y)
        {
            int xi = (int)MathF.Floor(x), yi = (int)MathF.Floor(y);
            float fx = x - xi, fy = y - yi;
            float u = fx * fx * (3 - 2 * fx), v = fy * fy * (3 - 2 * fy);
            float a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return a + (b - a) * u + (c - a) * v + (a - b - c + d) * u * v;
        }

        public static float Fbm(float x, float y)
        {
            float s = 0, amp = 0.5f;
            for (int i = 0; i < 4; i++) { s += Value(x, y) * amp; x *= 2.03f; y *= 2.03f; amp *= 0.5f; }
            return s;
        }
    }
}
