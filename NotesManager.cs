using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>
/// Verwaltet die Notizen auf dem Desktop: Fenster anlegen/entfernen, bearbeiten, speichern.
/// Läuft komplett im UI-Thread. Unabhängig vom gewählten Hintergrund (auch beim Windows-Hintergrund).
/// </summary>
internal sealed class NotesManager : IDisposable
{
    private readonly List<StickyNote> _notes = NoteStore.Load();
    private readonly Dictionary<Guid, NoteWindow> _windows = new();
    private readonly Action _hideAll;
    private IntPtr _parent, _defView;
    private bool _enabled;
    private NoteEditForm? _editor;
    private ContextMenuStrip? _menu;

    public NotesManager(Action hideAll) { _hideAll = hideAll; }

    public int Count => _notes.Count;

    private static string? _iconFont;
    /// <summary>Symbolschrift: Windows 11 "Segoe Fluent Icons", sonst Windows 10 "Segoe MDL2 Assets".</summary>
    public static string IconFontName => _iconFont ??=
        FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    public void SetEnabled(bool on)
    {
        _enabled = on;
        Ensure();
    }

    /// <summary>Fenster passend zu den Notizen anlegen; nach Explorer-Neustart neu einbetten.</summary>
    public void Ensure()
    {
        if (!_enabled) { DestroyAll(); return; }
        var (parent, defView) = FindHost();
        if (parent == IntPtr.Zero) { DestroyAll(); Log.Write("Notizen: Desktop nicht gefunden"); return; }
        if (parent != _parent || _windows.Values.Any(w => !w.Alive)) { DestroyAll(); _parent = parent; }
        _defView = defView;

        foreach (var id in _windows.Keys.Where(id => _notes.All(n => n.Id != id)).ToList())
        {
            _windows[id].Dispose();
            _windows.Remove(id);
        }
        foreach (var n in _notes)
        {
            if (_windows.ContainsKey(n.Id)) continue;
            var w = new NoteWindow(this, n);
            if (w.Create(_parent, IntPtr.Zero /*oben, über den Symbolen*/)) _windows[n.Id] = w;
            else { Log.Write("Notiz-Fenster konnte nicht angelegt werden"); w.Dispose(); }
        }
    }

    /// <summary>Regelmäßig aufrufen: Notizen über den Symbolen halten.</summary>
    public void KeepAbove()
    {
        if (!_enabled) return;
        if (_parent != IntPtr.Zero && !Native.IsWindow(_parent)) { Ensure(); return; }
        foreach (var w in _windows.Values) w.KeepAbove(_defView);
    }

    /// <summary>Fenster mit den Desktop-Symbolen (SHELLDLL_DefView) und dessen Elternfenster.</summary>
    private static (IntPtr Parent, IntPtr DefView) FindHost()
    {
        IntPtr progman = Native.FindWindow("Progman", null);
        IntPtr defView = progman == IntPtr.Zero ? IntPtr.Zero : Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            // älteres Layout: Symbole in einem WorkerW-Fenster
            Native.EnumWindows((top, _) =>
            {
                var dv = Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero) { defView = dv; return false; }
                return true;
            }, IntPtr.Zero);
        }
        return defView == IntPtr.Zero ? (IntPtr.Zero, IntPtr.Zero) : (Native.GetParent(defView), defView);
    }

    private float Scale
    {
        get
        {
            try { return Math.Max(1f, GetDpiForWindow(_parent != IntPtr.Zero ? _parent : Native.FindWindow("Progman", null)) / 96f); }
            catch { return 1f; }
        }
    }

    // ------------------------------------------------------------ Anlegen, Ändern, Löschen

    /// <summary>Neue Notiz mit der linken oberen Ecke nahe <paramref name="screenPt"/> und gleich bearbeiten.</summary>
    public void AddAt(Point screenPt)
    {
        if (!_enabled) return;
        float s = Scale;
        var size = new Size((int)(240 * s), (int)(170 * s));
        var wa = Screen.FromPoint(screenPt).WorkingArea;
        var r = new Rectangle(screenPt.X - (int)(20 * s), screenPt.Y - (int)(12 * s), size.Width, size.Height);
        r.X = Math.Clamp(r.X, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - r.Width - 4));
        r.Y = Math.Clamp(r.Y, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - r.Height - 4));
        var n = new StickyNote { Bounds = r, Color = _lastColor };
        NoteFont.Copy(_lastFont, n);
        _notes.Add(n);
        Save();
        Ensure();
        if (_windows.TryGetValue(n.Id, out var w)) Edit(w);
    }

    /// <summary>Aus dem Tray: oben rechts auf dem Hauptbildschirm, versetzt neben vorhandene.</summary>
    public void AddDefault()
    {
        var wa = Screen.PrimaryScreen!.WorkingArea;
        float s = Scale;
        var p = new Point(wa.Right - (int)(280 * s), wa.Top + (int)(40 * s));
        for (int i = 0; i < 20 && _notes.Any(n => Math.Abs(n.X - (p.X - (int)(20 * s))) < 10 && Math.Abs(n.Y - (p.Y - (int)(12 * s))) < 10); i++)
            p.Offset((int)(-24 * s), (int)(24 * s));
        AddAt(p);
    }

    public void AddNear(StickyNote n)
    {
        float s = Scale;
        AddAt(new Point(n.X + n.W + (int)(36 * s), n.Y + (int)(12 * s)));
    }

    private int _lastColor = NoteColors.Yellow;
    private readonly StickyNote _lastFont = new();   // zuletzt benutzte Schrift, für neue Notizen

    public void Changed(StickyNote n) => Save();

    public void Delete(StickyNote n, bool ask)
    {
        if (ask && !n.IsEmpty &&
            MessageBox.Show("Diese Notiz löschen?\n\n" + Shorten(n.Text), "Notiz löschen",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        _notes.RemoveAll(x => x.Id == n.Id);
        if (_windows.Remove(n.Id, out var w)) w.Dispose();
        Save();
    }

    public void DeleteAll()
    {
        if (_notes.Count == 0) return;
        if (MessageBox.Show($"Alle {_notes.Count} Notizen löschen?", "Notizen löschen", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _editor?.Close();
        _notes.Clear();
        DestroyAll();
        Save();
        Ensure();
    }

    private static string Shorten(string s) => s.Length > 120 ? s[..120] + " …" : s;

    private void Save() => NoteStore.Save(_notes);

    public void Edit(NoteWindow w)
    {
        _editor?.Close();
        var n = w.Note;
        w.Show(false);
        var f = new NoteEditForm(n, Scale);
        f.FormClosed += (_, _) =>
        {
            if (_editor == f) _editor = null;
            _lastColor = n.Color;
            NoteFont.Copy(n, _lastFont);
            if (n.IsEmpty) { Delete(n, ask: false); return; }   // leer gelassen: wieder weg
            Save();
            if (_windows.TryGetValue(n.Id, out var win)) { win.Render(); win.Show(true); }
        };
        _editor = f;
        f.Show();
    }

    /// <summary>
    /// Menü "Schrift" einer Notiz: Schriftart, Stil, Größe (Stufen, größer/kleiner) und Farbe (Auswahl, eigene Farbe).
    /// <paramref name="changed"/> wird nach jeder Änderung aufgerufen. Für Rechtsklick-Menü und Bearbeiten-Fenster.
    /// </summary>
    public static ToolStripMenuItem FontMenu(StickyNote n, Action changed, Func<Color, Color?>? pickColor = null,
        Func<StickyNote, bool>? pickFont = null)
    {
        var font = new ToolStripMenuItem("Schrift");
        void Dialog() { if (pickFont != null ? pickFont(n) : NoteFont.Pick(n, null)) changed(); }
        var family = new ToolStripMenuItem("Schriftart");
        foreach (var name in NoteFont.Names)
            family.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => { n.FontName = name; changed(); })
                { Checked = n.FontName == name, Font = new Font(name, 10f) });
        family.DropDownItems.Add(new ToolStripSeparator());
        bool other = !NoteFont.Names.Contains(n.FontName);
        family.DropDownItems.Add(new ToolStripMenuItem(other ? $"Andere ({n.FontName})…" : "Andere…", null, (_, _) => Dialog()) { Checked = other });
        var styles = new ToolStripMenuItem("Stil");
        foreach (var (name, style, keys) in NoteFont.Styles)
            styles.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => { NoteFont.Toggle(n, style); changed(); })
                { Checked = n.FontStyle.HasFlag(style), ShortcutKeyDisplayString = keys, Font = new Font("Segoe UI", 9f, style) });
        var size = new ToolStripMenuItem("Größe");
        size.DropDownItems.Add(new ToolStripMenuItem("Größer   (Strg + Plus)", null, (_, _) => { n.FontSize = NoteFont.Step(n.FontSize, +1); changed(); }));
        size.DropDownItems.Add(new ToolStripMenuItem("Kleiner   (Strg + Minus)", null, (_, _) => { n.FontSize = NoteFont.Step(n.FontSize, -1); changed(); }));
        size.DropDownItems.Add(new ToolStripSeparator());
        foreach (var (name, px) in NoteFont.Sizes)
        {
            int p = px;
            size.DropDownItems.Add(new ToolStripMenuItem($"{name} ({p})", null, (_, _) => { n.FontSize = p; changed(); })
                { Checked = n.FontSize == p });
        }
        var color = new ToolStripMenuItem("Farbe");
        foreach (var (name, argb) in NoteFont.Colors)
        {
            int c = argb;
            var sw = new Bitmap(14, 14);
            using (var g = Graphics.FromImage(sw)) { g.Clear(Color.FromArgb(c)); g.DrawRectangle(Pens.Gray, 0, 0, 13, 13); }
            color.DropDownItems.Add(new ToolStripMenuItem(name, sw, (_, _) => { n.TextColor = c; changed(); })
                { Checked = n.TextColor == c });
        }
        color.DropDownItems.Add(new ToolStripSeparator());
        color.DropDownItems.Add(new ToolStripMenuItem("Eigene Farbe…", null, (_, _) =>
        {
            var picked = pickColor != null ? pickColor(Color.FromArgb(n.TextColor)) : PickColor(Color.FromArgb(n.TextColor));
            if (picked is not { } pc) return;
            // reines Magenta ist der Farbschlüssel der Notiz-Fenster (wäre durchsichtig)
            if (pc.R == 255 && pc.G == 0 && pc.B == 255) pc = Color.FromArgb(254, 0, 254);
            n.TextColor = Color.FromArgb(255, pc).ToArgb();
            changed();
        }) { Checked = NoteFont.Colors.All(x => x.Argb != n.TextColor) });
        size.DropDownItems.Add(new ToolStripSeparator());
        size.DropDownItems.Add(new ToolStripMenuItem(NoteFont.Sizes.Any(x => x.Size == n.FontSize) ? "Andere…" : $"Andere ({n.FontSize})…", null, (_, _) => Dialog())
            { Checked = NoteFont.Sizes.All(x => x.Size != n.FontSize) });
        font.DropDownItems.Add(family);
        font.DropDownItems.Add(styles);
        font.DropDownItems.Add(size);
        font.DropDownItems.Add(color);
        return font;
    }

    public static Color? PickColor(Color current)
    {
        using var d = new ColorDialog { Color = current, FullOpen = true, AnyColor = true };
        return d.ShowDialog() == DialogResult.OK ? d.Color : null;
    }

    public void ShowNoteMenu(NoteWindow w, Point pt)
    {
        _menu?.Dispose();
        var m = new ContextMenuStrip();
        m.Items.Add("Bearbeiten", null, (_, _) => Edit(w));
        var colors = new ToolStripMenuItem("Farbe");
        for (int i = 0; i < NoteColors.All.Length; i++)
        {
            int c = NoteColors.All[i];
            var sw = new Bitmap(14, 14);
            using (var g = Graphics.FromImage(sw)) { g.Clear(Color.FromArgb(c)); g.DrawRectangle(Pens.Gray, 0, 0, 13, 13); }
            colors.DropDownItems.Add(new ToolStripMenuItem(NoteColors.Names[i], sw, (_, _) =>
            {
                w.Note.Color = _lastColor = c;
                w.Render();
                Save();
            }) { Checked = w.Note.Color == c });
        }
        m.Items.Add(colors);
        m.Items.Add(FontMenu(w.Note, () =>
        {
            NoteFont.Copy(w.Note, _lastFont);
            w.Render();
            Save();
        }));
        // Absatz: gilt hier für den ganzen Text; einzelne Absätze im Bearbeiten-Fenster
        var para = new ToolStripMenuItem("Absatz") { Enabled = w.Note.Text.Length > 0 };
        var ps = NoteFormat.Paragraphs(w.Note);
        foreach (var (name, al) in new[] { ("Linksbündig", HorizontalAlignment.Left), ("Zentriert", HorizontalAlignment.Center), ("Rechtsbündig", HorizontalAlignment.Right) })
            para.DropDownItems.Add(new ToolStripMenuItem(name, null, (_, _) => { NoteFormat.SetAll(w.Note, al, null); w.Render(); Save(); })
                { Checked = ps.All(p => p.Align == al) });
        bool bullets = ps.All(p => p.Bullet);
        para.DropDownItems.Add(new ToolStripSeparator());
        para.DropDownItems.Add(new ToolStripMenuItem("Aufzählung", null, (_, _) => { NoteFormat.SetAll(w.Note, null, !bullets); w.Render(); Save(); })
            { Checked = bullets });
        m.Items.Add(para);
        m.Items.Add("Neue Notiz daneben", null, (_, _) => AddNear(w.Note));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Löschen", null, (_, _) => Delete(w.Note, ask: true));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Alle Notizen ausblenden", null, (_, _) => _hideAll());
        _menu = m;
        m.Show(pt);
    }

    public static void OpenLink(string path)
    {
        try
        {
            if (File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else
                MessageBox.Show("Nicht gefunden:\n" + path, "Notiz", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Konnte nicht geöffnet werden:\n" + path + "\n\n" + ex.Message, "Notiz", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>
    /// Freie Stelle auf dem Desktop (kein Symbol)? Über die Bedienungshilfen-Schnittstelle: Symbole sind
    /// Listeneinträge, die freie Fläche ist die Liste selbst.
    /// </summary>
    public static bool IsFreeDesktopSpot(Point p)
    {
        try
        {
            if (AccessibleObjectFromPoint(new Native.POINT { X = p.X, Y = p.Y }, out var acc, out var child) != 0 || acc == null) return false;
            object role = acc.get_accRole(child);
            return Convert.ToInt32(role) != 34;   // ROLE_SYSTEM_LISTITEM = Desktop-Symbol
        }
        catch { return false; }
    }

    private void DestroyAll()
    {
        foreach (var w in _windows.Values) w.Dispose();
        _windows.Clear();
    }

    public void Dispose()
    {
        _editor?.Close();
        _menu?.Dispose();
        DestroyAll();
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromPoint(Native.POINT pt,
        [MarshalAs(UnmanagedType.Interface)] out Accessibility.IAccessible acc, out object child);
}
