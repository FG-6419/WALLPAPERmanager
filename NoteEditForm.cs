using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>
/// Bearbeiten einer Notiz: liegt genau über dem Zettel auf dem Desktop und sieht aus wie er.
/// Text tippen, Farbe wählen, Dateien/Ordner verknüpfen (Knopf oder hineinziehen).
/// Schließt sich beim Klick daneben oder mit Esc und speichert dabei.
/// </summary>
internal sealed class NoteEditForm : Form
{
    private readonly StickyNote _note;
    private readonly NoteTextBox _text;
    private readonly FlowLayoutPanel _links;
    private readonly Panel _header;
    private bool _dialogOpen;
    private bool _closing;

    public NoteEditForm(StickyNote note, float scale)
    {
        _note = note;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = note.Bounds;
        BackColor = Color.FromArgb(note.Color);
        AllowDrop = true;
        int hh = (int)(24 * scale);
        var iconFont = new Font(NotesManager.IconFontName, 11f * scale, GraphicsUnit.Pixel);

        _header = new Panel { Dock = DockStyle.Top, Height = hh, BackColor = NoteColors.Header(note.Color) };
        // rechts: Fertig, Verknüpfen; links: Farben
        var btnDone = IconButton("", "Fertig (Esc)", iconFont, hh);
        btnDone.Dock = DockStyle.Right;
        btnDone.Click += (_, _) => Close();
        var btnLink = IconButton("", "Datei oder Ordner verknüpfen", iconFont, hh);
        btnLink.Dock = DockStyle.Right;
        var linkMenu = new ContextMenuStrip();
        linkMenu.Items.Add("Datei verknüpfen…", null, (_, _) => PickFile());
        linkMenu.Items.Add("Ordner verknüpfen…", null, (_, _) => PickFolder());
        btnLink.Click += (_, _) => linkMenu.Show(btnLink, new Point(0, btnLink.Height));
        // Schrift: Art, Stil, Größe und Farbe (Menü wird bei jedem Öffnen neu gebaut, damit die Häkchen stimmen)
        var btnFont = IconButton("Aa", "Schrift: Art, Stil, Größe und Farbe",
            new Font("Segoe UI Semibold", 11f * scale, GraphicsUnit.Pixel), hh);
        btnFont.Dock = DockStyle.Left;
        btnFont.Width = (int)(hh * 1.35f);   // zwei Buchstaben
        btnFont.Click += (_, _) =>
        {
            _fontMenu?.Dispose();
            _fontMenu = new ContextMenuStrip();
            var fm = NotesManager.FontMenu(_note, ApplyFont, PickColorHere, PickFontHere);
            foreach (ToolStripItem it in fm.DropDownItems.Cast<ToolStripItem>().ToList()) _fontMenu.Items.Add(it);
            _fontMenu.Show(btnFont, new Point(0, btnFont.Height));
        };
        var colors = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding((int)(4 * scale), (int)(5 * scale), 0, 0), BackColor = Color.Transparent };
        var tip = new ToolTip();
        for (int i = 0; i < NoteColors.All.Length; i++)
        {
            int c = NoteColors.All[i];
            int d = (int)(13 * scale);
            var sw = new Panel { Width = d, Height = d, Margin = new Padding(0, 0, (int)(4 * scale), 0), BackColor = Color.FromArgb(c), Cursor = Cursors.Hand };
            sw.Paint += (_, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.Clear(_header.BackColor);
                using var br = new SolidBrush(Color.FromArgb(c));
                e.Graphics.FillEllipse(br, 0, 0, d - 1, d - 1);
                using var pen = new Pen(_note.Color == c ? Color.FromArgb(160, 0, 0, 0) : Color.FromArgb(60, 0, 0, 0), _note.Color == c ? 2 : 1);
                e.Graphics.DrawEllipse(pen, 1, 1, d - 3, d - 3);
            };
            sw.Click += (_, _) => SetColor(c);
            tip.SetToolTip(sw, NoteColors.Names[i]);
            colors.Controls.Add(sw);
        }
        _header.Controls.Add(colors);
        _header.Controls.Add(btnLink);
        _header.Controls.Add(btnDone);

        _links = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                                       AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding((int)(6 * scale), 0, 0, (int)(4 * scale)) };

        _text = new NoteTextBox
        {
            Multiline = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, AcceptsTab = false, DetectUrls = false,
            HideSelection = false,
            BackColor = BackColor, Font = NoteFont.Create(note, scale), Text = note.Text,
            ForeColor = Color.FromArgb(note.TextColor),
            ScrollBars = RichTextBoxScrollBars.Vertical, AllowDrop = true,
        };
        var textHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding((int)(8 * scale), (int)(5 * scale), (int)(6 * scale), (int)(4 * scale)) };
        textHost.Controls.Add(_text);

        Controls.Add(textHost);
        Controls.Add(_links);
        Controls.Add(_header);
        BuildFormatBar(btnFont, scale, hh);

        foreach (Control c in new Control[] { this, _text })
        {
            c.DragEnter += (_, e) => { if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) e.Effect = DragDropEffects.Link | DragDropEffects.Copy; };
            c.DragDrop += (_, e) => { if (e.Data?.GetData(DataFormats.FileDrop) is string[] files) foreach (var f in files) AddLink(f); };
        }

        RebuildLinks();
        Shown += (_, _) => { Activate(); _text.Focus(); _text.SelectionStart = _text.TextLength; };
        Deactivate += (_, _) => { if (!_dialogOpen && !linkMenu.Visible && _fontMenu?.Visible != true) BeginInvoke(new Action(Close)); };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { e.Handled = true; Close(); }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode is Keys.L or Keys.E or Keys.R)
            {
                SetAlign(e.KeyCode == Keys.L ? HorizontalAlignment.Left : e.KeyCode == Keys.E ? HorizontalAlignment.Center : HorizontalAlignment.Right);
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.Control && !e.Alt && e.Shift && e.KeyCode == Keys.L)
            {
                ToggleBullet();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.Control && !e.Alt && !e.Shift && e.KeyCode is Keys.B or Keys.I or Keys.U)
            {
                NoteFont.Toggle(_note, e.KeyCode == Keys.B ? FontStyle.Bold : e.KeyCode == Keys.I ? FontStyle.Italic : FontStyle.Underline);
                ApplyFont();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode is Keys.Oemplus or Keys.Add)
            {
                _note.FontSize = NoteFont.Step(_note.FontSize, +1); ApplyFont();
                e.Handled = e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode is Keys.OemMinus or Keys.Subtract)
            {
                _note.FontSize = NoteFont.Step(_note.FontSize, -1); ApplyFont();
                e.Handled = e.SuppressKeyPress = true;
            }
        };
        _scale = scale;
    }

    private readonly float _scale;
    private ContextMenuStrip? _fontMenu;

    // ------------------------------------------------------------ Formatleiste (unterhalb des Zettels)

    private Panel _bar = null!;
    private Button _btnLeft = null!, _btnCenter = null!, _btnRight = null!, _btnBullet = null!;
    private int _barH;
    private Point _gripStart;
    private Size _gripSize;

    /// <summary>
    /// Leiste mit Schrift, Ausrichtung, Aufzählung und Größengriff. Sie hängt unten am Zettel an, damit der Text
    /// beim Bearbeiten an derselben Stelle steht wie auf dem Desktop.
    /// </summary>
    private void BuildFormatBar(Button btnFont, float scale, int hh)
    {
        _barH = hh;
        var icons = new Font(NotesManager.IconFontName, 13f * scale, GraphicsUnit.Pixel);
        Button Format(string glyph, string tip, Action click)
        {
            var b = IconButton(glyph, tip, icons, hh);
            b.Dock = DockStyle.Left;
            b.Click += (_, _) => { click(); _text.Focus(); };
            return b;
        }
        _btnLeft = Format("\uE8E4", "Linksbündig (Strg + L)", () => SetAlign(HorizontalAlignment.Left));
        _btnCenter = Format("\uE8E3", "Zentriert (Strg + E)", () => SetAlign(HorizontalAlignment.Center));
        _btnRight = Format("\uE8E2", "Rechtsbündig (Strg + R)", () => SetAlign(HorizontalAlignment.Right));
        _btnBullet = Format("\uE8FD", "Aufzählung (Strg + Umschalt + L)", ToggleBullet);

        var grip = new Panel { Dock = DockStyle.Right, Width = hh, Cursor = Cursors.SizeNWSE, BackColor = Color.Transparent };
        new ToolTip().SetToolTip(grip, "Ziehen: Größe der Notiz ändern");
        grip.Paint += (_, e) =>
        {
            using var pen = new Pen(Color.FromArgb(120, 0, 0, 0), Math.Max(1, scale));
            for (int k = 1; k <= 3; k++)
            {
                int o = (int)(k * 4 * scale);
                e.Graphics.DrawLine(pen, grip.Width - 3 - o, grip.Height - 3, grip.Width - 3, grip.Height - 3 - o);
            }
        };
        grip.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { _gripStart = Cursor.Position; _gripSize = new Size(_note.W, _note.H); } };
        grip.MouseMove += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            var c = Cursor.Position;
            ResizeNote(_gripSize.Width + c.X - _gripStart.X, _gripSize.Height + c.Y - _gripStart.Y);
        };
        grip.MouseUp += (_, _) => _text.Focus();

        _bar = new Panel { Dock = DockStyle.Bottom, Height = hh, BackColor = NoteColors.Header(_note.Color) };
        // zuletzt hinzugefügt = ganz links
        foreach (var b in new Control[] { grip, _btnBullet, _btnRight, _btnCenter, _btnLeft, btnFont }) _bar.Controls.Add(b);
        Controls.Add(_bar);

        ApplyBounds(scale);
        // am unteren Bildschirmrand: so weit hochrücken, dass die Leiste sichtbar ist
        var wa = Screen.FromRectangle(_note.Bounds).WorkingArea;
        if (Bottom > wa.Bottom) Top = Math.Max(wa.Top, wa.Bottom - Height);
        _text.SelectionChanged += (_, _) => UpdateFormatButtons();
    }

    /// <summary>Fenster = Zettel + Leiste, mindestens so breit, dass alle Knöpfe Platz haben.</summary>
    private void ApplyBounds(float scale) => Size = new Size(Math.Max(_note.W, (int)(165 * scale)), _note.H + _barH);

    private void ResizeNote(int w, int h)
    {
        _note.W = Math.Max((int)(NoteWindow.MinW * _scale), w);
        _note.H = Math.Max((int)(NoteWindow.MinH * _scale), h);
        ApplyBounds(_scale);
        Update();
    }

    private void SetAlign(HorizontalAlignment a) { _text.SelectionAlignment = a; UpdateFormatButtons(); }

    private void ToggleBullet()
    {
        _text.BulletIndent = BulletIndentPx;
        _text.SelectionBullet = !_text.SelectionBullet;
        UpdateFormatButtons();
    }

    private int BulletIndentPx => Math.Max(8, (int)(NoteFont.Clamp(_note.FontSize) * _scale * 1.1f));

    private void UpdateFormatButtons()
    {
        if (_loading) return;
        var a = _text.SelectionAlignment;
        bool bullet = _text.SelectionBullet;
        foreach (var (b, on) in new[] { (_btnLeft, a == HorizontalAlignment.Left), (_btnCenter, a == HorizontalAlignment.Center),
                                        (_btnRight, a == HorizontalAlignment.Right), (_btnBullet, bullet) })
            b.BackColor = on ? Color.FromArgb(50, 0, 0, 0) : Color.Transparent;
    }

    private bool _loading;

    /// <summary>Gespeicherte Absatzformate setzen (das Textfeld braucht dafür sein Fenster).</summary>
    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        _loading = true;
        _text.BulletIndent = BulletIndentPx;
        int start = 0;
        foreach (var p in NoteFormat.Paragraphs(_note))
        {
            _text.Select(start, 0);
            _text.SelectionAlignment = p.Align;
            _text.SelectionBullet = p.Bullet;
            start += p.Text.Length + 1;
        }
        _text.Select(_text.TextLength, 0);
        _text.ClearUndo();
        _loading = false;
        UpdateFormatButtons();
    }

    /// <summary>Text und Absatzformate in die Notiz übernehmen; leere Zeilen am Ende fallen weg.</summary>
    private void SaveText()
    {
        _loading = true;
        string text = _text.Text.Replace("\r\n", "\n").TrimEnd();
        var format = new System.Text.StringBuilder();
        int start = 0;
        foreach (var line in text.Split('\n'))
        {
            _text.Select(start, 0);
            format.Append(NoteFormat.Encode(_text.SelectionAlignment, _text.SelectionBullet));
            start += line.Length + 1;
        }
        _note.Text = text.Replace("\n", "\r\n");
        _note.Format = format.ToString();
    }

    /// <summary>
    /// Textfeld mit Absatzformaten. Eingefügt wird immer nur reiner Text, und die eingebauten Tastenkürzel für
    /// Formate, die eine Notiz nicht speichert (Blocksatz, Zeilenabstand …), sind abgeschaltet.
    /// </summary>
    private sealed class NoteTextBox : RichTextBox
    {
        protected override bool ProcessCmdKey(ref Message m, Keys keyData)
        {
            if (keyData is (Keys.Control | Keys.V) or (Keys.Shift | Keys.Insert))
            {
                try { if (Clipboard.ContainsText()) SelectedText = Clipboard.GetText(); }
                catch (ExternalException) { }   // Zwischenablage gerade belegt
                return true;
            }
            if ((keyData & Keys.Control) != 0 && (keyData & Keys.Alt) == 0
                && (keyData & Keys.KeyCode) is Keys.J or Keys.D1 or Keys.D2 or Keys.D5)
                return true;
            return base.ProcessCmdKey(ref m, keyData);
        }

        protected override void WndProc(ref Message m)
        {
            // Strg + Mausrad würde nur die Anzeige zoomen, nicht die gespeicherte Schriftgröße ändern
            if (m.Msg == 0x020A && (ModifierKeys & Keys.Control) != 0) return;
            base.WndProc(ref m);
        }
    }

    /// <summary>Schrift und Farbe der Notiz auf das Textfeld übertragen.</summary>
    private void ApplyFont()
    {
        var old = _text.Font;
        _text.Font = NoteFont.Create(_note, _scale);
        old.Dispose();
        _text.ForeColor = Color.FromArgb(_note.TextColor);
        _text.BulletIndent = BulletIndentPx;
        _text.Focus();
    }

    /// <summary>Farbauswahl, ohne dass sich das Bearbeiten-Fenster dabei schließt.</summary>
    private Color? PickColorHere(Color current)
    {
        _dialogOpen = true;
        try
        {
            using var d = new ColorDialog { Color = current, FullOpen = true, AnyColor = true };
            return d.ShowDialog(this) == DialogResult.OK ? d.Color : null;
        }
        finally { _dialogOpen = false; Activate(); }
    }

    private bool PickFontHere(StickyNote n)
    {
        _dialogOpen = true;
        try { return NoteFont.Pick(n, this); }
        finally { _dialogOpen = false; Activate(); }
    }

    private static Button IconButton(string glyph, string tip, Font font, int size)
    {
        var b = new Button { Text = glyph, Font = font, Width = size, Height = size, FlatStyle = FlatStyle.Flat, TabStop = false,
                             ForeColor = Color.FromArgb(150, 0, 0, 0), Cursor = Cursors.Hand, BackColor = Color.Transparent };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = Color.FromArgb(40, 0, 0, 0);
        new ToolTip().SetToolTip(b, tip);
        return b;
    }

    private void SetColor(int c)
    {
        _note.Color = c;
        BackColor = _text.BackColor = Color.FromArgb(c);
        _header.BackColor = _bar.BackColor = NoteColors.Header(c);
        foreach (Control ctl in _header.Controls) ctl.Invalidate(true);
        _text.Focus();
    }

    private void PickFile()
    {
        _dialogOpen = true;
        try
        {
            using var d = new OpenFileDialog { Title = "Datei verknüpfen", Multiselect = true };
            if (d.ShowDialog(this) == DialogResult.OK) foreach (var f in d.FileNames) AddLink(f);
        }
        finally { _dialogOpen = false; Activate(); _text.Focus(); }
    }

    private void PickFolder()
    {
        _dialogOpen = true;
        try
        {
            using var d = new FolderBrowserDialog { Description = "Ordner verknüpfen", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) == DialogResult.OK) AddLink(d.SelectedPath);
        }
        finally { _dialogOpen = false; Activate(); _text.Focus(); }
    }

    private void AddLink(string path)
    {
        if (_note.Links.Any(l => string.Equals(l, path, StringComparison.OrdinalIgnoreCase))) return;
        _note.Links.Add(path);
        RebuildLinks();
    }

    private void RebuildLinks()
    {
        _links.SuspendLayout();
        _links.Controls.Clear();
        foreach (var path in _note.Links.ToList())
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            string name = Path.GetFileName(path.TrimEnd('\\', '/'));
            var lnk = new LinkLabel { Text = string.IsNullOrEmpty(name) ? path : name, AutoSize = true, Margin = new Padding(0, 3, 0, 0),
                                      MaximumSize = new Size(Math.Max(60, Width - 50), 0), AutoEllipsis = true };
            new ToolTip().SetToolTip(lnk, path);
            lnk.LinkClicked += (_, _) => NotesManager.OpenLink(path);
            var del = new Button { Text = "", Font = new Font(NotesManager.IconFontName, 8f), Width = 20, Height = 20, FlatStyle = FlatStyle.Flat,
                                   TabStop = false, Cursor = Cursors.Hand, ForeColor = Color.FromArgb(120, 0, 0, 0), Margin = new Padding(2, 1, 0, 0) };
            del.FlatAppearance.BorderSize = 0;
            new ToolTip().SetToolTip(del, "Verknüpfung entfernen");
            del.Click += (_, _) => { _note.Links.Remove(path); RebuildLinks(); _text.Focus(); };
            row.Controls.Add(lnk);
            row.Controls.Add(del);
            _links.Controls.Add(row);
        }
        _links.ResumeLayout();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closing)
        {
            _closing = true;
            SaveText();
        }
        base.OnFormClosing(e);
    }

    // kein Aktivierungsrahmen/Schatten nötig; aber in Alt+Tab nicht zeigen
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
            return cp;
        }
    }
}
