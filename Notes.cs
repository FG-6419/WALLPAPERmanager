using System.Text.Json;

namespace WALLPAPERmanager;

/// <summary>
/// Kurzfristige Notiz auf dem Desktop (Ersatz für Klebezettel am Bildschirmrand). Unabhängig vom
/// Hintergrund; gespeichert in einer eigenen Datei (notes.json).
/// </summary>
public sealed class StickyNote
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Text { get; set; } = "";
    /// <summary>Verknüpfte Dateien/Ordner (werden per Klick geöffnet).</summary>
    public List<string> Links { get; set; } = new();
    /// <summary>Lage auf dem Bildschirm in Pixeln (virtueller Desktop, ohne Schatten).</summary>
    public int X { get; set; }
    public int Y { get; set; }
    public int W { get; set; }
    public int H { get; set; }
    public int Color { get; set; } = NoteColors.Yellow;
    /// <summary>Schriftgröße des Textes in Pixeln bei 100 % Skalierung.</summary>
    public int FontSize { get; set; } = NoteFont.DefaultSize;
    public string FontName { get; set; } = NoteFont.DefaultName;
    /// <summary>Fett, kursiv, unterstrichen, durchgestrichen – gilt für die ganze Notiz.</summary>
    public FontStyle FontStyle { get; set; } = FontStyle.Regular;
    /// <summary>Schriftfarbe des Textes (ARGB).</summary>
    public int TextColor { get; set; } = NoteFont.DefaultColor;
    /// <summary>
    /// Absatzformat: ein Zeichen je Zeile des Textes – l/c/r = links/zentriert/rechts, groß geschrieben = mit
    /// Aufzählungspunkt. Fehlende Zeichen (auch bei älteren Notizen) bedeuten "l".
    /// </summary>
    public string Format { get; set; } = "";
    public DateTime Created { get; set; } = DateTime.Now;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && Links.Count == 0;

    [System.Text.Json.Serialization.JsonIgnore]
    public Rectangle Bounds
    {
        get => new(X, Y, W, H);
        set { X = value.X; Y = value.Y; W = value.Width; H = value.Height; }
    }
}

public static class NoteColors
{
    public const int Yellow = unchecked((int)0xFFFFF0A0);
    public const int Green = unchecked((int)0xFFCDEFC2);
    public const int Blue = unchecked((int)0xFFC8E2FA);
    public const int Pink = unchecked((int)0xFFF8CCDD);
    public const int Purple = unchecked((int)0xFFE0D3F7);
    public const int Gray = unchecked((int)0xFFE6E6E6);
    public static readonly int[] All = { Yellow, Green, Blue, Pink, Purple, Gray };
    public static readonly string[] Names = { "Gelb", "Grün", "Blau", "Rosa", "Lila", "Grau" };

    /// <summary>Etwas dunklere Kopfleiste zur Notizfarbe.</summary>
    public static Color Header(int argb)
    {
        var c = System.Drawing.Color.FromArgb(argb);
        return System.Drawing.Color.FromArgb(255, (int)(c.R * 0.9), (int)(c.G * 0.9), (int)(c.B * 0.88));
    }
}

/// <summary>Absätze einer Notiz mit Ausrichtung und Aufzählungspunkt.</summary>
public static class NoteFormat
{
    public readonly record struct Para(string Text, HorizontalAlignment Align, bool Bullet);

    public static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    public static Para[] Paragraphs(StickyNote n)
    {
        var lines = Lines(n.Text);
        var p = new Para[lines.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            var (align, bullet) = Decode(n.Format != null && i < n.Format.Length ? n.Format[i] : 'l');
            p[i] = new Para(lines[i], align, bullet);
        }
        return p;
    }

    public static (HorizontalAlignment Align, bool Bullet) Decode(char c) => (char.ToLowerInvariant(c) switch
    {
        'c' => HorizontalAlignment.Center,
        'r' => HorizontalAlignment.Right,
        _ => HorizontalAlignment.Left,
    }, char.IsUpper(c));

    public static char Encode(HorizontalAlignment align, bool bullet)
    {
        char c = align switch { HorizontalAlignment.Center => 'c', HorizontalAlignment.Right => 'r', _ => 'l' };
        return bullet ? char.ToUpperInvariant(c) : c;
    }

    /// <summary>Alle Absätze ändern (Rechtsklick-Menü); null = diese Eigenschaft beibehalten.</summary>
    public static void SetAll(StickyNote n, HorizontalAlignment? align, bool? bullet) =>
        n.Format = string.Concat(Paragraphs(n).Select(p => Encode(align ?? p.Align, bullet ?? p.Bullet)));
}

/// <summary>Schriftarten, -stile, -größen und -farben für Notizen.</summary>
public static class NoteFont
{
    public const string DefaultName = "Segoe UI";
    public const int DefaultSize = 14;
    public const int DefaultColor = unchecked((int)0xFF1E1E1E);
    public const int MinSize = 8, MaxSize = 72;

    public static readonly (string Name, int Size)[] Sizes =
    {
        ("Sehr klein", 10), ("Klein", 12), ("Normal", 14), ("Mittel", 18), ("Groß", 24), ("Sehr groß", 32), ("Riesig", 44),
    };

    public static readonly (string Name, int Argb)[] Colors =
    {
        ("Schwarz", DefaultColor), ("Dunkelgrau", unchecked((int)0xFF555555)), ("Rot", unchecked((int)0xFFC62828)),
        ("Orange", unchecked((int)0xFFE65100)), ("Grün", unchecked((int)0xFF2E7D32)), ("Blau", unchecked((int)0xFF1565C0)),
        ("Lila", unchecked((int)0xFF6A1B9A)), ("Braun", unchecked((int)0xFF6D4C41)), ("Weiß", unchecked((int)0xFFFFFFFF)),
    };

    /// <summary>Schnellauswahl im Menü (nur installierte); alle übrigen über den Schriftdialog.</summary>
    public static readonly string[] Names = new[]
    {
        DefaultName, "Arial", "Calibri", "Verdana", "Georgia", "Times New Roman", "Courier New", "Consolas",
        "Comic Sans MS", "Segoe Print", "Segoe Script", "Ink Free",
    }.Where(n => FontFamily.Families.Any(f => f.Name == n)).ToArray();

    public static readonly (string Name, FontStyle Style, string Keys)[] Styles =
    {
        ("Fett", FontStyle.Bold, "Strg + B"), ("Kursiv", FontStyle.Italic, "Strg + I"),
        ("Unterstrichen", FontStyle.Underline, "Strg + U"), ("Durchgestrichen", FontStyle.Strikeout, ""),
    };

    /// <summary>Schrift der Notiz. Fehlt die Schriftart oder hat sie den Schnitt nicht, wird die nächstbeste genommen.</summary>
    public static Font Create(StickyNote n, float scale)
    {
        FontFamily family;
        try { family = new FontFamily(string.IsNullOrEmpty(n.FontName) ? DefaultName : n.FontName); }
        catch (ArgumentException) { family = new FontFamily(DefaultName); }   // inzwischen deinstalliert
        using (family)
        {
            const FontStyle cut = FontStyle.Bold | FontStyle.Italic;
            var style = new[] { n.FontStyle & cut, FontStyle.Regular, FontStyle.Bold, FontStyle.Italic, cut }
                .FirstOrDefault(family.IsStyleAvailable, FontStyle.Regular);
            return new Font(family, Clamp(n.FontSize) * scale, style | n.FontStyle & ~cut, GraphicsUnit.Pixel);
        }
    }

    public static void Toggle(StickyNote n, FontStyle style) => n.FontStyle ^= style;

    /// <summary>Schrift samt Farbe von einer Notiz auf eine andere übertragen.</summary>
    public static void Copy(StickyNote from, StickyNote to)
    {
        to.FontName = from.FontName; to.FontStyle = from.FontStyle;
        to.FontSize = from.FontSize; to.TextColor = from.TextColor;
    }

    /// <summary>Auswahl aus dem Schriftdialog übernehmen (dort in Punkt, Notizen in Pixeln bei 100 %).</summary>
    public static void Set(StickyNote n, Font f)
    {
        n.FontName = f.FontFamily.Name;
        n.FontStyle = f.Style;
        n.FontSize = Clamp((int)MathF.Round(f.SizeInPoints * 96 / 72));
    }

    /// <summary>Windows-Schriftdialog: alle Schriftarten, Schnitte und beliebige Größe. true = geändert.</summary>
    public static bool Pick(StickyNote n, IWin32Window? owner)
    {
        using var small = Create(n, 1);
        using var current = new Font(small.FontFamily, small.Size * 72 / 96, small.Style, GraphicsUnit.Point);
        using var d = new FontDialog { Font = current, ShowEffects = true, FontMustExist = true, AllowVerticalFonts = false, AllowScriptChange = false,
                                       MinSize = MinSize * 72 / 96, MaxSize = MaxSize * 72 / 96 };
        if (d.ShowDialog(owner) != DialogResult.OK) return false;
        Set(n, d.Font);
        return true;
    }

    /// <summary>Nächste Stufe größer/kleiner (dir = +1/-1); zwischen den Stufen geht es zur nächsten.</summary>
    public static int Step(int size, int dir)
    {
        var all = Sizes.Select(s => s.Size).Append(MaxSize).Prepend(MinSize).Distinct().OrderBy(s => s).ToArray();
        return dir > 0 ? all.FirstOrDefault(s => s > size, MaxSize) : all.LastOrDefault(s => s < size, MinSize);
    }

    public static int Clamp(int size) => Math.Clamp(size, MinSize, MaxSize);
}

/// <summary>Lädt und speichert die Notizen in %APPDATA%\WALLPAPERmanager\notes.json.</summary>
public static class NoteStore
{
    public static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WALLPAPERmanager", "notes.json");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static List<StickyNote> Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<List<StickyNote>>(File.ReadAllText(FilePath), Options) ?? new();
        }
        catch (Exception ex) { Log.Write("Notizen nicht lesbar: " + ex.Message); }
        return new();
    }

    public static void Save(List<StickyNote> notes)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // erst in eine Hilfsdatei, dann ersetzen: bei einem Absturz bleibt die alte Datei heil
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(notes, Options));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("Notizen nicht gespeichert: " + ex.Message); }
    }
}
