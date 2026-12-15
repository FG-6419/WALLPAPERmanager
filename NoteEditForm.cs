namespace WALLPAPERmanager;

/// <summary>
/// Bearbeiten einer Notiz: liegt genau über dem Zettel auf dem Desktop und sieht aus wie er.
/// Text tippen, Farbe wählen, Dateien/Ordner verknüpfen (Knopf oder hineinziehen).
/// Schließt sich beim Klick daneben oder mit Esc und speichert dabei.
/// </summary>
internal sealed class NoteEditForm : Form
{
    private readonly StickyNote _note;
    private readonly TextBox _text;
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
        // Schrift: Größe und Farbe (Menü wird bei jedem Öffnen neu gebaut, damit die Häkchen stimmen)
        var btnFont = IconButton("Aa", "Schrift: Größe und Farbe (Strg + Plus / Minus)",
            new Font("Segoe UI Semibold", 11f * scale, GraphicsUnit.Pixel), hh);
        btnFont.Dock = DockStyle.Right;
        btnFont.Width = (int)(hh * 1.35f);   // zwei Buchstaben
        btnFont.Click += (_, _) =>
        {
            _fontMenu?.Dispose();
            _fontMenu = new ContextMenuStrip();
            var fm = NotesManager.FontMenu(_note, ApplyFont, PickColorHere);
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
        _header.Controls.Add(btnFont);
        _header.Controls.Add(btnLink);
        _header.Controls.Add(btnDone);

        _links = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                                       AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding((int)(6 * scale), 0, 0, (int)(4 * scale)) };

        _text = new TextBox
        {
            Multiline = true, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, AcceptsReturn = true, AcceptsTab = false,
            BackColor = BackColor, Font = new Font("Segoe UI", NoteFont.Clamp(note.FontSize) * scale, GraphicsUnit.Pixel), Text = note.Text,
            ForeColor = Color.FromArgb(note.TextColor),
            ScrollBars = ScrollBars.None, AllowDrop = true,
        };
        var textHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding((int)(8 * scale), (int)(5 * scale), (int)(6 * scale), (int)(4 * scale)) };
        textHost.Controls.Add(_text);

        Controls.Add(textHost);
        Controls.Add(_links);
        Controls.Add(_header);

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

    /// <summary>Schriftgröße/-farbe der Notiz auf das Textfeld übertragen.</summary>
    private void ApplyFont()
    {
        var old = _text.Font;
        _text.Font = new Font("Segoe UI", NoteFont.Clamp(_note.FontSize) * _scale, GraphicsUnit.Pixel);
        old.Dispose();
        _text.ForeColor = Color.FromArgb(_note.TextColor);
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
        _header.BackColor = NoteColors.Header(c);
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
            _note.Text = _text.Text.TrimEnd();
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
