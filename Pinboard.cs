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
    public List<PinItem> Items { get; set; } = new();   // Reihenfolge = Ebenen (letztes oben)

    public PinboardLayout Clone() => new()
    {
        BackgroundColor = BackgroundColor,
        BackgroundImage = BackgroundImage,
        Items = Items.Select(i => i.Clone()).ToList(),
    };
}

public enum PinFit { Fill, Fit }

/// <summary>Wiedergabe eines einzelnen Rahmens, gesteuert auf dem Desktop (nicht gespeichert).</summary>
public enum FrameMode { Normal, Paused, Forward, Backward }

public readonly record struct FrameControl(FrameMode Mode, double Speed)
{
    public static readonly FrameControl Normal = new(FrameMode.Normal, 1);
    public static readonly double[] Speeds = { 0.25, 0.5, 0.75, 1, 1.5, 2, 4 };

    // Die App läuft mit InvariantGlobalization (spart Speicher) – deutsche Kultur gibt es dort nicht,
    // daher das Komma selbst setzen.
    public static string SpeedLabel(double s) =>
        s.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',') + "×";

    /// <summary>
    /// Durchgehende Tempo-Skala mit Richtung: ◀ 4× … ◀ 0,25× | ▶ 0,25× … ▶ 4× (negativ = rückwärts).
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
}

public enum PinFrameStyle { None, Thin, Classic, Polaroid, Rounded, Tape, Pin }

public static class PinColors
{
    public const int Paper = unchecked((int)0xFFF7F7F2);
    public const int PinRed = unchecked((int)0xFFD32F2F);
    public const int Tape = unchecked((int)0xFFF3E3B5);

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
        ("Schwarz", unchecked((int)0xFF222222)), ("Weiß", unchecked((int)0xFFFFFFFF)), ("Silber", unchecked((int)0xFFB8BEC4)),
    };
}

/// <summary>Maße der Rahmenstile – gemeinsam für Desktop-Renderer und Editor, damit beide gleich aussehen.</summary>
public static class PinFrame
{
    public static string Label(PinFrameStyle s) => s switch
    {
        PinFrameStyle.None => "Ohne Rahmen",
        PinFrameStyle.Thin => "Schmal",
        PinFrameStyle.Classic => "Klassisch",
        PinFrameStyle.Polaroid => "Polaroid (unten breiter)",
        PinFrameStyle.Rounded => "Abgerundet",
        PinFrameStyle.Tape => "Mit Klebeband",
        PinFrameStyle.Pin => "Mit Pinnnadel",
        _ => s.ToString(),
    };

    /// <summary>Rahmenbreiten links, oben, rechts, unten in Pixeln.</summary>
    public static (float L, float T, float R, float B) Insets(PinFrameStyle s, float w, float h)
    {
        float m = Math.Min(w, h);
        float b = s switch
        {
            PinFrameStyle.None => 0,
            PinFrameStyle.Thin => Math.Max(2f, m * 0.012f),
            PinFrameStyle.Polaroid => Math.Max(5f, m * 0.045f),
            _ => Math.Max(4f, m * 0.035f),
        };
        float bottom = s == PinFrameStyle.Polaroid ? Math.Max(14f, m * 0.16f) : b;
        return (b, b, b, bottom);
    }

    /// <summary>Eckenradius des äußeren Rahmens (0 = eckig).</summary>
    public static float Radius(PinFrameStyle s, float w, float h) =>
        s == PinFrameStyle.Rounded ? Math.Min(w, h) * 0.07f : 0;

    /// <summary>Eckenradius des Inhalts innerhalb des Rahmens.</summary>
    public static float InnerRadius(PinFrameStyle s, float w, float h)
    {
        if (s != PinFrameStyle.Rounded) return 0;
        var i = Insets(s, w, h);
        return Math.Max(0, Radius(s, w, h) - i.L * 0.8f);
    }

    /// <summary>Klebestreifen oben links und oben rechts: Mitte, Größe, Winkel (Element-Koordinaten, Mitte = 0/0).</summary>
    public static (float Cx, float Cy, float W, float H, float Angle)[] TapeStrips(float w, float h)
    {
        float tw = Math.Clamp(Math.Min(w, h) * 0.32f, 30, 260), th = tw * 0.30f;
        return new[]
        {
            (-w / 2 + tw * 0.28f, -h / 2 + th * 0.15f, tw, th, -38f),
            (w / 2 - tw * 0.28f, -h / 2 + th * 0.15f, tw, th, 38f),
        };
    }

    /// <summary>Pinnnadel oben in der Mitte: Mitte und Radius des Kopfes.</summary>
    public static (float Cx, float Cy, float R) PinHead(float w, float h)
    {
        float r = Math.Clamp(Math.Min(w, h) * 0.06f, 7, 48);
        var i = Insets(PinFrameStyle.Pin, w, h);
        return (0, -h / 2 + Math.Max(i.T, r * 1.2f), r);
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
    public PinFrameStyle FrameStyle { get; set; } = PinFrameStyle.Classic;
    /// <summary>Farbe des Rahmens (ARGB).</summary>
    public int FrameColor { get; set; } = PinColors.Paper;
    /// <summary>Farbe von Klebeband bzw. Pinnnadel (ARGB).</summary>
    public int AccentColor { get; set; } = PinColors.PinRed;

    /// <summary>Nur zum Lesen älterer Einstellungen (bis 1.0.002: "Frame": true/false).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Frame
    {
        get => null;
        set { if (value == false) FrameStyle = PinFrameStyle.None; }
    }

    public bool Shadow { get; set; } = true;
    public bool Sound { get; set; }
    public PinFit Fit { get; set; } = PinFit.Fill;
    /// <summary>Ordner: zufällige Reihenfolge statt nach Name.</summary>
    public bool Shuffle { get; set; }
    /// <summary>Ordner: Elemente mit demselben Ordner zeigen verschiedene Dateien (gemeinsame Liste).</summary>
    public bool FolderDistinct { get; set; } = true;
    /// <summary>Anzeigedauer von Bildern in einem Ordner (Sekunden).</summary>
    public int ImageSeconds { get; set; } = 10;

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
