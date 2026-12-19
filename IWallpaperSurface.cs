namespace WALLPAPERmanager;

/// <summary>Classic = Video/Ordner (mit Kacheln), Pinboard = Pinwand,
/// Single = Bild oder Ordner (Videos und Bilder) im Vollbild über den Pinwand-Renderer,
/// Scene = live gerechnete Szene (ebenfalls über den Pinwand-Renderer).</summary>
public enum WallpaperMode { Classic, Pinboard, Single, Scene }

/// <summary>Was auf einem Monitor läuft: klassisch (1..n Kacheln) oder eine Pinwand.</summary>
internal interface IWallpaperSurface : IDisposable
{
    Rectangle Bounds { get; }
    /// <summary>Für Tooltip und "Im Explorer zeigen".</summary>
    string? CurrentFile { get; }
    /// <summary>Kann auf einem beliebigen Thread ausgelöst werden.</summary>
    event Action? CurrentChanged;

    bool Start();
    void SetUserPaused(bool paused);
    void SetAutoPaused(bool paused);
    void ApplySettings(Settings s);
    void Next();
    /// <summary>Vor dem Windows-Hintergrundbild bleiben; false, wenn das Fenster nicht mehr existiert.</summary>
    bool KeepInFront();
}
