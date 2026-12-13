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
