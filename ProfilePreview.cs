using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Erzeugt die Vorschaubilder der Wallpaper-Sammlung (16:9-PNG, ca. 480×270).
/// Pinwand: gezeichnet wie im Editor. Bild/Video/Ordner: Explorer-Vorschau, bei Kacheln mehrere nebeneinander.
/// </summary>
internal static class ProfilePreview
{
    public static readonly Size Size = new(480, 270);

    /// <summary>Vorschau erzeugen und speichern; gibt das Bild zurück (Aufrufer gibt es frei).</summary>
    public static Bitmap Create(WallpaperProfile p)
    {
        var bmp = RenderOnly(p);
        try
        {
            Directory.CreateDirectory(WallpaperProfile.PreviewDir);
            bmp.Save(p.PreviewPath, System.Drawing.Imaging.ImageFormat.Png);
        }
        catch (Exception ex) { Log.Write("Vorschau nicht gespeichert: " + ex.Message); }
        return bmp;
    }

    /// <summary>Vorschau nur zeichnen (nicht speichern).</summary>
    public static Bitmap RenderOnly(WallpaperProfile p)
    {
        var screen = Screen.PrimaryScreen?.Bounds.Size ?? new Size(1920, 1080);
        if (p.Kind == ProfileKind.Scene)
            return SceneRenderer.RenderPreview(p.Scene, p.SceneTime, Size, 40) ?? new Bitmap(Size.Width, Size.Height);
        return p.Kind == ProfileKind.Pinboard
            ? PinboardCanvas.RenderPreview(p.Pinboard, screen, Size)
            : RenderMedia(p, screen);
    }

    /// <summary>Gespeicherte Vorschau laden (ohne die Datei zu sperren) oder neu erzeugen.</summary>
    public static Bitmap Load(WallpaperProfile p)
    {
        try
        {
            if (File.Exists(p.PreviewPath))
            {
                using var fs = new FileStream(p.PreviewPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using var img = Image.FromStream(fs);
                return new Bitmap(img);
            }
        }
        catch { }
        return Create(p);
    }

    public static void Delete(WallpaperProfile p)
    {
        try { if (File.Exists(p.PreviewPath)) File.Delete(p.PreviewPath); } catch { }
    }

    private static Bitmap RenderMedia(WallpaperProfile p, Size screen)
    {
        var bmp = new Bitmap(Size.Width, Size.Height);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Black);
        var full = new RectangleF(0, 0, Size.Width, Size.Height);
        string src = p.Source ?? "";

        bool tiles = (p.Kind == ProfileKind.Video && p.Scale == ScaleMode.Tile) || (p.Kind == ProfileKind.Folder && p.FolderTiles);
        if (tiles)
        {
            // Anzahl wie auf dem Desktop: fest oder nach Seitenverhältnis (Hochkant → mehrere)
            string[] files = PathCache.IsFolder(src) ? ShellThumbnail.FolderFiles(src).Where(Playlist.IsVideo).ToArray() : new[] { src };
            var first = files.Length > 0 ? ShellThumbnail.Get(files[0]) : null;
            int n = p.TileCount > 0 ? p.TileCount
                : first != null ? Math.Clamp((int)Math.Round((double)screen.Width / screen.Height / ((double)first.Width / first.Height)), 1, 8) : 3;
            for (int i = 0; i < n; i++)
            {
                string f = files.Length == 0 ? src : files[(p.Kind == ProfileKind.Folder && p.TileDifferent ? i : 0) % files.Length];
                var r = new RectangleF(Size.Width * i / (float)n, 0, Size.Width / (float)n, Size.Height);
                if (ShellThumbnail.Get(f) is { } t) DrawCover(g, t, RectangleF.Inflate(r, -1, 0));
            }
        }
        else if (ShellThumbnail.Get(src, 512) is { } thumb)
        {
            bool fit = p.Kind switch
            {
                ProfileKind.Video => p.Scale == ScaleMode.Fit,
                _ => p.Fit == PinFit.Fit,
            };
            if (p.Kind == ProfileKind.Video && p.Scale == ScaleMode.Stretch) g.DrawImage(thumb, full);
            else if (fit)
            {
                float s = Math.Min(full.Width / thumb.Width, full.Height / thumb.Height);
                g.DrawImage(thumb, (full.Width - thumb.Width * s) / 2, (full.Height - thumb.Height * s) / 2, thumb.Width * s, thumb.Height * s);
            }
            else DrawCover(g, thumb, full);
        }
        else
        {
            using var f = new Font("Segoe UI", 14f);
            TextRenderer.DrawText(g, string.IsNullOrEmpty(src) ? "(keine Quelle)" : "nicht gefunden", f,
                Rectangle.Round(full), Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        return bmp;
    }

    private static void DrawCover(Graphics g, Image img, RectangleF dst)
    {
        float sa = (float)img.Width / img.Height, da = dst.Width / dst.Height;
        RectangleF src = sa > da
            ? new RectangleF((img.Width - img.Height * da) / 2, 0, img.Height * da, img.Height)
            : new RectangleF(0, (img.Height - img.Width / da) / 2, img.Width, img.Width / da);
        g.DrawImage(img, dst, src, GraphicsUnit.Pixel);
    }
}
