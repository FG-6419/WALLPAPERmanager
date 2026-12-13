using System.Text.Json.Serialization;

namespace WALLPAPERmanager;

public enum ProfileKind { Pinboard, Image, Video, Folder, Scene }

/// <summary>
/// Eine gespeicherte Wallpaper-Konfiguration (Pinwand, Bild, Video oder Ordner) mit optionalem Namen.
/// Das Vorschaubild liegt als kleine PNG-Datei unter %APPDATA%\WALLPAPERmanager\previews.
/// </summary>
public sealed class WallpaperProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? Name { get; set; }
    public ProfileKind Kind { get; set; } = ProfileKind.Video;

    /// <summary>Bild, Video oder Ordner (nicht bei Pinwand).</summary>
    public string? Source { get; set; }

    // Video: Skalierung wie gehabt (Füllen, Einpassen, Strecken, Kacheln)
    public ScaleMode Scale { get; set; } = ScaleMode.Fill;
    public int TileCount { get; set; }
    // Ordner
    public bool FolderTiles { get; set; }            // true = Kacheln (nur Videos), false = Vollbild (Videos und Bilder)
    public bool TileDifferent { get; set; } = true;
    public bool Shuffle { get; set; }
    public int ImageSeconds { get; set; } = 10;
    // Bild bzw. Ordner im Vollbild
    public PinFit Fit { get; set; } = PinFit.Fill;
    // Pinwand
    public PinboardLayout Pinboard { get; set; } = new();
    // Szene
    public SceneKind Scene { get; set; } = SceneKind.Aurora;
    public SceneTime SceneTime { get; set; } = SceneTime.Auto;

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(Name)) return Name.Trim();
            string src = string.IsNullOrEmpty(Source) ? "" : Path.GetFileName(Source.TrimEnd('\\', '/'));
            return Kind switch
            {
                ProfileKind.Pinboard => $"Pinwand ({Pinboard.Items.Count} Element{(Pinboard.Items.Count == 1 ? "" : "e")})",
                ProfileKind.Scene => Scenes.Name(Scene),
                _ when src.Length > 0 => src,
                _ => KindLabel(Kind),
            };
        }
    }

    public static string KindLabel(ProfileKind k) => k switch
    {
        ProfileKind.Pinboard => "Pinwand",
        ProfileKind.Image => "Bild",
        ProfileKind.Video => "Video",
        ProfileKind.Folder => "Ordner",
        ProfileKind.Scene => "Szene",
        _ => k.ToString(),
    };

    public WallpaperProfile Clone()
    {
        var c = (WallpaperProfile)MemberwiseClone();
        c.Pinboard = Pinboard.Clone();
        return c;
    }

    // ---- Vorschaubild ----
    public static string PreviewDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WALLPAPERmanager", "previews");
    [JsonIgnore] public string PreviewPath => Path.Combine(PreviewDir, Id + ".png");

    // ---- Anwenden / aus dem aktuellen Stand erzeugen ----

    /// <summary>Überträgt die Konfiguration auf die laufenden Einstellungen.</summary>
    public void ApplyTo(Settings s)
    {
        switch (Kind)
        {
            case ProfileKind.Pinboard:
                s.Mode = WallpaperMode.Pinboard;
                s.Pinboard = Pinboard.Clone();
                break;
            case ProfileKind.Image:
                s.Mode = WallpaperMode.Single;
                s.Source = Source;
                s.SingleFit = Fit;
                break;
            case ProfileKind.Video:
                s.Mode = WallpaperMode.Classic;
                s.Source = Source;
                s.Scale = Scale;
                s.TileCount = TileCount;
                s.TileDifferent = false;
                break;
            case ProfileKind.Folder when FolderTiles:
                s.Mode = WallpaperMode.Classic;
                s.Source = Source;
                s.Scale = ScaleMode.Tile;
                s.TileCount = TileCount;
                s.TileDifferent = TileDifferent;
                s.Shuffle = Shuffle;
                break;
            case ProfileKind.Folder:
                s.Mode = WallpaperMode.Single;
                s.Source = Source;
                s.SingleFit = Fit;
                s.Shuffle = Shuffle;
                s.ImageSeconds = ImageSeconds;
                break;
            case ProfileKind.Scene:
                s.Mode = WallpaperMode.Scene;
                s.Scene = Scene;
                s.SceneTime = SceneTime;
                break;
        }
    }

    /// <summary>Konfiguration aus dem aktuell laufenden Hintergrund (null, wenn nichts eingestellt ist).</summary>
    public static WallpaperProfile? FromCurrent(Settings s)
    {
        var p = new WallpaperProfile();
        if (!p.UpdateFrom(s, allowKindChange: true)) return null;
        return p;
    }

    /// <summary>
    /// Übernimmt den aktuellen Stand. Ohne allowKindChange nur, wenn die Art gleich bleibt
    /// (sonst würde z. B. aus einer Pinwand-Konfiguration plötzlich ein Video).
    /// </summary>
    public bool UpdateFrom(Settings s, bool allowKindChange)
    {
        ProfileKind kind;
        switch (s.Mode)
        {
            case WallpaperMode.Pinboard:
                if (!s.Pinboard.HasContent) return false;
                kind = ProfileKind.Pinboard;
                break;
            case WallpaperMode.Scene:
                if (s.Scene == SceneKind.None) return false;
                kind = ProfileKind.Scene;
                break;
            case WallpaperMode.Single:
                if (string.IsNullOrEmpty(s.Source)) return false;
                kind = Playlist.IsImage(s.Source) ? ProfileKind.Image : ProfileKind.Folder;
                break;
            default:
                if (string.IsNullOrEmpty(s.Source)) return false;
                kind = Playlist.IsVideo(s.Source) ? ProfileKind.Video : ProfileKind.Folder;
                break;
        }
        if (!allowKindChange && kind != Kind) return false;
        Kind = kind;
        switch (kind)
        {
            case ProfileKind.Pinboard:
                Pinboard = s.Pinboard.Clone();
                break;
            case ProfileKind.Image:
                Source = s.Source; Fit = s.SingleFit;
                break;
            case ProfileKind.Video:
                Source = s.Source; Scale = s.Scale; TileCount = s.TileCount;
                break;
            case ProfileKind.Folder:
                Source = s.Source; Shuffle = s.Shuffle;
                if (s.Mode == WallpaperMode.Classic)
                {
                    FolderTiles = s.Scale == ScaleMode.Tile;
                    TileCount = s.TileCount; TileDifferent = s.TileDifferent;
                    Fit = s.Scale == ScaleMode.Fit ? PinFit.Fit : PinFit.Fill;
                }
                else { FolderTiles = false; Fit = s.SingleFit; ImageSeconds = s.ImageSeconds; }
                break;
            case ProfileKind.Scene:
                Scene = s.Scene; SceneTime = s.SceneTime;
                break;
        }
        return true;
    }

    /// <summary>Layout für eine Szene im Vollbild: nur der Szenen-Hintergrund.</summary>
    public static PinboardLayout SceneLayout(Settings s) => new()
    {
        BackgroundColor = unchecked((int)0xFF000000),
        BackgroundScene = s.Scene,
    };

    /// <summary>Pinwand-Layout für "Bild/Ordner im Vollbild": ein einziges Element über den ganzen Bildschirm.</summary>
    public static PinboardLayout SingleLayout(Settings s) => new()
    {
        BackgroundColor = unchecked((int)0xFF000000),
        Items =
        {
            new PinItem
            {
                // feste Id, damit der Renderer bei Änderungen der Optionen nicht alles neu lädt
                Id = new Guid("5e1f5e1f-0000-4000-8000-000000000001"),
                Source = s.Source ?? "",
                X = 0.5, Y = 0.5, W = 1, H = 1, Rotation = 0,
                FrameStyle = PinFrameStyle.None, Shadow = false,
                Fit = s.SingleFit, Shuffle = s.Shuffle, ImageSeconds = Math.Max(1, s.ImageSeconds),
                Sound = true, FolderDistinct = false,
            },
        },
    };
}
