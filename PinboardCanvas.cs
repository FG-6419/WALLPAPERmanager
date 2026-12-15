using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Arbeitsfläche des Pinwand-Editors: zeigt den Bildschirm verkleinert. Elemente lassen sich
/// verschieben, an den Ecken (Seitenverhältnis bleibt; Umschalt = frei) und Kanten skalieren
/// und am runden Griff drehen (Umschalt = 15°-Schritte). Maximal so groß wie der Bildschirm.
/// </summary>
internal sealed class PinboardCanvas : Control
{
    private const int HandleSize = 9, RotateDistance = 28, MinPixels = 24;

    private readonly Size _screen;
    private PinboardLayout _layout;
    private PinItem? _selected;

    private enum DragMode { None, Move, Resize, Rotate }
    private DragMode _drag;
    private int _hx, _hy;                 // Griff: -1/0/1 je Achse
    private PointF _dragStart;            // Bildschirmkoordinaten
    private PinItem? _dragOrig;

    public event Action? LayoutChanged;   // bei jeder Änderung
    public event Action? SelectionChanged;

    public PinboardCanvas(Size screen, PinboardLayout layout)
    {
        _screen = screen;
        _layout = layout;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.FromArgb(40, 40, 40);
        AllowDrop = true;
        TabStop = true;
    }

    public PinboardLayout Board
    {
        get => _layout;
        set { _layout = value; _selected = null; Invalidate(); SelectionChanged?.Invoke(); }
    }

    public PinItem? Selected
    {
        get => _selected;
        set { _selected = value; Invalidate(); SelectionChanged?.Invoke(); }
    }

    public void NotifyChanged()
    {
        Invalidate();
        LayoutChanged?.Invoke();
    }

    // ------------------------------------------------------------ Koordinaten

    private float ViewScale => Math.Min((Width - 20f) / _screen.Width, (Height - 20f) / _screen.Height);
    private PointF Offset => new((Width - _screen.Width * ViewScale) / 2, (Height - _screen.Height * ViewScale) / 2);

    private PointF ToScreen(Point canvas)
    {
        var o = Offset; float s = ViewScale;
        return new PointF((canvas.X - o.X) / s, (canvas.Y - o.Y) / s);
    }

    private static (float cx, float cy, float w, float h) Px(PinItem i, Size scr) =>
        ((float)(i.X * scr.Width), (float)(i.Y * scr.Height), (float)(i.W * scr.Width), (float)(i.H * scr.Height));

    /// <summary>Punkt (Bildschirmkoordinaten) in das gedrehte Koordinatensystem des Elements.</summary>
    private PointF ToLocal(PinItem i, PointF p)
    {
        var (cx, cy, _, _) = Px(i, _screen);
        double a = -i.Rotation * Math.PI / 180;
        double dx = p.X - cx, dy = p.Y - cy;
        return new PointF((float)(dx * Math.Cos(a) - dy * Math.Sin(a)), (float)(dx * Math.Sin(a) + dy * Math.Cos(a)));
    }

    private PointF FromLocal(PinItem i, PointF l, float cx, float cy)
    {
        double a = i.Rotation * Math.PI / 180;
        return new PointF((float)(cx + l.X * Math.Cos(a) - l.Y * Math.Sin(a)), (float)(cy + l.X * Math.Sin(a) + l.Y * Math.Cos(a)));
    }

    private PinItem? HitItem(PointF p)
    {
        for (int k = _layout.Items.Count - 1; k >= 0; k--)
        {
            var i = _layout.Items[k];
            var l = ToLocal(i, p);
            var (_, _, w, h) = Px(i, _screen);
            if (Math.Abs(l.X) <= w / 2 && Math.Abs(l.Y) <= h / 2) return i;
        }
        return null;
    }

    /// <summary>Griff unter dem Mauszeiger beim ausgewählten Element.</summary>
    private bool HitHandle(PointF p, out int hx, out int hy, out bool rotate)
    {
        hx = hy = 0; rotate = false;
        if (_selected == null) return false;
        var l = ToLocal(_selected, p);
        var (_, _, w, h) = Px(_selected, _screen);
        float tol = (HandleSize + 3) / ViewScale;
        float rotY = -h / 2 - RotateDistance / ViewScale;
        if (Math.Abs(l.X) <= tol && Math.Abs(l.Y - rotY) <= tol) { rotate = true; return true; }
        foreach (int sx in new[] { -1, 0, 1 })
            foreach (int sy in new[] { -1, 0, 1 })
            {
                if (sx == 0 && sy == 0) continue;
                if (Math.Abs(l.X - sx * w / 2) <= tol && Math.Abs(l.Y - sy * h / 2) <= tol) { hx = sx; hy = sy; return true; }
            }
        return false;
    }

    // ------------------------------------------------------------ Maus

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button != MouseButtons.Left) return;
        var p = ToScreen(e.Location);
        if (HitHandle(p, out _hx, out _hy, out bool rotate))
            _drag = rotate ? DragMode.Rotate : DragMode.Resize;
        else
        {
            var hit = HitItem(p);
            if (hit != _selected) Selected = hit;
            _drag = hit != null ? DragMode.Move : DragMode.None;
        }
        if (_drag != DragMode.None && _selected != null)
        {
            _dragStart = p;
            _dragOrig = _selected.Clone();
            Capture = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = ToScreen(e.Location);
        if (_drag == DragMode.None || _selected == null || _dragOrig == null)
        {
            Cursor = HitHandle(p, out int hx, out int hy, out bool rot) ? (rot ? Cursors.Hand : ResizeCursor(hx, hy))
                   : HitItem(p) != null ? Cursors.SizeAll : Cursors.Default;
            return;
        }

        var o = _dragOrig;
        var it = _selected;
        bool shift = (ModifierKeys & Keys.Shift) != 0;
        switch (_drag)
        {
            case DragMode.Move:
                it.X = Math.Clamp(o.X + (p.X - _dragStart.X) / _screen.Width, 0, 1);
                it.Y = Math.Clamp(o.Y + (p.Y - _dragStart.Y) / _screen.Height, 0, 1);
                break;

            case DragMode.Rotate:
            {
                var (cx, cy, _, _) = Px(o, _screen);
                double ang = Math.Atan2(p.Y - cy, p.X - cx) * 180 / Math.PI + 90;
                if (shift) ang = Math.Round(ang / 15) * 15;
                it.Rotation = NormalizeAngle(ang);
                break;
            }

            case DragMode.Resize:
                ResizeItem(o, it, p, shift);
                break;
        }
        NotifyChanged();
    }

    private void ResizeItem(PinItem o, PinItem it, PointF p, bool free)
    {
        var (cx, cy, w, h) = Px(o, _screen);
        var l = ToLocal(o, p);
        // gegenüberliegender Punkt bleibt fest
        float fx = -_hx * w / 2, fy = -_hy * h / 2;
        float nw = _hx != 0 ? Math.Abs(l.X - fx) : w;
        float nh = _hy != 0 ? Math.Abs(l.Y - fy) : h;
        if (_hx != 0 && _hy != 0 && !free)
        {
            float s = Math.Max(nw / w, nh / h);   // Ecke: Seitenverhältnis beibehalten
            nw = w * s; nh = h * s;
        }
        // Grenzen: mindestens ein paar Pixel, höchstens Bildschirmgröße
        float maxScale = Math.Min(_screen.Width / Math.Max(nw, 1), _screen.Height / Math.Max(nh, 1));
        if (_hx != 0 && _hy != 0 && !free && maxScale < 1) { nw *= maxScale; nh *= maxScale; }
        nw = Math.Clamp(nw, MinPixels, _screen.Width);
        nh = Math.Clamp(nh, MinPixels, _screen.Height);

        var newCenterLocal = new PointF(_hx != 0 ? fx + _hx * nw / 2 : 0, _hy != 0 ? fy + _hy * nh / 2 : 0);
        var c = FromLocal(o, newCenterLocal, cx, cy);
        it.X = Math.Clamp(c.X / _screen.Width, 0, 1);
        it.Y = Math.Clamp(c.Y / _screen.Height, 0, 1);
        it.W = nw / _screen.Width;
        it.H = nh / _screen.Height;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        _drag = DragMode.None;
        _dragOrig = null;
        Capture = false;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (_selected == null) return;
        if ((ModifierKeys & Keys.Control) != 0)
            _selected.Rotation = NormalizeAngle(_selected.Rotation + Math.Sign(e.Delta) * 2);
        else
            ScaleSelected(e.Delta > 0 ? 1.05 : 1 / 1.05);
        NotifyChanged();
    }

    public void ScaleSelected(double f)
    {
        if (_selected == null) return;
        double max = Math.Min(1 / _selected.W, 1 / _selected.H);
        f = Math.Min(f, max);
        double min = Math.Max((double)MinPixels / _screen.Width / _selected.W, (double)MinPixels / _screen.Height / _selected.H);
        f = Math.Max(f, min);
        _selected.W *= f;
        _selected.H *= f;
    }

    private static double NormalizeAngle(double a)
    {
        a %= 360;
        if (a > 180) a -= 360;
        if (a < -180) a += 360;
        return Math.Round(a, 1);
    }

    private Cursor ResizeCursor(int hx, int hy)
    {
        // Richtung grob nach Drehung wählen
        double ang = Math.Atan2(hy, hx) * 180 / Math.PI + (_selected?.Rotation ?? 0);
        ang = ((ang % 180) + 180) % 180;
        if (ang < 22.5 || ang >= 157.5) return Cursors.SizeWE;
        if (ang < 67.5) return Cursors.SizeNWSE;
        if (ang < 112.5) return Cursors.SizeNS;
        return Cursors.SizeNESW;
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_selected == null) return;
        double step = e.Shift ? 10 : 1;
        switch (e.KeyCode)
        {
            case Keys.Left: _selected.X -= step / _screen.Width; break;
            case Keys.Right: _selected.X += step / _screen.Width; break;
            case Keys.Up: _selected.Y -= step / _screen.Height; break;
            case Keys.Down: _selected.Y += step / _screen.Height; break;
            default: return;
        }
        _selected.X = Math.Clamp(_selected.X, 0, 1);
        _selected.Y = Math.Clamp(_selected.Y, 0, 1);
        e.Handled = true;
        NotifyChanged();
    }

    // ------------------------------------------------------------ Drag & Drop aus dem Explorer

    public event Action<string[], PointF>? FilesDropped;

    protected override void OnDragEnter(DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] files) return;
        var p = ToScreen(PointToClient(new Point(e.X, e.Y)));
        FilesDropped?.Invoke(files, new PointF(p.X / _screen.Width, p.Y / _screen.Height));
    }

    // ------------------------------------------------------------ Zeichnen

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Die Elemente liegen schon in passender Größe vor; bilinear reicht für die Drehung und ist schnell.
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        var o = Offset; float s = ViewScale;
        var screenRect = new RectangleF(o.X, o.Y, _screen.Width * s, _screen.Height * s);
        using (var bg = new SolidBrush(Color.FromArgb(_layout.BackgroundColor)))
            g.FillRectangle(bg, screenRect);
        DrawBackground(g, screenRect);

        var state = g.Save();
        g.SetClip(screenRect);
        g.TranslateTransform(o.X, o.Y);
        g.ScaleTransform(s, s);
        PruneCache();
        foreach (var item in _layout.Items) DrawItem(g, item, s);
        if (_selected != null) DrawSelection(g, _selected, s);
        g.Restore(state);

        using var border = new Pen(Color.FromArgb(120, 255, 255, 255));
        g.DrawRectangle(border, screenRect.X, screenRect.Y, screenRect.Width, screenRect.Height);
        using var font = new Font("Segoe UI", 8.5f);
        TextRenderer.DrawText(g, $"Bildschirm {_screen.Width} × {_screen.Height}", font,
            new Point((int)screenRect.X, (int)screenRect.Bottom + 2), Color.FromArgb(170, 255, 255, 255));
    }

    // ------------------------------------------------------------ Zwischenspeicher
    // Jedes Element wird einmal (ungedreht, in Bildschirmauflösung der Ansicht) als Bild gerendert.
    // Beim Verschieben/Drehen wird nur noch dieses Bild gezeichnet – das hält das Ziehen flüssig.

    private sealed record CachedItem(string Key, Bitmap Bitmap, float Margin);
    private readonly Dictionary<Guid, CachedItem> _cache = new();
    private (string Key, Bitmap Bitmap)? _bgCache;

    private void DrawItem(Graphics g, PinItem item, float scale)
    {
        var (cx, cy, w, h) = Px(item, _screen);
        var c = GetCached(item, w, h, scale);
        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform((float)item.Rotation);
        g.DrawImage(c.Bitmap, new RectangleF(-w / 2 - c.Margin, -h / 2 - c.Margin, w + 2 * c.Margin, h + 2 * c.Margin));
        g.Restore(st);
    }

    private CachedItem GetCached(PinItem item, float w, float h, float scale)
    {
        int pw = Math.Max(1, (int)Math.Round(w * scale)), ph = Math.Max(1, (int)Math.Round(h * scale));
        string thumbSource = ThumbnailSource(item);
        string key = $"{thumbSource}|{item.FrameStyle}|{item.FrameWidth}|{item.Material}|{item.Profile}|{item.Zoom}|{item.PanX}|{item.PanY}|{item.Shape}|{item.ShapePoints}|{item.ShapeInner}|{item.Decoration}|{item.FrameColor}|{item.AccentColor}|{item.Fit}|{item.Shadow}|{pw}x{ph}";
        if (_cache.TryGetValue(item.Id, out var c) && c.Key == key) return c;
        c?.Bitmap.Dispose();

        int m = (int)Math.Ceiling(Math.Min(pw, ph) * 0.28f) + 6;   // Platz für Schatten und Klebeband
        var bmp = new Bitmap(pw + 2 * m, ph + 2 * m, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TranslateTransform(bmp.Width / 2f, bmp.Height / 2f);
            g.ScaleTransform(pw / w, ph / h);
            DrawItemBody(g, item, w, h, thumbSource, matScale: pw / w);
        }
        c = new CachedItem(key, bmp, m / scale);
        _cache[item.Id] = c;
        return c;
    }

    private void PruneCache()
    {
        if (_cache.Count <= _layout.Items.Count) return;
        var ids = _layout.Items.Select(i => i.Id).ToHashSet();
        foreach (var id in _cache.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _cache[id].Bitmap.Dispose();
            _cache.Remove(id);
        }
    }

    private void DrawBackground(Graphics g, RectangleF screenRect)
    {
        var size = Size.Round(screenRect.Size);
        if (_layout.BackgroundScene != SceneKind.None)
        {
            // Standbild der Szene (auf dem Desktop bewegt sie sich)
            if (SceneRenderer.Preview(_layout.BackgroundScene, SceneTime.Auto, size) is { } sc)
            {
                g.DrawImageUnscaled(sc, (int)screenRect.X, (int)screenRect.Y);
                return;
            }
        }
        if (string.IsNullOrEmpty(_layout.BackgroundImage)) return;
        string key = $"{_layout.BackgroundImage}|{size.Width}x{size.Height}";
        if (_bgCache?.Key != key)
        {
            _bgCache?.Bitmap.Dispose();
            _bgCache = null;
            if (ShellThumbnail.Get(_layout.BackgroundImage, 1024) is { } img && size.Width > 0 && size.Height > 0)
            {
                var bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                using (var bg = Graphics.FromImage(bmp))
                {
                    bg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    DrawCover(bg, img, new RectangleF(0, 0, size.Width, size.Height));
                }
                _bgCache = (key, bmp);
            }
        }
        if (_bgCache is { } c) g.DrawImageUnscaled(c.Bitmap, (int)screenRect.X, (int)screenRect.Y);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            foreach (var c in _cache.Values) c.Bitmap.Dispose();
            _cache.Clear();
            _bgCache?.Bitmap.Dispose();
        }
        base.Dispose(disposing);
    }

    /// <summary>Zeichnet ein Element ungedreht mit Mittelpunkt im Ursprung (Rahmen, Inhalt, Verzierungen).</summary>
    /// <summary>
    /// Welche Datei die Vorschau zeigt. Ordner mit "verschiedene Dateien": das n-te Element dieses Ordners
    /// zeigt die n-te Datei – so wie die Pinwand auf dem Desktop beim Start verteilt.
    /// </summary>
    private string ThumbnailSource(PinItem item) => ThumbnailSource(_layout, item);

    private static string ThumbnailSource(PinboardLayout layout, PinItem item)
    {
        if (!item.IsFolder || !item.FolderDistinct) return item.Source;
        var files = ShellThumbnail.FolderFiles(item.Source);
        if (files.Length == 0) return item.Source;
        int k = 0;
        foreach (var other in layout.Items)
        {
            if (other == item) break;
            if (other.IsFolder && other.FolderDistinct && other.FolderKey == item.FolderKey) k++;
        }
        return files[k % files.Length];
    }

    /// <summary>Vorschaubild einer ganzen Pinwand (für die Wallpaper-Sammlung).</summary>
    public static Bitmap RenderPreview(PinboardLayout layout, Size screen, Size size)
    {
        var bmp = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var dst = new RectangleF(0, 0, size.Width, size.Height);
        using (var bg = new SolidBrush(Color.FromArgb(layout.BackgroundColor))) g.FillRectangle(bg, dst);
        if (layout.BackgroundScene != SceneKind.None && SceneRenderer.Preview(layout.BackgroundScene, SceneTime.Auto, size) is { } sc)
            g.DrawImage(sc, dst);
        else if (!string.IsNullOrEmpty(layout.BackgroundImage) && ShellThumbnail.Get(layout.BackgroundImage, 1024) is { } bgImg)
            DrawCover(g, bgImg, dst);
        float s = Math.Min((float)size.Width / screen.Width, (float)size.Height / screen.Height);
        g.ScaleTransform(s, s);
        foreach (var item in layout.Items)
        {
            var (cx, cy, w, h) = Px(item, screen);
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform((float)item.Rotation);
            DrawItemBody(g, item, w, h, ThumbnailSource(layout, item), badges: false, matScale: s);
            g.Restore(st);
        }
        return bmp;
    }

    /// <summary>Rahmenleiste mit Werkstoff (Gold, Holz …) über die Elementfläche zeichnen. scale = Pixel je Element-Einheit.</summary>
    private static void DrawMaterial(Graphics g, PinItem item, float w, float h, float scale)
    {
        using var bmp = FrameMaterial.Render(item, w, h, scale);
        if (bmp != null) g.DrawImage(bmp, new RectangleF(-w / 2, -h / 2, w, h));
    }

    private static void DrawItemBody(Graphics g, PinItem item, float w, float h, string thumbSource, bool badges = true, float matScale = 1)
    {
        var st = g.Save();
        var outer = new RectangleF(-w / 2, -h / 2, w, h);

        var style = item.FrameStyle;
        float radius = PinFrame.Radius(style, w, h);
        float dw = w, dh = h;   // Maße für Befestigungen
        RectangleF content;
        if (item.Shape != PinShape.Rectangle)
        {
            var box = DrawShapedBody(g, item, w, h, thumbSource, matScale);
            dw = box.Width; dh = box.Height;
            float k = PinShapes.BadgeScale(item);
            content = new RectangleF(-box.Width * k / 2, -box.Height * k / 2, box.Width * k, box.Height * k);
        }
        else
        {
        if (item.Shadow)
        {
            float sh = Math.Max(3f, Math.Min(w, h) * 0.018f);
            using var b = new SolidBrush(Color.FromArgb(26, 0, 0, 0));
            for (int i = 1; i <= 4; i++)
            {
                float grow = sh * i / 3f;
                var r = new RectangleF(outer.X + sh * 0.5f - grow, outer.Y + sh * 0.9f - grow, outer.Width + 2 * grow, outer.Height + 2 * grow);
                using var path = RoundedRect(r, grow + radius);
                g.FillPath(b, path);
            }
        }

        bool material = FrameMaterial.Applies(item);
        if (style is not (PinFrameStyle.None or PinFrameStyle.Outline))
        {
            using var fb = new SolidBrush(Color.FromArgb(item.FrameColor));
            if (material)
            {
                // Leiste kommt als Werkstoff-Bild; darunter nur die Innenfläche (für "Einpassen")
                var ins0 = PinFrame.Insets(style, w, h, item.WidthK);
                if (style != PinFrameStyle.Passepartout)
                    g.FillRectangle(fb, outer.X + ins0.L, outer.Y + ins0.T, Math.Max(1, w - ins0.L - ins0.R), Math.Max(1, h - ins0.T - ins0.B));
                DrawMaterial(g, item, w, h, matScale);
            }
            else if (radius > 0) { using var path = RoundedRect(outer, radius); g.FillPath(fb, path); }
            else g.FillRectangle(fb, outer);
            if (style == PinFrameStyle.Passepartout)
            {
                float o = PinFrame.PassepartoutOuter(w, h, item.WidthK);
                using var mat = new SolidBrush(Color.FromArgb(PinColors.Mat));
                g.FillRectangle(mat, RectangleF.Inflate(outer, -o, -o));
            }
            else if (style == PinFrameStyle.Film)
            {
                using var hb = new SolidBrush(Color.FromArgb(230, 237, 237, 230));
                foreach (var hole in PinFrame.FilmHoles(w, h, item.WidthK))
                {
                    using var hp = RoundedRect(new RectangleF(hole.X, hole.Y, hole.W, hole.H), hole.H * 0.18f);
                    g.FillPath(hb, hp);
                }
            }
        }
        var ins = PinFrame.Insets(style, w, h, item.WidthK);
        content = new RectangleF(outer.X + ins.L, outer.Y + ins.T, Math.Max(1, w - ins.L - ins.R), Math.Max(1, h - ins.T - ins.B));

        float inner = PinFrame.InnerRadius(style, w, h, item.WidthK);
        GraphicsPath? clip = null;
        Region? oldClip = null;
        if (inner > 0) { oldClip = g.Clip; clip = RoundedRect(content, inner); g.SetClip(clip, CombineMode.Intersect); }

        var thumb = ShellThumbnail.Get(thumbSource);
        if (thumb != null)
        {
            if (item.Fit == PinFit.Fill) DrawCrop(g, thumb, content, item);
            else
            {
                if (style == PinFrameStyle.None) { using var dark = new SolidBrush(Color.FromArgb(30, 30, 30)); g.FillRectangle(dark, content); }
                float sc = Math.Min(content.Width / thumb.Width, content.Height / thumb.Height);
                float tw = thumb.Width * sc, th = thumb.Height * sc;
                g.DrawImage(thumb, content.X + (content.Width - tw) / 2, content.Y + (content.Height - th) / 2, tw, th);
            }
        }
        else
        {
            using var dark = new SolidBrush(Color.FromArgb(60, 60, 60));
            g.FillRectangle(dark, content);
        }
        if (clip != null) { g.Clip = oldClip!; oldClip!.Dispose(); clip.Dispose(); }

        if (style == PinFrameStyle.Passepartout)
        {
            using var edge = new Pen(Color.FromArgb(46, 0, 0, 0), 1.5f);
            g.DrawRectangle(edge, content.X - 1, content.Y - 1, content.Width + 2, content.Height + 2);
        }
        else if (style == PinFrameStyle.Outline)
        {
            if (material) DrawMaterial(g, item, w, h, matScale);
            else
            {
                float lw = PinFrame.OutlineWidth(w, h, item.WidthK);
                using var pen = new Pen(Color.FromArgb(item.FrameColor), lw);
                g.DrawRectangle(pen, outer.X + lw / 2, outer.Y + lw / 2, outer.Width - lw, outer.Height - lw);
            }
        }
        }

        // Befestigung (wie auf dem Desktop)
        var accent = Color.FromArgb(item.AccentColor);
        var dec = item.Decoration;
        if (PinFrame.IsTape(dec))
        {
            using var tb = new SolidBrush(Color.FromArgb(200, accent));
            foreach (var t in PinFrame.TapeStrips(dec, dw, dh))
            {
                var ts = g.Save();
                g.TranslateTransform(t.Cx, t.Cy);
                g.RotateTransform(t.Angle);
                g.FillRectangle(tb, -t.W / 2, -t.H / 2, t.W, t.H);
                g.Restore(ts);
            }
        }
        else if (PinFrame.IsPin(dec))
        {
            using var shadowB = new SolidBrush(Color.FromArgb(72, 0, 0, 0));
            using var head = new SolidBrush(Color.FromArgb(255, accent));
            using var dim = new SolidBrush(Color.FromArgb(46, 0, 0, 0));
            using var hi = new SolidBrush(Color.FromArgb(140, 255, 255, 255));
            foreach (var p in PinFrame.PinHeads(dec, style, dw, dh, item.WidthK))
            {
                float r = p.R;
                g.FillEllipse(shadowB, p.Cx + r * 0.35f - r, p.Cy + r * 0.5f - r, 2 * r, 2 * r);
                g.FillEllipse(head, p.Cx - r, p.Cy - r, 2 * r, 2 * r);
                g.FillEllipse(dim, p.Cx + r * 0.15f - r * 0.75f, p.Cy + r * 0.2f - r * 0.75f, 1.5f * r, 1.5f * r);
                g.FillEllipse(head, p.Cx - r * 0.1f - r * 0.72f, p.Cy - r * 0.1f - r * 0.72f, 1.44f * r, 1.44f * r);
                g.FillEllipse(hi, p.Cx - r * 0.35f - r * 0.25f, p.Cy - r * 0.38f - r * 0.2f, r * 0.5f, r * 0.4f);
            }
        }
        else if (dec == PinDecoration.Clip)
        {
            var (o, i, sw) = PinFrame.Clip(dw, dh);
            using var shadowPen = new Pen(Color.FromArgb(64, 0, 0, 0), sw);
            using (var sp = RoundedRect(new RectangleF(o.X + sw * 0.6f, o.Y + sw, o.Width, o.Height), o.Width / 2)) g.DrawPath(shadowPen, sp);
            using var pen = new Pen(Color.FromArgb(255, accent), sw);
            using (var op = RoundedRect(o, o.Width / 2)) g.DrawPath(pen, op);
            using (var ip = RoundedRect(i, i.Width / 2)) g.DrawPath(pen, ip);
        }

        // kleines Kennzeichen: Video / Ordner
        string? badge = !badges ? null : item.IsFolder ? "Ordner" : Playlist.IsVideo(item.Source) ? "▶ Video" : null;
        if (badges && !File.Exists(item.Source) && !item.IsFolder) badge = "fehlt!";
        if (badge != null)
        {
            using var f = new Font("Segoe UI", Math.Max(9f, Math.Min(w, h) * 0.05f), FontStyle.Bold);
            var size = g.MeasureString(badge, f);
            var r = new RectangleF(content.X + 6, content.Y + 6, size.Width + 8, size.Height + 2);
            using var bb = new SolidBrush(Color.FromArgb(150, 0, 0, 0));
            g.FillRectangle(bb, r);
            g.DrawString(badge, f, Brushes.White, r.X + 4, r.Y + 1);
        }
        g.Restore(st);
    }

    /// <summary>Rahmen in Form (wie auf dem Desktop): Schatten, Vorschaubild im Umriss, Rand innen am Umriss. Gibt die Formgröße zurück.</summary>
    private static RectangleF DrawShapedBody(Graphics g, PinItem item, float w, float h, string thumbSource, float matScale)
    {
        bool material = FrameMaterial.Applies(item);
        var pts = PinShapes.Outline(item, w, h);
        var (bw, bh) = PinShapes.Box(item, w, h);
        var box = new RectangleF(-bw / 2, -bh / 2, bw, bh);
        using var path = new GraphicsPath();
        path.AddPolygon(pts);

        if (item.Shadow)
        {
            float sh = Math.Max(3f, Math.Min(bw, bh) * 0.018f);
            using var b = new SolidBrush(Color.FromArgb(26, 0, 0, 0));
            var st = g.Save();
            g.TranslateTransform(sh * 0.5f, sh * 0.9f);
            for (int i = 1; i <= 4; i++)
            {
                using var pen = new Pen(b, 2 * sh * i / 3f) { LineJoin = LineJoin.Round };
                g.FillPath(b, path);
                g.DrawPath(pen, path);
            }
            g.Restore(st);
        }

        var oldClip = g.Clip;
        g.SetClip(path, CombineMode.Intersect);
        var thumb = ShellThumbnail.Get(thumbSource);
        if (thumb != null)
        {
            if (item.Fit == PinFit.Fill) DrawCrop(g, thumb, box, item);
            else
            {
                using var dark = new SolidBrush(Color.FromArgb(30, 30, 30));
                g.FillRectangle(dark, box);
                float sc = Math.Min(box.Width / thumb.Width, box.Height / thumb.Height);
                float tw = thumb.Width * sc, th = thumb.Height * sc;
                g.DrawImage(thumb, box.X + (box.Width - tw) / 2, box.Y + (box.Height - th) / 2, tw, th);
            }
        }
        else
        {
            using var dark = new SolidBrush(Color.FromArgb(60, 60, 60));
            g.FillRectangle(dark, box);
        }

        // Rand: doppelt breite Linie auf dem Umriss, die äußere Hälfte schneidet der Clip ab
        var style = item.FrameStyle;
        if (style == PinFrameStyle.Passepartout)
        {
            float o = PinFrame.PassepartoutOuter(bw, bh, item.WidthK), m = PinShapes.MatWidth(bw, bh, item.WidthK);
            using (var edge = RoundPen(Color.FromArgb(46, 0, 0, 0), 2 * (o + m) + 3)) g.DrawPath(edge, path);
            using (var mat = RoundPen(Color.FromArgb(PinColors.Mat), 2 * (o + m))) g.DrawPath(mat, path);
            if (!material) { using var fp = RoundPen(Color.FromArgb(item.FrameColor), 2 * o); g.DrawPath(fp, path); }
        }
        else if (!material)
        {
            float bWidth = PinShapes.BorderWidth(style, bw, bh, item.WidthK);
            if (bWidth > 0) { using var fp = RoundPen(Color.FromArgb(item.FrameColor), 2 * bWidth); g.DrawPath(fp, path); }
        }
        g.Clip = oldClip;
        oldClip.Dispose();
        if (material) DrawMaterial(g, item, w, h, matScale);
        return box;

        // runde Ecken, sonst sticht die Linie an Kerben (Herz) weit ins Bild
        static Pen RoundPen(Color c, float width) => new(c, width) { LineJoin = LineJoin.Round };
    }

    private void DrawSelection(Graphics g, PinItem item, float scale)
    {
        var (cx, cy, w, h) = Px(item, _screen);
        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform((float)item.Rotation);
        float px = 1 / scale;
        using var pen = new Pen(Color.FromArgb(0, 150, 255), 2 * px) { DashStyle = DashStyle.Dash };
        g.DrawRectangle(pen, -w / 2, -h / 2, w, h);

        float hs = HandleSize * px;
        float rotY = -h / 2 - RotateDistance * px;
        using var solid = new Pen(Color.FromArgb(0, 150, 255), 1.5f * px);
        g.DrawLine(solid, 0, -h / 2, 0, rotY);
        g.FillEllipse(Brushes.White, -hs / 2 - px, rotY - hs / 2 - px, hs + 2 * px, hs + 2 * px);
        g.DrawEllipse(solid, -hs / 2 - px, rotY - hs / 2 - px, hs + 2 * px, hs + 2 * px);
        foreach (int sx in new[] { -1, 0, 1 })
            foreach (int sy in new[] { -1, 0, 1 })
            {
                if (sx == 0 && sy == 0) continue;
                var r = new RectangleF(sx * w / 2 - hs / 2, sy * h / 2 - hs / 2, hs, hs);
                g.FillRectangle(Brushes.White, r);
                g.DrawRectangle(solid, r.X, r.Y, r.Width, r.Height);
            }
        g.Restore(st);
    }

    private static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f) { p.AddRectangle(r); return p; }
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>Wie DrawCover, aber mit dem Bildausschnitt des Elements (Zoom und Verschiebung).</summary>
    private static void DrawCrop(Graphics g, Image img, RectangleF dst, PinItem item)
    {
        var c = item.CoverCrop(img.Width, img.Height, dst.Width, dst.Height);
        g.DrawImage(img, dst, new RectangleF(c.X, c.Y, c.W, c.H), GraphicsUnit.Pixel);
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
