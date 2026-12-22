using System.Text.Json;
using Microsoft.Win32;

namespace WALLPAPERmanager;

public enum ScaleMode { Fill, Fit, Stretch, Tile }
public enum SantaFigures { Mixed, Men, Women, Witches, WomenAndWitches }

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
    public const int MaxSantas = 20;
    public const int MaxSantaPercent = 300;
    public static int SantaPercent(int value) => value switch
    {
        0 or 65 => 65, 1 => 100, 2 => 140, 3 => 200,
        _ => Math.Clamp(value / 10, 1, MaxSantaPercent / 10) * 10
    };
    public bool SantaEnabled { get; set; }
    /// <summary>Wie viele zu Fuß unterwegs sind (1 bis <see cref="MaxSantas"/>).</summary>
    public int SantaCount { get; set; } = 3;
    public SantaFigures SantaFigures { get; set; } = SantaFigures.Mixed;
    /// <summary>Namen auf den Mützen der Weihnachtsfrauen, durch Komma getrennt; leer = keine.</summary>
    public string SantaNames { get; set; } = "Ava, Chloe, Mia";
    /// <summary>Zusätzlich fliegt ab und zu ein Schlitten mit Rentieren vorbei.</summary>
    public bool SantaSleigh { get; set; } = true;
    public SpecialScenes Specials { get; set; } = new();
    public bool FlyingPirate { get; set; }
    public bool FlyingWitch { get; set; }
    /// <summary>Prozentwert. Alte Profile verwenden die Indizes 0 bis 3.</summary>
    public int SantaSize { get; set; } = 100;
    public Dictionary<string, SavedWorld> Worlds { get; set; } = new();
    public Wardrobe Costumes { get; set; } = new();

    // ---- Bild oder Ordner im Vollbild ----
    public PinFit SingleFit { get; set; } = PinFit.Fill;
    /// <summary>Anzeigedauer von Bildern in einem Ordner (Sekunden).</summary>
    public int ImageSeconds { get; set; } = 10;

    // ---- Szene (live gerechnet) ----
    public SceneKind Scene { get; set; } = SceneKind.Ocean;
    public Dictionary<SceneKind, SceneAnimation> SceneAnimations { get; set; } = new();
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
            // erst in eine Hilfsdatei, dann ersetzen: bei einem Absturz bleibt die alte Datei heil
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) { Log.Write("Einstellungen nicht gespeichert: " + ex.Message); }
    }

    public Settings Copy() => JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(this)) ?? new Settings();

    /// <summary>Was je Windows-Desktop gilt bzw. überall – soweit es das Einstellungsfenster ändern kann.</summary>
    public static readonly string[] DesktopFields =
    {
        nameof(Mode), nameof(Source), nameof(Shuffle), nameof(Scale), nameof(TileCount), nameof(TileDifferent), nameof(Scene), nameof(SceneTime),
        nameof(SantaEnabled), nameof(SantaCount), nameof(SantaFigures), nameof(SantaNames), nameof(SantaSleigh), nameof(FlyingWitch), nameof(FlyingPirate), nameof(Specials), nameof(SantaSize),
    };
    public static readonly string[] CommonFields =
    {
        nameof(Worlds), nameof(SceneAnimations), nameof(Costumes), nameof(AllMonitors), nameof(PinboardFps), nameof(PinboardMouseControl), nameof(Mute), nameof(Volume), nameof(PauseWhenCovered), nameof(PauseOnBattery),
    };

    /// <summary>
    /// Nur die Felder übernehmen, die sich gegenüber <paramref name="before"/> geändert haben. Was inzwischen an anderer
    /// Stelle (Tray-Menü, Sammlung) umgestellt wurde, bleibt dadurch erhalten.
    /// </summary>
    public void TakeChanges(Settings before, Settings after, string[] fields)
    {
        foreach (var name in fields)
        {
            var prop = typeof(Settings).GetProperty(name)!;
            object? v = prop.GetValue(after);
            if (!Equals(v, prop.GetValue(before))) prop.SetValue(this, v);
        }
    }

    // ---- Autostart (HKCU\...\Run) ----
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "WALLPAPERmanager";
    private const string OldRunName = "VideoWallpaper";

    // Auch beim Start aus bin/… gehört nur die veröffentlichte EXE in den Autostart.
    private static string? AutostartPath()
    {
        string? exe = Environment.ProcessPath;
        if (exe == null) return null;
        for (var dir = Directory.GetParent(exe); dir?.Parent != null; dir = dir.Parent)
        {
            if (!new[] { "bin", "bin-test", "obj" }.Contains(dir.Name, StringComparer.OrdinalIgnoreCase)) continue;
            if (!File.Exists(Path.Combine(dir.Parent.FullName, "WALLPAPERmanager.csproj"))) continue;
            string release = Path.Combine(dir.Parent.FullName, "publish", "WALLPAPERmanager.exe");
            return File.Exists(release) ? release : null;
        }
        return exe;
    }

    public static void MigrateAutostart()
    {
        try
        {
            var path = AutostartPath();
            if (path == null) return;
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (k == null) return;
            bool legacy = k.GetValue(OldRunName) is string;
            var current = k.GetValue(RunName) as string;
            if (!legacy && current == null) return;
            string command = $"\"{path}\"";
            if (!string.Equals(current, command, StringComparison.OrdinalIgnoreCase))
            {
                k.SetValue(RunName, command);
                Log.Write($"Autostart aktualisiert: {command}");
            }
            if (legacy) k.DeleteValue(OldRunName, false);
        }
        catch (Exception ex) { Log.Write("Autostart konnte nicht aktualisiert werden: " + ex.Message); }
    }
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
            if (value)
            {
                var path = AutostartPath() ?? throw new InvalidOperationException("Bitte zuerst einen Release-Build erstellen.");
                k.SetValue(RunName, $"\"{path}\"");
            }
            else k.DeleteValue(RunName, false);
        }
    }
}
