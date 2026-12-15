using System.Text.Json.Serialization;

namespace WALLPAPERmanager;

/// <summary>
/// Pinwand: frei angeordnete, gedrehte und überlappende Videos und Bilder.
/// Positionen und Größen sind relativ zur Bildschirmfläche gespeichert (0..1),
/// damit die Pinwand bei einer anderen Auflösung mitskaliert.
/// </summary>
public sealed class PinboardLayout
{
    public int BackgroundColor { get; set; } = unchecked((int)0xFF2B2B2B);   // ARGB
    public string? BackgroundImage { get; set; }
    /// <summary>Live gerechnete Szene als Hintergrund (hat Vorrang vor dem Hintergrundbild).</summary>
    public SceneKind BackgroundScene { get; set; }
    public List<PinItem> Items { get; set; } = new();   // Reihenfolge = Ebenen (letztes oben)

    [JsonIgnore] public bool HasContent => Items.Count > 0 || !string.IsNullOrEmpty(BackgroundImage) || BackgroundScene != SceneKind.None;

    public PinboardLayout Clone() => new()
    {
        BackgroundColor = BackgroundColor,
        BackgroundImage = BackgroundImage,
        BackgroundScene = BackgroundScene,
        Items = Items.Select(i => i.Clone()).ToList(),
    };
}

public enum PinFit { Fill, Fit }

/// <summary>Wiedergabe eines einzelnen Rahmens, gesteuert auf dem Desktop (nicht gespeichert).</summary>
public enum FrameMode { Normal, Paused, Forward, Backward }

public readonly record struct FrameControl(FrameMode Mode, double Speed)
{
    public static readonly FrameControl Normal = new(FrameMode.Normal, 1);
    public static readonly double[] Speeds = { 0.1, 0.2, 0.3, 0.4, 0.5, 0.75, 1, 1.5, 2, 4 };

    // Die App läuft mit InvariantGlobalization (spart Speicher) – deutsche Kultur gibt es dort nicht,
    // daher das Komma selbst setzen.
    public static string SpeedLabel(double s) =>
        s.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + "×";

    /// <summary>
    /// Durchgehende Tempo-Skala mit Richtung: ◀ 4× … ◀ 0,1× | ▶ 0,1× … ▶ 4× (negativ = rückwärts).
    /// Das Mausrad wandert darauf entlang – über die langsamste Stufe hinaus kehrt sich die Richtung um.
    /// </summary>
    public static readonly double[] SignedSpeeds =
        Speeds.Reverse().Select(s => -s).Concat(Speeds).ToArray();

    /// <summary>Tempo mit Vorzeichen (negativ = rückwärts).</summary>
    public double Signed => Mode == FrameMode.Backward ? -Speed : Speed;

    public static FrameControl FromSigned(double signed) =>
        new(signed < 0 ? FrameMode.Backward : FrameMode.Forward, Math.Abs(signed));

    /// <summary>Eine Stufe weiter auf der Skala (dir = +1 Richtung vorwärts/schneller, -1 Richtung rückwärts).</summary>
    public FrameControl StepSigned(int dir)
    {
        double cur = Signed;
        int i = Array.FindIndex(SignedSpeeds, s => Math.Abs(s - cur) < 0.001);
        if (i < 0) i = Array.IndexOf(SignedSpeeds, 1.0);
        return FromSigned(SignedSpeeds[Math.Clamp(i + dir, 0, SignedSpeeds.Length - 1)]);
    }
}

/// <summary>Merkt sich für 30 s, ob ein Pfad ein Ordner ist (langsame oder nicht erreichbare Laufwerke).</summary>
internal static class PathCache
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (bool IsFolder, DateTime Until)> Folders =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool IsFolder(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        var now = DateTime.UtcNow;
        if (Folders.TryGetValue(path, out var e) && e.Until > now) return e.IsFolder;
        bool f = Directory.Exists(path);
        Folders[path] = (f, now.AddSeconds(30));
        return f;
    }

    public static void Invalidate(string path) => Folders.TryRemove(path, out _);
}

/// <summary>Rahmenstil. Die Werte 5/6 (früher "Mit Klebeband"/"Mit Pinnnadel") werden beim Laden in
/// Klassisch + Befestigung umgewandelt; neue Stile hängen hinten an, damit gespeicherte Werte gültig bleiben.</summary>
public enum PinFrameStyle { None = 0, Thin = 1, Classic = 2, Polaroid = 3, Rounded = 4, LegacyTape = 5, LegacyPin = 6, Wide = 7, Passepartout = 8, Film = 9, Outline = 10 }

/// <summary>Umriss eines Rahmens. Rechteck = bisheriges Verhalten (Rahmenstile mit Ecken).</summary>
public enum PinShape { Rectangle, Circle, Ellipse, Star, Heart, Polygon }

/// <summary>
/// Formen für Rahmen: Umriss als Punktliste (Element-Koordinaten, Mitte = 0/0) – gemeinsam für Desktop-Renderer
/// und Editor. Das Video wird in den Umriss "ausgestanzt", der Rand läuft innen entlang des Umrisses.
/// </summary>
public static class PinShapes
{
    public static readonly PinShape[] All = Enum.GetValues<PinShape>();

    public static string Label(PinShape s) => s switch
    {
        PinShape.Rectangle => "Rechteck",
        PinShape.Circle => "Kreis",
        PinShape.Ellipse => "Oval (füllt das Element)",
        PinShape.Star => "Stern",
        PinShape.Heart => "Herz",
        PinShape.Polygon => "Vieleck",
        _ => s.ToString(),
    };

    public static bool HasPoints(PinShape s) => s is PinShape.Star or PinShape.Polygon;

    /// <summary>Größe der Form im Element: Oval füllt es, die übrigen Formen behalten ihre Proportionen.</summary>
    public static (float W, float H) Box(PinItem item, float w, float h)
    {
        if (item.Shape is PinShape.Rectangle or PinShape.Ellipse) return (w, h);
        float s = Math.Min(w, h);
        return (s, s);
    }

    /// <summary>Breite des Randes entlang des Umrisses (0 = ohne Rand).</summary>
    public static float BorderWidth(PinFrameStyle style, float bw, float bh, float k = 1) => style switch
    {
        PinFrameStyle.None => 0,
        PinFrameStyle.Outline => PinFrame.OutlineWidth(bw, bh, k),
        PinFrameStyle.Thin => PinFrame.Insets(PinFrameStyle.Thin, bw, bh, k).L,
        PinFrameStyle.Wide => PinFrame.Insets(PinFrameStyle.Wide, bw, bh, k).L,
        _ => PinFrame.Insets(PinFrameStyle.Classic, bw, bh, k).L,
    };

    /// <summary>Breite des Kartons beim Passepartout (zusätzlich zur Rahmenleiste).</summary>
    public static float MatWidth(float bw, float bh, float k = 1) => Math.Min(Math.Min(bw, bh) * 0.3f, Math.Max(6f, Math.Min(bw, bh) * 0.065f) * k);

    /// <summary>Bereich innerhalb der Form für Schilder (Pause, Tempo, Marker), relativ zur Formgröße.</summary>
    public static float BadgeScale(PinItem item) => item.Shape switch
    {
        PinShape.Circle or PinShape.Ellipse => 0.68f,
        PinShape.Heart => 0.55f,
        PinShape.Star => (float)Math.Clamp(item.ShapeInner, 0.2, 0.85) * 0.68f,
        PinShape.Polygon => 0.62f,
        _ => 1f,
    };

    /// <summary>
    /// Fläche für Schilder (Pause/Tempo, Marker A/B, Hinweise) innerhalb einer Form: oben die erste Höhe, ab der
    /// ein Schild der Größe needW×needH ganz hineinpasst (mit Abstand inset zum Umriss), unten entsprechend die letzte.
    /// So sitzen die Schilder am Rand statt in der Mitte – beim Stern direkt unter den oberen Zacken.
    /// Leer, wenn nichts passt.
    /// </summary>
    public static RectangleF BadgeArea(PointF[] pts, float needW, float needH, float inset)
    {
        float minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        float step = Math.Max(1f, (maxY - minY) / 240f);
        float topY = float.NaN, left = 0, right = 0;
        for (float y = minY + inset; y + needH <= maxY - inset; y += step)
        {
            if (Fits(pts, y, y + needH, inset, needW) is { } f) { topY = y; left = f.L; right = f.R; break; }
        }
        if (float.IsNaN(topY)) return RectangleF.Empty;
        float botY = topY + needH;
        for (float y = maxY - inset; y - needH >= topY; y -= step)
        {
            if (Fits(pts, y - needH, y, inset, needW) != null) { botY = y; break; }
        }
        return RectangleF.FromLTRB(left, topY, right, Math.Max(botY, topY + needH));
    }

    /// <summary>Breitester waagrechter Bereich, der von y1 bis y2 ganz innerhalb der Form liegt (mindestens needW breit).</summary>
    private static (float L, float R)? Fits(PointF[] pts, float y1, float y2, float inset, float needW)
    {
        var a = Widest(pts, y1);
        var b = Widest(pts, y2);
        var c = Widest(pts, (y1 + y2) / 2);
        if (a == null || b == null || c == null) return null;
        float l = Math.Max(a.Value.L, Math.Max(b.Value.L, c.Value.L)) + inset;
        float r = Math.Min(a.Value.R, Math.Min(b.Value.R, c.Value.R)) - inset;
        return r - l >= needW ? (l, r) : null;
    }

    private static (float L, float R)? Widest(PointF[] p, float y)
    {
        var xs = new List<float>(8);
        for (int i = 0; i < p.Length; i++)
        {
            var a = p[i]; var b = p[(i + 1) % p.Length];
            if ((a.Y <= y && b.Y > y) || (b.Y <= y && a.Y > y))
                xs.Add(a.X + (y - a.Y) * (b.X - a.X) / (b.Y - a.Y));
        }
        xs.Sort();
        (float L, float R)? best = null;
        for (int i = 0; i + 1 < xs.Count; i += 2)
            if (best == null || xs[i + 1] - xs[i] > best.Value.R - best.Value.L) best = (xs[i], xs[i + 1]);
        return best;
    }

    /// <summary>Umriss als geschlossenes Vieleck in Element-Koordinaten (Mitte = 0/0).</summary>
    public static PointF[] Outline(PinItem item, float w, float h)
    {
        var (bw, bh) = Box(item, w, h);
        switch (item.Shape)
        {
            case PinShape.Circle:
            case PinShape.Ellipse:
            {
                int n = 160;
                var p = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    double a = i * 2 * Math.PI / n;
                    p[i] = new PointF((float)(Math.Cos(a) * bw / 2), (float)(Math.Sin(a) * bh / 2));
                }
                return p;
            }
            case PinShape.Star:
            {
                int n = Math.Clamp(item.ShapePoints, 3, 24);
                double inner = Math.Clamp(item.ShapeInner, 0.2, 0.85);
                var p = new PointF[2 * n];
                for (int i = 0; i < 2 * n; i++)
                {
                    double a = -Math.PI / 2 + i * Math.PI / n, r = i % 2 == 0 ? 1 : inner;
                    p[i] = new PointF((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
                }
                return FitInto(p, bw, bh);
            }
            case PinShape.Polygon:
            {
                int n = Math.Clamp(item.ShapePoints, 3, 24);
                var p = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    double a = -Math.PI / 2 + i * 2 * Math.PI / n;
                    p[i] = new PointF((float)Math.Cos(a), (float)Math.Sin(a));
                }
                return FitInto(p, bw, bh);
            }
            case PinShape.Heart:
            {
                int n = 180;
                var p = new PointF[n];
                for (int i = 0; i < n; i++)
                {
                    double t = i * 2 * Math.PI / n, s = Math.Sin(t);
                    double x = 16 * s * s * s;
                    double y = 13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t);
                    p[i] = new PointF((float)x, (float)-y);   // y nach unten
                }
                return FitInto(p, bw, bh);
            }
            default:
                return new[] { new PointF(-w / 2, -h / 2), new PointF(w / 2, -h / 2), new PointF(w / 2, h / 2), new PointF(-w / 2, h / 2) };
        }
    }

    /// <summary>Punkte gleichmäßig skaliert und mittig in eine Box der Größe w×h einpassen.</summary>
    private static PointF[] FitInto(PointF[] p, float w, float h)
    {
        float minX = p.Min(q => q.X), maxX = p.Max(q => q.X), minY = p.Min(q => q.Y), maxY = p.Max(q => q.Y);
        float s = Math.Min(w / Math.Max(1e-6f, maxX - minX), h / Math.Max(1e-6f, maxY - minY));
        float cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
        for (int i = 0; i < p.Length; i++) p[i] = new PointF((p[i].X - cx) * s, (p[i].Y - cy) * s);
        return p;
    }
}

/// <summary>Befestigung bzw. Verzierung – unabhängig vom Rahmenstil.</summary>
public enum PinDecoration { None, Pin, PinsTwo, PinsFour, TapeTop, TapeCorners, TapeAllCorners, TapeSides, Clip }

public static class PinColors
{
    public const int Paper = unchecked((int)0xFFF7F7F2);
    public const int PinRed = unchecked((int)0xFFD32F2F);
    public const int Tape = unchecked((int)0xFFF3E3B5);
    public const int Silver = unchecked((int)0xFFB8BEC4);
    public const int Mat = unchecked((int)0xFFFAF8F2);   // Passepartout-Karton

    /// <summary>Schnellauswahl im Editor.</summary>
    public static readonly (string Name, int Argb)[] FramePresets =
    {
        ("Papierweiß", Paper), ("Reinweiß", unchecked((int)0xFFFFFFFF)), ("Creme", unchecked((int)0xFFF1E6CF)),
        ("Schwarz", unchecked((int)0xFF1A1A1A)), ("Grau", unchecked((int)0xFF8A8A8A)), ("Holz", unchecked((int)0xFF8D5B34)),
        ("Gold", unchecked((int)0xFFC9A44C)), ("Silber", unchecked((int)0xFFC0C4C8)), ("Rosé", unchecked((int)0xFFF2C4CE)),
        ("Mint", unchecked((int)0xFFBFE3D0)), ("Himmelblau", unchecked((int)0xFFBBD7F0)), ("Rot", unchecked((int)0xFFB3261E)),
    };

    public static readonly (string Name, int Argb)[] AccentPresets =
    {
        ("Rot", PinRed), ("Klebeband beige", Tape), ("Gelb", unchecked((int)0xFFF6C744)), ("Grün", unchecked((int)0xFF43A047)),
        ("Blau", unchecked((int)0xFF1E88E5)), ("Lila", unchecked((int)0xFF8E44AD)), ("Rosa", unchecked((int)0xFFF48FB1)),
        ("Schwarz", unchecked((int)0xFF222222)), ("Weiß", unchecked((int)0xFFFFFFFF)), ("Silber", Silver),
    };
}

/// <summary>Maße der Rahmenstile und Befestigungen – gemeinsam für Desktop-Renderer und Editor.</summary>
public static class PinFrame
{
    /// <summary>Reihenfolge in der Auswahl (ohne die alten Werte 5/6).</summary>
    public static readonly PinFrameStyle[] Styles =
    {
        PinFrameStyle.None, PinFrameStyle.Thin, PinFrameStyle.Classic, PinFrameStyle.Wide, PinFrameStyle.Polaroid,
        PinFrameStyle.Rounded, PinFrameStyle.Passepartout, PinFrameStyle.Film, PinFrameStyle.Outline,
    };

    public static readonly PinDecoration[] Decorations = Enum.GetValues<PinDecoration>();

    public static string Label(PinFrameStyle s) => s switch
    {
        PinFrameStyle.None => "Ohne Rahmen",
        PinFrameStyle.Thin => "Schmal",
        PinFrameStyle.Classic => "Klassisch",
        PinFrameStyle.Wide => "Breit",
        PinFrameStyle.Polaroid => "Polaroid (unten breiter)",
        PinFrameStyle.Rounded => "Abgerundet",
        PinFrameStyle.Passepartout => "Passepartout (Rahmen mit Karton)",
        PinFrameStyle.Film => "Filmstreifen",
        PinFrameStyle.Outline => "Nur Kontur (Linie)",
        _ => s.ToString(),
    };

    public static string Label(PinDecoration d) => d switch
    {
        PinDecoration.None => "Keine",
        PinDecoration.Pin => "Pinnnadel oben",
        PinDecoration.PinsTwo => "2 Pinnnadeln oben",
        PinDecoration.PinsFour => "4 Pinnnadeln (alle Ecken)",
        PinDecoration.TapeTop => "Klebeband oben mittig",
        PinDecoration.TapeCorners => "Klebeband an den oberen Ecken",
        PinDecoration.TapeAllCorners => "Klebeband an allen Ecken",
        PinDecoration.TapeSides => "Klebeband links und rechts",
        PinDecoration.Clip => "Büroklammer",
        _ => d.ToString(),
    };

    public static bool IsTape(PinDecoration d) => d is PinDecoration.TapeTop or PinDecoration.TapeCorners or PinDecoration.TapeAllCorners or PinDecoration.TapeSides;
    public static bool IsPin(PinDecoration d) => d is PinDecoration.Pin or PinDecoration.PinsTwo or PinDecoration.PinsFour;

    /// <summary>Kleinster und größter Breitenfaktor (Regler im Editor, in Prozent 25–400).</summary>
    public const double MinWidth = 0.25, MaxWidth = 4;

    /// <summary>
    /// Rahmenbreiten links, oben, rechts, unten in Pixeln. k = Breitenfaktor des Elements (1 = Standard des Stils);
    /// begrenzt, damit vom Inhalt immer mindestens ein Drittel übrig bleibt.
    /// </summary>
    public static (float L, float T, float R, float B) Insets(PinFrameStyle s, float w, float h, float k = 1)
    {
        var i = RawInsets(s, w, h, k);
        float fx = (i.L + i.R) > w * 0.66f ? w * 0.66f / (i.L + i.R) : 1;
        float fy = (i.T + i.B) > h * 0.66f ? h * 0.66f / (i.T + i.B) : 1;
        float f = Math.Min(fx, fy);
        return (i.L * f, i.T * f, i.R * f, i.B * f);
    }

    private static (float L, float T, float R, float B) RawInsets(PinFrameStyle s, float w, float h, float k)
    {
        float m = Math.Min(w, h);
        switch (s)
        {
            case PinFrameStyle.None: return (0, 0, 0, 0);
            case PinFrameStyle.Thin: { float b = Math.Max(1f, Math.Max(2f, m * 0.012f) * k); return (b, b, b, b); }
            case PinFrameStyle.Wide: { float b = Math.Max(8f, m * 0.075f) * k; return (b, b, b, b); }
            case PinFrameStyle.Polaroid: { float b = Math.Max(5f, m * 0.045f) * k; return (b, b, b, Math.Max(14f, m * 0.16f) * k); }
            case PinFrameStyle.Passepartout: { float b = PassepartoutOuter(w, h, k) + Math.Max(6f, m * 0.065f) * k; return (b, b, b, b); }
            case PinFrameStyle.Film: { float side = Math.Max(3f, m * 0.025f) * k, band = Math.Max(10f, m * 0.11f) * k; return (side, band, side, band); }
            case PinFrameStyle.Outline: { float b = OutlineWidth(w, h, k); return (b, b, b, b); }
            default: { float b = Math.Max(4f, m * 0.035f) * k; return (b, b, b, b); }   // Klassisch, Abgerundet
        }
    }

    /// <summary>Breite der äußeren Rahmenleiste beim Passepartout.</summary>
    public static float PassepartoutOuter(float w, float h, float k = 1) => Math.Max(1f, Math.Max(3f, Math.Min(w, h) * 0.025f) * k);

    public static float OutlineWidth(float w, float h, float k = 1) => Math.Max(1f, Math.Max(2f, Math.Min(w, h) * 0.01f) * k);

    /// <summary>Eckenradius des äußeren Rahmens (0 = eckig).</summary>
    public static float Radius(PinFrameStyle s, float w, float h) =>
        s == PinFrameStyle.Rounded ? Math.Min(w, h) * 0.07f : 0;

    /// <summary>Eckenradius des Inhalts innerhalb des Rahmens.</summary>
    public static float InnerRadius(PinFrameStyle s, float w, float h, float k = 1)
    {
        if (s != PinFrameStyle.Rounded) return 0;
        var i = Insets(s, w, h, k);
        return Math.Max(0, Radius(s, w, h) - i.L * 0.8f);
    }

    /// <summary>Lochung beim Filmstreifen: Rechtecke (Element-Koordinaten, Mitte = 0/0).</summary>
    public static IEnumerable<(float X, float Y, float W, float H)> FilmHoles(float w, float h, float k = 1)
    {
        var ins = Insets(PinFrameStyle.Film, w, h, k);
        float band = ins.T, hh = band * 0.42f, hw = hh * 1.35f, step = hw * 2.1f;
        int n = Math.Max(1, (int)((w - ins.L - ins.R) / step));
        float x0 = -n * step / 2 + (step - hw) / 2;
        for (int i = 0; i < n; i++)
        {
            float x = x0 + i * step;
            yield return (x, -h / 2 + (band - hh) / 2, hw, hh);
            yield return (x, h / 2 - band + (band - hh) / 2, hw, hh);
        }
    }

    /// <summary>Klebestreifen je nach Befestigung: Mitte, Größe, Winkel (Element-Koordinaten, Mitte = 0/0).</summary>
    public static (float Cx, float Cy, float W, float H, float Angle)[] TapeStrips(PinDecoration d, float w, float h)
    {
        float tw = Math.Clamp(Math.Min(w, h) * 0.32f, 30, 260), th = tw * 0.30f;
        float dx = tw * 0.28f, dy = th * 0.15f;
        return d switch
        {
            PinDecoration.TapeTop => new[] { (0f, -h / 2 + dy, tw * 1.1f, th, -3f) },
            PinDecoration.TapeCorners => new[] { (-w / 2 + dx, -h / 2 + dy, tw, th, -38f), (w / 2 - dx, -h / 2 + dy, tw, th, 38f) },
            PinDecoration.TapeAllCorners => new[]
            {
                (-w / 2 + dx, -h / 2 + dy, tw, th, -38f), (w / 2 - dx, -h / 2 + dy, tw, th, 38f),
                (-w / 2 + dx, h / 2 - dy, tw, th, 38f), (w / 2 - dx, h / 2 - dy, tw, th, -38f),
            },
            PinDecoration.TapeSides => new[] { (-w / 2, 0f, tw, th, 6f), (w / 2, 0f, tw, th, -6f) },
            _ => Array.Empty<(float, float, float, float, float)>(),
        };
    }

    /// <summary>Pinnnadeln je nach Befestigung: Mitte und Radius des Kopfes.</summary>
    public static (float Cx, float Cy, float R)[] PinHeads(PinDecoration d, PinFrameStyle style, float w, float h, float k = 1)
    {
        float r = Math.Clamp(Math.Min(w, h) * 0.06f, 7, 48);
        var ins = Insets(style, w, h, k);
        float top = -h / 2 + Math.Max(ins.T * 0.5f, r * 1.3f), bottom = h / 2 - Math.Max(ins.B * 0.5f, r * 1.3f);
        float left = -w / 2 + Math.Max(ins.L * 0.5f, r * 1.3f), right = w / 2 - Math.Max(ins.R * 0.5f, r * 1.3f);
        return d switch
        {
            PinDecoration.Pin => new[] { (0f, top, r) },
            PinDecoration.PinsTwo => new[] { (left, top, r), (right, top, r) },
            PinDecoration.PinsFour => new[] { (left, top, r), (right, top, r), (left, bottom, r), (right, bottom, r) },
            _ => Array.Empty<(float, float, float)>(),
        };
    }

    /// <summary>Büroklammer oben links über der Kante: äußeres und inneres Rechteck (Element-Koordinaten), Strichstärke.</summary>
    public static (RectangleF Outer, RectangleF Inner, float Stroke) Clip(float w, float h)
    {
        float cw = Math.Clamp(Math.Min(w, h) * 0.11f, 10, 80), ch = cw * 3.0f;
        float cx = -w / 2 + Math.Max(cw * 1.6f, w * 0.16f), cy = -h / 2 + ch * 0.2f;
        var outer = new RectangleF(cx - cw / 2, cy - ch / 2, cw, ch);
        var inner = new RectangleF(cx - cw * 0.27f, cy - ch * 0.32f, cw * 0.54f, ch * 0.72f);
        return (outer, inner, Math.Max(1.5f, cw * 0.13f));
    }
}

public sealed class PinItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Video, Bild oder Ordner (Videos und Bilder nacheinander).</summary>
    public string Source { get; set; } = "";
    /// <summary>Mittelpunkt relativ zur Bildschirmbreite/-höhe (0..1).</summary>
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    /// <summary>Breite relativ zur Bildschirmbreite, Höhe relativ zur Bildschirmhöhe (max. 1).</summary>
    public double W { get; set; } = 0.3;
    public double H { get; set; } = 0.3;
    /// <summary>Drehung in Grad, im Uhrzeigersinn.</summary>
    public double Rotation { get; set; }
    private PinFrameStyle _frameStyle = PinFrameStyle.Classic;

    public PinFrameStyle FrameStyle
    {
        get => _frameStyle;
        set
        {
            // bis 1.0.011: "Mit Klebeband"/"Mit Pinnnadel" waren Rahmenstile – jetzt Klassisch + Befestigung
            if (value == PinFrameStyle.LegacyTape) { _frameStyle = PinFrameStyle.Classic; Decoration = PinDecoration.TapeCorners; }
            else if (value == PinFrameStyle.LegacyPin) { _frameStyle = PinFrameStyle.Classic; Decoration = PinDecoration.Pin; }
            else _frameStyle = value;
        }
    }

    /// <summary>Werkstoff der Rahmenleiste (einfarbig, Lack, Metalle, Hölzer) und ihr Querschnitt.</summary>
    public PinMaterial Material { get; set; } = PinMaterial.None;
    /// <summary>Breite der Rahmenleiste als Faktor zur Standardbreite des Stils (0,25–4).</summary>
    public double FrameWidth { get; set; } = 1;
    [JsonIgnore] public float WidthK => (float)Math.Clamp(FrameWidth, PinFrame.MinWidth, PinFrame.MaxWidth);
    public PinProfile Profile { get; set; } = PinProfile.Rounded;

    /// <summary>Umriss des Rahmens (Rechteck, Kreis, Oval, Stern, Herz, Vieleck).</summary>
    public PinShape Shape { get; set; } = PinShape.Rectangle;
    /// <summary>Stern: Anzahl Zacken; Vieleck: Anzahl Ecken.</summary>
    public int ShapePoints { get; set; } = 5;
    /// <summary>Stern: Innenradius relativ zum Außenradius (klein = spitze Zacken).</summary>
    public double ShapeInner { get; set; } = 0.5;

    /// <summary>Befestigung/Verzierung, unabhängig vom Rahmen (Pinnnadeln, Klebeband, Büroklammer).</summary>
    public PinDecoration Decoration { get; set; } = PinDecoration.None;
    /// <summary>Farbe des Rahmens (ARGB).</summary>
    public int FrameColor { get; set; } = PinColors.Paper;
    /// <summary>Farbe der Befestigung: Pinnnadel, Klebeband, Büroklammer (ARGB).</summary>
    public int AccentColor { get; set; } = PinColors.PinRed;

    /// <summary>Nur zum Lesen älterer Einstellungen (bis 1.0.002: "Frame": true/false).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Frame
    {
        get => null;
        set { if (value == false) FrameStyle = PinFrameStyle.None; }
    }

    public bool Shadow { get; set; } = true;

    // Bildausschnitt bei "Füllen": Zoom (1 = ganz zugeschnitten wie bisher) und Lage (-1..1, 0 = Mitte)
    public double Zoom { get; set; } = 1;
    public double PanX { get; set; }
    public double PanY { get; set; }

    [JsonIgnore] public bool HasCrop => Math.Abs(Zoom - 1) > 0.001 || Math.Abs(PanX) > 0.001 || Math.Abs(PanY) > 0.001;

    /// <summary>
    /// Quellausschnitt (Pixel des Videos/Bildes) für "Füllen": wie zugeschnitten, dazu Zoom und Verschiebung.
    /// sw/sh = Größe der Quelle, dw/dh = Größe der Fläche im Rahmen.
    /// </summary>
    public (float X, float Y, float W, float H) CoverCrop(float sw, float sh, float dw, float dh)
    {
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) return (0, 0, Math.Max(1, sw), Math.Max(1, sh));
        float sa = sw / sh, da = dw / dh;
        float cw = sa > da ? sh * da : sw, ch = sa > da ? sh : sw / da;   // zugeschnitten, ohne Zoom
        float z = (float)Math.Clamp(Zoom, 1, 8);
        float w = cw / z, h = ch / z;
        float x = (sw - w) / 2 * (1 + (float)Math.Clamp(PanX, -1, 1));
        float y = (sh - h) / 2 * (1 + (float)Math.Clamp(PanY, -1, 1));
        return (x, y, w, h);
    }
    public bool Sound { get; set; }
    public PinFit Fit { get; set; } = PinFit.Fill;
    /// <summary>Ordner: zufällige Reihenfolge statt nach Name.</summary>
    public bool Shuffle { get; set; }
    /// <summary>Ordner: Elemente mit demselben Ordner zeigen verschiedene Dateien (gemeinsame Liste).</summary>
    public bool FolderDistinct { get; set; } = true;
    /// <summary>Anzeigedauer von Bildern in einem Ordner (Sekunden).</summary>
    public int ImageSeconds { get; set; } = 10;

    // Einzelnes Video: Marker A/B (Sekunden) und ob nur dazwischen in Schleife abgespielt wird
    public double? LoopA { get; set; }
    public double? LoopB { get; set; }
    public bool LoopOn { get; set; }

    /// <summary>Gültiger Abschnitt A–B (sortiert), wenn die Schleife eingeschaltet ist.</summary>
    public bool TryLoopRange(out double a, out double b)
    {
        a = b = 0;
        if (!LoopOn || LoopA is not double x || LoopB is not double y) return false;
        a = Math.Min(x, y); b = Math.Max(x, y);
        return b - a >= 0.2;
    }

    /// <summary>Zeit als "m:ss,f" (ohne Kulturdaten, siehe InvariantGlobalization).</summary>
    public static string TimeLabel(double seconds)
    {
        seconds = Math.Max(0, seconds);
        int m = (int)(seconds / 60);
        double s = seconds - m * 60;
        return m + ":" + s.ToString("00.0", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
    }

    /// <summary>Ordner? (zwischengespeichert, damit Zeichnen/Ziehen nicht ständig das Laufwerk fragt)</summary>
    [JsonIgnore] public bool IsFolder => PathCache.IsFolder(Source);
    [JsonIgnore] public bool IsImage => !IsFolder && Playlist.IsImage(Source);

    public PinItem Clone()
    {
        var c = (PinItem)MemberwiseClone();
        return c;
    }

    /// <summary>Gleicher Inhalt (Datei/Ordner und Wiedergabe) – dann muss der Renderer nichts neu laden.</summary>
    public bool SameContent(PinItem o) =>
        string.Equals(Source, o.Source, StringComparison.OrdinalIgnoreCase) && Shuffle == o.Shuffle
        && FolderDistinct == o.FolderDistinct && ImageSeconds == o.ImageSeconds;

    /// <summary>Schlüssel der gemeinsamen Ordner-Liste (gleicher Ordner + gleiche Reihenfolge).</summary>
    [JsonIgnore] public string FolderKey => Source.TrimEnd('\\', '/').ToLowerInvariant() + (Shuffle ? "|zufall" : "|name");
}
