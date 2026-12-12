using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>Vorschaubilder über die Windows-Shell (wie im Explorer, inkl. Drehung von Handyvideos/-fotos).</summary>
internal static class ShellThumbnail
{
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    private const int SIIGBF_RESIZETOFIT = 0x00, SIIGBF_BIGGERSIZEOK = 0x01;

    // Erfolgreiche Vorschauen bleiben gespeichert; fehlgeschlagene (z. B. Laufwerk gerade nicht erreichbar)
    // nur kurz, damit sie später von selbst neu versucht werden.
    private static readonly TimeSpan RetryMissing = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan FolderLifetime = TimeSpan.FromSeconds(30);

    private static readonly ConcurrentDictionary<string, (Bitmap? Image, DateTime Loaded)> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, (string[] Files, DateTime Loaded)> FolderCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Videos und Bilder eines Ordners nach Name (kurz zwischengespeichert).</summary>
    public static string[] FolderFiles(string folder)
    {
        if (FolderCache.TryGetValue(folder, out var e) && DateTime.UtcNow - e.Loaded < FolderLifetime) return e.Files;
        string[] files;
        try
        {
            files = Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder).Where(x => Playlist.IsVideo(x) || Playlist.IsImage(x))
                    .OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToArray()
                : Array.Empty<string>();
        }
        catch { files = Array.Empty<string>(); }
        FolderCache[folder] = (files, DateTime.UtcNow);
        return files;
    }

    /// <summary>Vorschau für Datei oder Ordner (erstes Video/Bild darin). null, wenn keine verfügbar.</summary>
    public static Bitmap? Get(string path, int size = 320)
    {
        if (Cache.TryGetValue(path, out var c) && (c.Image != null || DateTime.UtcNow - c.Loaded < RetryMissing)) return c.Image;
        string? file = path;
        if (PathCache.IsFolder(path))
            file = FolderFiles(path).FirstOrDefault();
        Bitmap? bmp = file != null ? Load(file, size) : null;
        Cache[path] = (bmp, DateTime.UtcNow);
        return bmp;
    }

    /// <summary>Vorschau und Ordnerinhalt neu laden lassen ("Vorschau aktualisieren").</summary>
    public static void Invalidate(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        Cache.TryRemove(path, out _);
        FolderCache.TryRemove(path, out _);
        PathCache.Invalidate(path);
        foreach (var f in FolderFiles(path)) Cache.TryRemove(f, out _);
    }

    private static Bitmap? Load(string file, int size)
    {
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(file, IntPtr.Zero, ref iid, out var factory);
            try
            {
                if (factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF_RESIZETOFIT | SIIGBF_BIGGERSIZEOK, out var hbmp) != 0)
                    return null;
                try { return Image.FromHbitmap(hbmp); }
                finally { DeleteObject(hbmp); }
            }
            finally { Marshal.ReleaseComObject(factory); }
        }
        catch { return null; }
    }
}
