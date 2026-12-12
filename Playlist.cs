namespace WALLPAPERmanager;

/// <summary>
/// Liste der abzuspielenden Dateien. Es werden nur Pfade gehalten; die Videos werden
/// direkt vom Originalort gelesen (kein Kopieren, kein Cache).
/// </summary>
public sealed class Playlist
{
    public static readonly string[] Extensions = { ".mp4", ".m4v", ".mov", ".wmv", ".mkv", ".avi" };
    public static readonly string[] ImageExtensions = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".jxr" };

    private readonly string _source;
    private readonly bool _shuffle;
    private readonly bool _includeImages;
    private List<string> _items = new();
    private int _index = -1;

    /// <param name="includeImages">Bilder mit aufnehmen (Pinwand-Ordner).</param>
    public Playlist(string source, bool shuffle, bool includeImages = false)
    {
        _source = source;
        _shuffle = shuffle;
        _includeImages = includeImages;
    }

    public int Count => _items.Count;
    public string? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;

    public static bool IsVideo(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static bool IsImage(string path) =>
        ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    private bool Accept(string path) => IsVideo(path) || (_includeImages && IsImage(path));

    private void Rebuild()
    {
        var current = Current;
        List<string> list;
        if (File.Exists(_source))
            list = new List<string> { _source };
        else if (Directory.Exists(_source))
            list = Directory.EnumerateFiles(_source)
                .Where(Accept)
                .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        else
            list = new List<string>();

        if (_shuffle && list.Count > 1)
        {
            var rnd = new Random();
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = rnd.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
            // nicht zweimal dasselbe Video direkt hintereinander
            if (current != null && list[0] == current)
                (list[0], list[^1]) = (list[^1], list[0]);
        }
        _items = list;
        _index = -1;
    }

    /// <summary>Liefert das nächste Video; der Ordner wird bei jedem Durchlauf neu eingelesen.</summary>
    public string? Next()
    {
        if (_index + 1 >= _items.Count)
            Rebuild();
        if (_items.Count == 0) return null;
        _index++;
        return _items[_index];
    }
}
