using System.Text.Json;
using Microsoft.Win32;

namespace WALLPAPERmanager;

public enum ScaleMode { Fill, Fit, Stretch, Tile }
public enum SantaFigures { Mixed, Men, Women }

/// <summary>Einstellungen. Es wird nur diese kleine JSON-Datei gespeichert – keine Videodaten.</summary>
public sealed class Settings
{
    public string? Source { get; set; }              // Datei oder Ordner
    public bool Shuffle { get; set; }
    public bool Mute { get; set; } = true;
    public double Volume { get; set; } = 0.5;
    public bool PauseWhenCovered { get; set; } = true;
    public bool PauseOnBattery { get; set; } = true;
    public bool AllMonitors { get; set; }
    public ScaleMode Scale { get; set; } = ScaleMode.Fill;
    public int TileCount { get; set; }               // 0 = automatisch nach Seitenverhältnis
    public bool TileDifferent { get; set; }          // Ordner: verschiedene Videos nebeneinander
    public bool Paused { get; set; }
    /// <summary>Eigene Anzeige aus, normaler Windows-Hintergrund sichtbar (App läuft weiter).</summary>
    public bool UseWindowsWallpaper { get; set; }

    // ---- Windows-Desktops (Win + Tab) ----
    /// <summary>Je Windows-Desktop merken, was dort läuft. Aus: überall dasselbe.</summary>
    public bool PerDesktop { get; set; } = true;
    /// <summary>Desktop, zu dem der Stand hier gehört (der zuletzt aktive).</summary>
    public Guid? Desktop { get; set; }
    /// <summary>App auf diesem Desktop aus (kein Hintergrund, keine Notizen, keine Figuren).</summary>
    public bool DesktopInactive { get; set; }
    /// <summary>Stand der übrigen Desktops.</summary>
    public Dictionary<Guid, DesktopState> DesktopStates { get; set; } = new();
    /// <summary>Nur zur Übergabe aus dem Einstellungsfenster.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<DesktopChoice> DesktopChoices { get; set; } = new();

    // ---- Pinwand ----
    public WallpaperMode Mode { get; set; } = WallpaperMode.Classic;
    public PinboardLayout Pinboard { get; set; } = new();
    /// <summary>Höchste Bildrate der Pinwand (spart GPU-Last; Videos laufen trotzdem in Echtzeit).</summary>
    public int PinboardFps { get; set; } = 30;
    /// <summary>Rahmen auf dem Desktop per Mittelklick anhalten und per Mausrad spulen.</summary>
    public bool PinboardMouseControl { get; set; } = true;
    /// <summary>Notizen auf dem Desktop anzeigen (Doppelklick auf freie Fläche legt eine an).</summary>
    public bool NotesEnabled { get; set; } = true;

    // ---- Weihnachtsmänner auf dem Desktop ----
    public const int MaxSantas = 6;
    public bool SantaEnabled { get; set; }
    /// <summary>Wie viele zu Fuß unterwegs sind (1 bis <see cref="MaxSantas"/>).</summary>
    public int SantaCount { get; set; } = 3;
    public SantaFigures SantaFigures { get; set; } = SantaFigures.Mixed;
    /// <summary>Namen auf den Mützen der Weihnachtsfrauen, durch Komma getrennt; leer = keine.</summary>
    public string SantaNames { get; set; } = "Ava, Chloe, Mia";
    /// <summary>Zusätzlich fliegt ab und zu ein Schlitten mit Rentieren vorbei.</summary>
    public bool SantaSleigh { get; set; } = true;
    /// <summary>0 = klein, 1 = mittel, 2 = groß.</summary>
    public int SantaSize { get; set; } = 1;

    // ---- Bild oder Ordner im Vollbild ----
    public PinFit SingleFit { get; set; } = PinFit.Fill;
    /// <summary>Anzeigedauer von Bildern in einem Ordner (Sekunden).</summary>
    public int ImageSeconds { get; set; } = 10;

    // ---- Szene (live gerechnet) ----
    public SceneKind Scene { get; set; } = SceneKind.Aurora;
    /// <summary>Tageszeit aller Szenen (auch einer Szene als Pinwand-Hintergrund).</summary>
    public SceneTime SceneTime { get; set; } = SceneTime.Auto;

    // ---- Wallpaper-Sammlung ----
    public List<WallpaperProfile> Profiles { get; set; } = new();
    public Guid? ActiveProfileId { get; set; }

    private static string AppDataDir => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string FilePath => Path.Combine(AppDataDir, "WALLPAPERmanager", "settings.json");
    // Bis 1.0.001 hieß das Programm "VideoWallpaper"
    private static string OldFilePath => Path.Combine(AppDataDir, "VideoWallpaper", "settings.json");

    public static Settings Load()
    {
        try
        {
            if (!File.Exists(FilePath) && File.Exists(OldFilePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.Copy(OldFilePath, FilePath);
            }
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception ex) { Log.Write("Einstellungen nicht lesbar, Standardwerte: " + ex.Message); }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    // ---- Autostart (HKCU\...\Run) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "WALLPAPERmanager";
    private const string OldRunName = "VideoWallpaper";

    /// <summary>
    /// Übernimmt einen Autostart-Eintrag unter dem alten Namen und zieht einen vorhandenen Eintrag auf die
    /// aktuelle Exe nach, falls er auf eine andere zeigt (z. B. einen alten Build-Ordner). Läuft die App selbst
    /// aus einem Build-Ordner (bin\, bin-test\), bleibt der Eintrag unverändert, damit Test-Builds ihn nicht verbiegen.
    /// </summary>
    public static void MigrateAutostart()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k == null) return;
            string self = $"\"{Environment.ProcessPath}\"";
            if (k.GetValue(OldRunName) is string)
            {
                k.DeleteValue(OldRunName, false);
                k.SetValue(RunName, self);
                return;
            }
            if (k.GetValue(RunName) is not string current || IsBuildFolder(Environment.ProcessPath)) return;
            if (!string.Equals(current.Trim().Trim('"'), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
            {
                k.SetValue(RunName, self);
                Log.Write($"Autostart zeigte auf {current}, jetzt {self}");
            }
        }
        catch { }
    }

    private static bool IsBuildFolder(string? exe) =>
        exe != null && (exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)
                        || exe.Contains(@"\bin-test\", StringComparison.OrdinalIgnoreCase)
                        || exe.Contains(@"\obj\", StringComparison.OrdinalIgnoreCase));

    public static bool Autostart
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue(RunName) is string;
        }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue(RunName, false);
        }
    }
}
