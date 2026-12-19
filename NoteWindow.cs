using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>
/// Eine Notiz auf dem Desktop: kleines Fenster mit eigener Transparenz (Schatten), eingebettet in den Desktop
/// über den Symbolen – wie ein Klebezettel. Bekommt Mausklicks direkt (kein Hook nötig):
/// Kopfleiste ziehen = verschieben, Kanten und Ecken = Größe, Link = Datei öffnen, sonst = bearbeiten.
/// </summary>
internal sealed class NoteWindow : NativeWindow, IDisposable
{
    public StickyNote Note { get; private set; }
    private readonly NotesManager _m;
    private IntPtr _parent;
    private float _s = 1;   // DPI-Faktor

    // Bereiche (Fensterkoordinaten), beim Zeichnen ermittelt
    private Rectangle _header, _btnAdd, _btnClose, _grip;
    private readonly List<(Rectangle Rect, string Path)> _linkRects = new();

    private enum DragMode { None, Move, Resize, Click }
    private DragMode _drag;
    private Point _dragStart;          // Bildschirm
    private Rectangle _startBounds;
    private Point _downAt;             // Fensterkoordinaten

    public const string Caption = "WALLPAPERmanager Notiz";

    public NoteWindow(NotesManager m, StickyNote note)
    {
        _m = m;
        Note = note;
    }

    // Kein weicher Schatten: Kindfenster des Desktops zeigen nur "layered" Fenster mit fester Deckkraft
    // (SetLayeredWindowAttributes) – mit UpdateLayeredWindow bleiben sie unsichtbar. Runde Ecken über Farbschlüssel.
    private int Shadow => 0;
    private static readonly Color Key = Color.FromArgb(255, 0, 255);
    private Bitmap? _cache;
    private int HeaderH => (int)(24 * _s);

    public bool Create(IntPtr parent, IntPtr insertAfter)
    {
        _parent = parent;
        try { _s = Math.Max(1f, GetDpiForWindow(parent) / 96f); } catch { _s = 1; }
        var b = OuterScreenBounds();
        var pt = ToParent(b.Location);
        CreateHandle(new CreateParams
        {
            Caption = Caption,
            Parent = parent,
            Style = Native.WS_CHILD | Native.WS_CLIPSIBLINGS,
            ExStyle = Native.WS_EX_LAYERED,
            X = pt.X, Y = pt.Y, Width = b.Width, Height = b.Height,
        });
        if (Handle == IntPtr.Zero) return false;
        SetLayeredWindowAttributes(Handle, 0x00FF00FF /*Farbschlüssel Magenta*/, 255, 0x1 /*LWA_COLORKEY*/ | 0x2 /*LWA_ALPHA*/);
        Render();
        Native.SetWindowPos(Handle, insertAfter, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        return true;
    }

    public void SetNote(StickyNote n) { Note = n; Render(); }

    private Rectangle OuterScreenBounds() =>
        new(Note.X - Shadow, Note.Y - Shadow, Note.W + 2 * Shadow, Note.H + 2 * Shadow);

    private Point ToParent(Point screen)
    {
        var p = new Native.POINT { X = screen.X, Y = screen.Y };
        Native.MapWindowPoints(IntPtr.Zero, _parent, ref p, 1);
        return new Point(p.X, p.Y);
    }

    public void Show(bool show)
    {
        if (Handle != IntPtr.Zero) ShowWindow(Handle, show ? 8 /*SW_SHOWNA*/ : 0);
    }

    /// <summary>Liegt die Notiz noch über den Symbolen? Explorer ordnet seine Kindfenster gelegentlich neu.</summary>
    public void KeepAbove(IntPtr defView)
    {
        if (Handle == IntPtr.Zero || defView == IntPtr.Zero) return;
        for (var h = GetWindow(Handle, 3 /*GW_HWNDPREV*/); h != IntPtr.Zero; h = GetWindow(h, 3))
            if (h == defView)
            {
                Native.SetWindowPos(Handle, IntPtr.Zero /*HWND_TOP*/, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                return;
            }
    }

    public bool Alive => Handle != IntPtr.Zero && Native.IsWindow(Handle);

    // ------------------------------------------------------------ Zeichnen

    public void Render()
    {
        if (Handle == IntPtr.Zero) return;
        var outer = OuterScreenBounds();
        int S = Shadow, hh = HeaderH;
        var bmp = new Bitmap(outer.Width, outer.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Key);   // Ecken außerhalb der Rundung: durchsichtig (Farbschlüssel)
            var paper = new Rectangle(S, S, Note.W, Note.H);

            // Papier und Kopfleiste ohne Kantenglättung, sonst entstehen pinke Säume am Farbschlüssel
            g.SmoothingMode = SmoothingMode.None;
            int rad = (int)(4 * _s);
            using (var path = Rounded(new Rectangle(paper.X, paper.Y, paper.Width - 1, paper.Height - 1), rad))
            using (var br = new SolidBrush(Color.FromArgb(Note.Color)))
                g.FillPath(br, path);
            _header = new Rectangle(paper.X, paper.Y, paper.Width, hh);
            using (var path = RoundedTop(new Rectangle(_header.X, _header.Y, _header.Width - 1, _header.Height), rad))
            using (var br = new SolidBrush(NoteColors.Header(Note.Color)))
                g.FillPath(br, path);
            // dezente Kante unten/rechts statt Schatten
            using (var pen = new Pen(Color.FromArgb(40, 0, 0, 0)))
            {
                g.DrawLine(pen, paper.X + rad, paper.Bottom - 1, paper.Right - rad, paper.Bottom - 1);
                g.DrawLine(pen, paper.Right - 1, paper.Y + rad, paper.Right - 1, paper.Bottom - rad);
            }
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Kopfleiste mit Knöpfen "+" (neue Notiz) und "×" (löschen)
            _btnClose = new Rectangle(_header.Right - hh, _header.Y, hh, hh);
            _btnAdd = new Rectangle(_btnClose.X - hh, _header.Y, hh, hh);
            using (var iconFont = new Font(NotesManager.IconFontName, 11f * _s, GraphicsUnit.Pixel))
            using (var br = new SolidBrush(Color.FromArgb(150, 0, 0, 0)))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                g.DrawString("", iconFont, br, _btnAdd, sf);
                g.DrawString("", iconFont, br, _btnClose, sf);
            }

            // Links unten
            _linkRects.Clear();
            var font = new Font("Segoe UI", 14f * _s, GraphicsUnit.Pixel);                          // Links
            using var textFont = NoteFont.Create(Note, _s);   // Text
            int pad = (int)(8 * _s);
            int lineH = (int)Math.Ceiling(font.GetHeight(g)) + (int)(2 * _s);
            int maxLinks = Math.Max(0, Math.Min(Note.Links.Count, (Note.H - hh - 2 * pad - lineH) / lineH));
            int linkTop = paper.Bottom - pad - maxLinks * lineH;
            using (var linkFont = new Font(font, FontStyle.Underline))
            using (var clipFont = new Font(NotesManager.IconFontName, 11f * _s, GraphicsUnit.Pixel))
            using (var linkBr = new SolidBrush(Color.FromArgb(0, 84, 166)))
            using (var missingBr = new SolidBrush(Color.FromArgb(150, 110, 110, 110)))
            using (var sf = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
            {
                int iconW = (int)(16 * _s);
                for (int i = 0; i < maxLinks; i++)
                {
                    string path = Note.Links[i];
                    var row = new Rectangle(paper.X + pad, linkTop + i * lineH, paper.Width - 2 * pad - (int)(12 * _s), lineH);
                    string name = Path.GetFileName(path.TrimEnd('\\', '/'));
                    if (string.IsNullOrEmpty(name)) name = path;
                    bool exists = File.Exists(path) || Directory.Exists(path);   // fehlt die Datei: grau
                    var br = exists ? linkBr : missingBr;
                    g.DrawString(Directory.Exists(path) ? "" : "", clipFont, br, new Rectangle(row.X, row.Y, iconW, row.Height), sf);
                    var r = new Rectangle(row.X + iconW, row.Y, row.Width - iconW, row.Height);
                    g.DrawString(name, linkFont, br, r, sf);
                    var size = g.MeasureString(name, linkFont, r.Width, sf);
                    _linkRects.Add((new Rectangle(row.X, row.Y, Math.Min(row.Width, iconW + (int)size.Width + 2), row.Height), path));
                }
                if (Note.Links.Count > maxLinks && maxLinks >= 0)
                {
                    // nicht alle passen: Hinweis statt abgeschnittener Zeilen
                    using var gray = new SolidBrush(Color.FromArgb(140, 0, 0, 0));
                    if (maxLinks > 0) g.DrawString($"+{Note.Links.Count - maxLinks}", font, gray, paper.Right - pad - (int)(28 * _s), linkTop + (maxLinks - 1) * lineH);
                }
            }

            // Text
            var textRect = new Rectangle(paper.X + pad, paper.Y + hh + (int)(5 * _s), paper.Width - 2 * pad,
                                         (maxLinks > 0 ? linkTop - (int)(4 * _s) : paper.Bottom - pad) - (paper.Y + hh + (int)(5 * _s)));
            if (textRect.Height > 4)
            {
                using var br = new SolidBrush(Color.FromArgb(Note.TextColor));
                if (Note.Text.Length > 0) DrawParagraphs(g, textFont, br, textRect);
                else if (Note.Links.Count == 0)
                {
                    br.Color = Color.FromArgb(110, 0, 0, 0);
                    g.DrawString("Klicken zum Schreiben …", font, br, textRect);
                }
            }

            // Griff zum Vergrößern
            int gs = (int)(12 * _s);
            _grip = new Rectangle(paper.Right - gs - 2, paper.Bottom - gs - 2, gs + 2, gs + 2);
            using (var pen = new Pen(Color.FromArgb(70, 0, 0, 0), Math.Max(1, _s)))
                for (int k = 1; k <= 3; k++)
                {
                    int o = (int)(k * 3.5f * _s);
                    g.DrawLine(pen, paper.Right - 3 - o, paper.Bottom - 3, paper.Right - 3, paper.Bottom - 3 - o);
                }
            font.Dispose();
        }
        var old = _cache;
        _cache = bmp;
        old?.Dispose();
        var pos = ToParent(outer.Location);
        Native.SetWindowPos(Handle, IntPtr.Zero, pos.X, pos.Y, outer.Width, outer.Height,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
        Native.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    /// <summary>Text absatzweise mit Ausrichtung und Aufzählungspunkten; links mit hängendem Einzug.</summary>
    private void DrawParagraphs(Graphics g, Font font, Brush br, Rectangle area)
    {
        float lineH = font.GetHeight(g), y = area.Y, indent = font.Size * 1.1f;
        using var bulletFont = new Font(font, font.Style & ~(FontStyle.Underline | FontStyle.Strikeout));
        var paras = NoteFormat.Paragraphs(Note);
        for (int i = 0; i < paras.Length; i++)
        {
            var p = paras[i];
            float left = area.Bottom - y;
            if (left < lineH)
            {
                // passt nicht mehr: zeigen, dass noch Text folgt
                if (paras.Skip(i).Any(q => q.Text.Length > 0))
                {
                    using var more = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Far };
                    using var small = new Font("Segoe UI", 14f * _s, GraphicsUnit.Pixel);
                    g.DrawString("…", small, br, new RectangleF(area.X, area.Y, area.Width, area.Height + (int)(7 * _s)), more);
                }
                return;
            }
            bool hanging = p.Bullet && p.Align == HorizontalAlignment.Left;
            string text = p.Bullet && !hanging ? "• " + p.Text : p.Text;
            var r = new RectangleF(area.X + (hanging ? indent : 0), y, Math.Max(1, area.Width - (hanging ? indent : 0)), left);
            using var sf = new StringFormat
            {
                Trimming = StringTrimming.EllipsisWord, FormatFlags = StringFormatFlags.LineLimit,
                Alignment = p.Align switch { HorizontalAlignment.Center => StringAlignment.Center, HorizontalAlignment.Right => StringAlignment.Far, _ => StringAlignment.Near },
            };
            if (hanging) g.DrawString("•", bulletFont, br, area.X, y);
            int lines = 1;
            if (text.Length > 0)
            {
                g.MeasureString(text, font, r.Size, sf, out _, out lines);
                g.DrawString(text, font, br, r, sf);
            }
            y += Math.Max(1, lines) * lineH;
        }
    }

    private void Paint()
    {
        if (_cache == null) return;
        using var g = Graphics.FromHwnd(Handle);
        g.DrawImageUnscaled(_cache, 0, 0);
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static GraphicsPath RoundedTop(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        int d = Math.Max(1, radius * 2);
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddLine(r.Right, r.Bottom, r.X, r.Bottom);
        p.CloseFigure();
        return p;
    }

    /// <summary>Nur verschieben (ohne neu zu zeichnen).</summary>
    private void MoveTo(Point screen)
    {
        Note.X = screen.X; Note.Y = screen.Y;
        var pos = ToParent(new Point(Note.X - Shadow, Note.Y - Shadow));
        Native.SetWindowPos(Handle, IntPtr.Zero, pos.X, pos.Y, 0, 0,
            Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOSIZE);
    }

    // ------------------------------------------------------------ Maus

    private const int WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203,
        WM_SETCURSOR = 0x0020, WM_MOUSEACTIVATE = 0x0021, WM_CAPTURECHANGED = 0x0215, WM_RBUTTONUP = 0x0205;

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case 0x0014:   // WM_ERASEBKGND: alles malt WM_PAINT
                m.Result = (IntPtr)1;
                return;
            case 0x000F:   // WM_PAINT
                Paint();
                ValidateRect(Handle, IntPtr.Zero);
                return;
            case WM_MOUSEACTIVATE:
                m.Result = (IntPtr)3;   // MA_NOACTIVATE: Desktop nicht aktivieren
                return;
            case WM_SETCURSOR:
                SetCursorFor(ClientPoint());
                m.Result = (IntPtr)1;
                return;
            case WM_LBUTTONDOWN:
            case WM_LBUTTONDBLCLK:
                OnDown(LParamPoint(m.LParam));
                return;
            case WM_MOUSEMOVE:
                if (_drag != DragMode.None) OnDrag();
                return;
            case WM_LBUTTONUP:
                OnUp(LParamPoint(m.LParam));
                return;
            case WM_RBUTTONUP:
                _m.ShowNoteMenu(this, Cursor.Position);
                return;
            case WM_CAPTURECHANGED:
                if (_drag is DragMode.Move or DragMode.Resize) { _drag = DragMode.None; _m.Changed(Note); }
                else _drag = DragMode.None;
                break;
        }
        base.WndProc(ref m);
    }

    private static Point LParamPoint(IntPtr lp) => new((short)((long)lp & 0xFFFF), (short)(((long)lp >> 16) & 0xFFFF));

    private Point ClientPoint()
    {
        var p = new Native.POINT { X = Cursor.Position.X, Y = Cursor.Position.Y };
        Native.MapWindowPoints(IntPtr.Zero, Handle, ref p, 1);
        return new Point(p.X, p.Y);
    }

    private void SetCursorFor(Point p)
    {
        Cursor c = Cursors.IBeam;
        var (ex, ey) = EdgeAt(p);
        if (ex != 0 && ey != 0) c = ex == ey ? Cursors.SizeNWSE : Cursors.SizeNESW;
        else if (ex != 0) c = Cursors.SizeWE;
        else if (ey != 0) c = Cursors.SizeNS;
        else if (_btnAdd.Contains(p) || _btnClose.Contains(p) || _linkRects.Any(l => l.Rect.Contains(p))) c = Cursors.Hand;
        else if (_header.Contains(p)) c = Cursors.SizeAll;
        Cursor.Current = c;
    }

    /// <summary>Kleinste Notizgröße (Pixel bei 100 %).</summary>
    public const int MinW = 100, MinH = 60;

    private (int X, int Y) _edge;   // gezogene Kante: -1 links/oben, +1 rechts/unten, 0 = keine

    /// <summary>Kante oder Ecke unter dem Zeiger (schmaler Streifen am Rand; unten rechts der größere Griff).</summary>
    private (int X, int Y) EdgeAt(Point p)
    {
        if (_grip.Contains(p)) return (1, 1);
        int t = (int)(5 * _s), corner = (int)(12 * _s);
        bool l = p.X < t, r = p.X >= Note.W - t, o = p.Y < Math.Max(3, (int)(3 * _s)), u = p.Y >= Note.H - t;
        if (!l && !r && !o && !u) return (0, 0);
        // nahe einer Ecke beide Richtungen
        int x = l || ((o || u) && p.X < corner) ? -1 : r || ((o || u) && p.X >= Note.W - corner) ? 1 : 0;
        int y = o || ((l || r) && p.Y < corner) ? -1 : u || ((l || r) && p.Y >= Note.H - corner) ? 1 : 0;
        return (x, y);
    }

    private void OnDown(Point p)
    {
        _downAt = p;
        _dragStart = Cursor.Position;
        _startBounds = Note.Bounds;
        _edge = EdgeAt(p);
        _drag = _edge != (0, 0) ? DragMode.Resize
              : _header.Contains(p) && !_btnAdd.Contains(p) && !_btnClose.Contains(p) ? DragMode.Move
              : DragMode.Click;
        SetCapture(Handle);
    }

    private void OnDrag()
    {
        var c = Cursor.Position;
        int dx = c.X - _dragStart.X, dy = c.Y - _dragStart.Y;
        if (_drag == DragMode.Move) MoveTo(new Point(_startBounds.X + dx, _startBounds.Y + dy));
        else if (_drag == DragMode.Resize)
        {
            // die gegenüberliegende Kante bleibt stehen
            var b = _startBounds;
            int w = Math.Max((int)(MinW * _s), b.Width + _edge.X * dx), h = Math.Max((int)(MinH * _s), b.Height + _edge.Y * dy);
            Note.Bounds = new Rectangle(_edge.X < 0 ? b.Right - w : b.X, _edge.Y < 0 ? b.Bottom - h : b.Y, w, h);
            Render();
        }
    }

    private void OnUp(Point p)
    {
        var mode = _drag;
        _drag = DragMode.None;
        ReleaseCapture();
        if (mode is DragMode.Move or DragMode.Resize) { _m.Changed(Note); return; }
        if (mode != DragMode.Click) return;
        // Klick nur, wenn Drücken und Loslassen auf demselben Bereich waren
        if (Math.Abs(p.X - _downAt.X) > 6 || Math.Abs(p.Y - _downAt.Y) > 6) return;
        if (_btnClose.Contains(p)) { _m.Delete(Note, ask: true); return; }
        if (_btnAdd.Contains(p)) { _m.AddNear(Note); return; }
        var link = _linkRects.FirstOrDefault(l => l.Rect.Contains(p));
        if (link.Path != null) { NotesManager.OpenLink(link.Path); return; }
        _m.Edit(this);
    }

    public Rectangle ScreenBounds => Note.Bounds;

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) DestroyHandle();
        _cache?.Dispose();
        _cache = null;
    }

    // ------------------------------------------------------------ Win32

    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
}
