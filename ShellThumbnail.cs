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

    private static readonly ConcurrentDictionary<string, Bitmap?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Vorschau für Datei oder Ordner (erstes Video/Bild darin). null, wenn keine verfügbar.</summary>
    public static Bitmap? Get(string path, int size = 320)
    {
        if (Cache.TryGetValue(path, out var cached)) return cached;
        string? file = path;
        if (Directory.Exists(path))
            file = Directory.EnumerateFiles(path)
                .Where(f => Playlist.IsVideo(f) || Playlist.IsImage(f))
                .OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase)
                .FirstOrDefault();
        Bitmap? bmp = file != null ? Load(file, size) : null;
        Cache[path] = bmp;
        return bmp;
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
