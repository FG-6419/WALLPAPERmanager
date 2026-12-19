namespace WALLPAPERmanager;

/// <summary>
/// Alle Kacheln eines Monitors. Ohne Kachel-Modus ist es genau eine Kachel.
/// Kacheln zeigen entweder alle dasselbe Video oder (bei einem Ordner) verschiedene,
/// im Ordner aufeinanderfolgende Videos.
/// </summary>
internal sealed class TileGroup : IWallpaperSurface
{
    private const int MaxTiles = 8;

    private readonly Rectangle _area;
    private readonly Settings _s;
    private readonly Playlist _playlist;
    private readonly List<VideoTile> _tiles = new();
    private bool _userPaused, _autoPaused, _autoCountDecided;

    public event Action? CurrentChanged;
    public Rectangle Bounds => _area;
    public string? CurrentFile => _tiles.Count > 0 ? _tiles[0].CurrentFile : null;
    public int TileCount => _tiles.Count;

    private bool TileMode => _s.Scale == ScaleMode.Tile;
    private bool AutoCount => TileMode && _s.TileCount <= 0;
    /// <summary>Verschiedene Videos nebeneinander (nur sinnvoll bei einem Ordner).</summary>
    private bool Different => TileMode && _s.TileDifferent && Directory.Exists(_s.Source);

    public TileGroup(Rectangle area, Settings settings)
    {
        _area = area;
        _s = settings;
        _userPaused = settings.Paused;
        _playlist = new Playlist(settings.Source ?? "", settings.Shuffle);
    }

    public bool Start()
    {
        int n = TileMode && _s.TileCount > 0 ? Math.Min(_s.TileCount, MaxTiles) : 1;
        SetTileCount(n);
        if (_tiles.Count == 0) return false;
        LoadAll();
        return true;
    }

    // ------------------------------------------------------------ Steuerung

    public void Next() => LoadAll();

    public bool KeepInFront()
    {
        bool ok = true;
        foreach (var t in _tiles) ok &= DesktopHost.KeepInFront(t.Handle);
        return ok;
    }

    public void SetUserPaused(bool paused) { _userPaused = paused; ApplyPause(); }

    public void SetAutoPaused(bool paused)
    {
        if (_autoPaused == paused) return;
        _autoPaused = paused;
        ApplyPause();
    }

    /// <summary>Ton und Skalierung übernehmen (Kachel-Einstellungen erfordern einen Neuaufbau).</summary>
    public void ApplySettings(Settings s)
    {
        for (int i = 0; i < _tiles.Count; i++)
        {
            ApplyAudio(_tiles[i], i);
            _tiles[i].SetScale(_s.Scale);
        }
    }

    private void ApplyPause()
    {
        foreach (var t in _tiles) t.SetPaused(_userPaused || _autoPaused);
    }

    // Nur die erste Kachel spielt Ton ab, sonst gäbe es ein Durcheinander.
    private void ApplyAudio(VideoTile t, int index) => t.SetAudio(_s.Mute || index > 0, _s.Volume);

    // ------------------------------------------------------------ Layout

    /// <summary>Stellt die Anzahl der Kacheln ein und gibt die neu angelegten zurück (noch ohne Video).</summary>
    private List<VideoTile> SetTileCount(int n)
    {
        n = Math.Clamp(n, 1, MaxTiles);
        var rects = Split(n);

        while (_tiles.Count > n)
        {
            _tiles[^1].Dispose();
            _tiles.RemoveAt(_tiles.Count - 1);
        }
        for (int i = 0; i < _tiles.Count; i++)
            _tiles[i].SetBounds(rects[i]);

        var added = new List<VideoTile>();
        for (int i = _tiles.Count; i < n; i++)
        {
            var t = new VideoTile(rects[i], _s.Scale);
            try
            {
                if (!t.Start()) { t.Dispose(); break; }
            }
            catch (Exception ex)
            {
                Log.Write("Kachel konnte nicht erstellt werden: " + ex);
                t.Dispose();
                break;
            }
            t.Ready += OnReady;
            t.Ended += OnEnded;
            t.Failed += OnFailed;
            t.SetPaused(_userPaused || _autoPaused);
            ApplyAudio(t, i);
            _tiles.Add(t);
            added.Add(t);
        }
        return added;
    }

    /// <summary>Teilt den Monitor entlang der längeren Seite in n gleich große Kacheln.</summary>
    private Rectangle[] Split(int n)
    {
        var r = new Rectangle[n];
        bool horizontal = _area.Width >= _area.Height;
        for (int i = 0; i < n; i++)
        {
            if (horizontal)
            {
                int x0 = _area.X + _area.Width * i / n, x1 = _area.X + _area.Width * (i + 1) / n;
                r[i] = new Rectangle(x0, _area.Y, x1 - x0, _area.Height);
            }
            else
            {
                int y0 = _area.Y + _area.Height * i / n, y1 = _area.Y + _area.Height * (i + 1) / n;
                r[i] = new Rectangle(_area.X, y0, _area.Width, y1 - y0);
            }
        }
        return r;
    }

    /// <summary>Wie viele Kacheln passen, damit jede ungefähr das Seitenverhältnis des Videos hat
    /// (z. B. 3 Hochkant-Videos auf einem 16:9-Monitor).</summary>
    private int ComputeAutoCount(Size video)
    {
        if (video.Width <= 0 || video.Height <= 0) return 1;
        double va = (double)video.Width / video.Height;
        double sa = (double)_area.Width / _area.Height;
        double n = sa >= 1 ? sa / va : va / sa;
        return Math.Clamp((int)Math.Round(n), 1, MaxTiles);
    }

    // ------------------------------------------------------------ Laden

    private void LoadAll()
    {
        if (Different)
            foreach (var t in _tiles) LoadDistinct(t);
        else
            LoadSame(_playlist.Next());
    }

    /// <summary>Alle Kacheln zeigen dieselbe Datei.</summary>
    private void LoadSame(string? path)
    {
        if (_tiles.Count == 0) return;
        int attempts = Math.Max(_playlist.Count, 1) + 1;
        for (int i = 0; i < attempts && path != null; i++)
        {
            if (_tiles[0].Load(path))
            {
                for (int k = 1; k < _tiles.Count; k++) _tiles[k].Load(path);
                CurrentChanged?.Invoke();
                return;
            }
            path = _playlist.Next();
        }
        foreach (var t in _tiles) t.Clear();
        CurrentChanged?.Invoke();
    }

    /// <summary>Lädt in eine Kachel das nächste Video aus der Liste, das gerade nicht in einer anderen Kachel läuft.</summary>
    private void LoadDistinct(VideoTile tile)
    {
        int attempts = Math.Max(_playlist.Count, 1) + 1;
        for (int i = 0; i < attempts; i++)
        {
            string? path = NextDistinct(tile);
            if (path == null) break;
            if (tile.Load(path))
            {
                if (tile == _tiles[0]) CurrentChanged?.Invoke();
                return;
            }
        }
        tile.Clear();
    }

    private string? NextDistinct(VideoTile tile)
    {
        string? first = _playlist.Next();
        if (first == null) return null;
        string? p = first;
        for (int i = 0; i < _playlist.Count; i++)
        {
            if (!_tiles.Any(t => t != tile && string.Equals(t.CurrentFile, p, StringComparison.OrdinalIgnoreCase)))
                return p;
            p = _playlist.Next();
            if (p == null) break;
        }
        return first;   // weniger Videos als Kacheln: Wiederholung unvermeidlich
    }

    // ------------------------------------------------------------ Ereignisse der Kacheln

    private void OnReady(VideoTile tile)
    {
        if (tile != _tiles.FirstOrDefault()) return;
        CurrentChanged?.Invoke();

        // Automatische Anzahl nach dem Seitenverhältnis. Bei gleichem Video für jedes neue Video,
        // bei verschiedenen Videos einmalig anhand des ersten.
        if (!AutoCount || (Different && _autoCountDecided)) return;
        _autoCountDecided = true;

        int n = ComputeAutoCount(tile.VideoSize);
        if (n == _tiles.Count) return;
        foreach (var t in SetTileCount(n))
        {
            if (Different) LoadDistinct(t);
            else if (tile.CurrentFile != null) t.Load(tile.CurrentFile);
        }
    }

    private void OnEnded(VideoTile tile)
    {
        if (Different)
        {
            if (_playlist.Count <= 1) tile.Restart();
            else LoadDistinct(tile);
            return;
        }

        if (_playlist.Count <= 1) tile.Restart();
        else if (tile == _tiles[0]) LoadSame(_playlist.Next());
        // weitere Kacheln warten auf die erste, die alle gemeinsam umschaltet
    }

    private void OnFailed(VideoTile tile)
    {
        if (tile.FailCount > Math.Max(_playlist.Count, 1)) { tile.Clear(); return; }
        if (Different) LoadDistinct(tile);
        else if (tile == _tiles[0]) LoadSame(_playlist.Next());
        else tile.Clear();
    }

    public void Dispose()
    {
        foreach (var t in _tiles) t.Dispose();
        _tiles.Clear();
    }
}
