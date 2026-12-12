namespace WALLPAPERmanager;

/// <summary>
/// Editor für die Pinwand. Änderungen erscheinen (abschaltbar) sofort live auf dem Desktop;
/// "Abbrechen" stellt den vorherigen Stand wieder her.
/// </summary>
internal sealed class PinboardEditor : Form
{
    private readonly Size _screen;
    private readonly Action<PinboardLayout> _preview;
    private readonly PinboardLayout _original;
    private readonly PinboardCanvas _canvas;
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 150 };
    private readonly Random _rnd = new();

    // Eigenschaften des ausgewählten Elements
    private readonly Label _lblSource = new() { AutoSize = false, Height = 54, Dock = DockStyle.Top };
    private readonly CheckBox _chkFrame = new() { Text = "Weißer Rahmen", AutoSize = true };
    private readonly CheckBox _chkShadow = new() { Text = "Schatten", AutoSize = true };
    private readonly CheckBox _chkSound = new() { Text = "Ton (wenn Ton an)", AutoSize = true };
    private readonly CheckBox _chkShuffle = new() { Text = "Ordner zufällig", AutoSize = true };
    private readonly ComboBox _cmbFit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170 };
    private readonly NumericUpDown _numRotation = new() { Minimum = -180, Maximum = 180, DecimalPlaces = 1, Increment = 1, Width = 80 };
    private readonly NumericUpDown _numSeconds = new() { Minimum = 1, Maximum = 3600, Width = 80 };
    private readonly Panel _props = new() { Dock = DockStyle.Right, Width = 230, Padding = new Padding(10) };
    private readonly CheckBox _chkLive = new() { Text = "Live auf dem Desktop anzeigen", Checked = true, AutoSize = true };
    private bool _updatingProps;

    public PinboardLayout Result => _canvas.Board;

    public PinboardEditor(PinboardLayout layout, Size screen, Action<PinboardLayout> preview)
    {
        _screen = screen;
        _preview = preview;
        _original = layout.Clone();

        Text = $"Pinwand bearbeiten – WALLPAPERmanager {AppVersion.Display}";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1280, 820);
        MinimumSize = new Size(900, 560);
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;

        _canvas = new PinboardCanvas(screen, layout.Clone()) { Dock = DockStyle.Fill };
        _canvas.LayoutChanged += OnLayoutChanged;
        _canvas.SelectionChanged += UpdateProps;
        _canvas.FilesDropped += (files, at) => AddSources(files, at);

        Controls.Add(_canvas);
        Controls.Add(BuildProps());
        Controls.Add(BuildBottom());
        Controls.Add(BuildToolbar());

        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); if (_chkLive.Checked) _preview(_canvas.Board.Clone()); };
        UpdateProps();
    }

    // ------------------------------------------------------------ Aufbau

    private ToolStrip BuildToolbar()
    {
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2), ImageScalingSize = new Size(16, 16) };
        ts.Items.Add(Btn("Videos/Bilder hinzufügen…", (_, _) => AddFiles()));
        ts.Items.Add(Btn("Ordner hinzufügen…", (_, _) => AddFolder()));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Btn("Duplizieren", (_, _) => Duplicate()));
        ts.Items.Add(Btn("Entfernen", (_, _) => RemoveSelected()));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Btn("Nach vorn", (_, _) => MoveLayer(+1)));
        ts.Items.Add(Btn("Nach hinten", (_, _) => MoveLayer(-1)));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Btn("Zufällig neigen", (_, _) => RandomTilt()));
        ts.Items.Add(Btn("Gerade ausrichten", (_, _) => Straighten()));
        ts.Items.Add(Btn("Seitenverhältnis wie Inhalt", (_, _) => MatchAspect()));
        ts.Items.Add(Btn("Alles entfernen", (_, _) => ClearAll()));
        ts.Items.Add(new ToolStripSeparator());
        var bg = new ToolStripDropDownButton("Hintergrund") { DisplayStyle = ToolStripItemDisplayStyle.Text };
        bg.DropDownItems.Add("Farbe…", null, (_, _) => ChooseBackgroundColor());
        bg.DropDownItems.Add("Bild…", null, (_, _) => ChooseBackgroundImage());
        bg.DropDownItems.Add("Kein Bild", null, (_, _) => { _canvas.Board.BackgroundImage = null; _canvas.NotifyChanged(); });
        ts.Items.Add(bg);
        return ts;

        static ToolStripButton Btn(string text, EventHandler click) => new(text, null, click) { DisplayStyle = ToolStripItemDisplayStyle.Text };
    }

    private Control BuildProps()
    {
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        _cmbFit.Items.AddRange(new object[] { "Füllen (zuschneiden)", "Einpassen (ganz zeigen)" });

        flow.Controls.Add(Caption("Ausgewähltes Element"));
        flow.Controls.Add(_lblSource);
        _lblSource.Width = 190;
        flow.Controls.Add(_chkFrame);
        flow.Controls.Add(_chkShadow);
        flow.Controls.Add(_chkSound);
        flow.Controls.Add(Caption("Inhalt"));
        flow.Controls.Add(_cmbFit);
        flow.Controls.Add(Caption("Drehung (Grad)"));
        flow.Controls.Add(_numRotation);
        flow.Controls.Add(Caption("Ordner"));
        flow.Controls.Add(_chkShuffle);
        flow.Controls.Add(new Label { Text = "Bilder anzeigen (Sekunden):", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        flow.Controls.Add(_numSeconds);
        flow.Controls.Add(Caption("Bedienung"));
        flow.Controls.Add(new Label
        {
            AutoSize = false, Width = 190, Height = 230, ForeColor = SystemColors.GrayText,
            Text = "• Ziehen: verschieben\n• Ecken: Größe (Umschalt = frei)\n• Kanten: Breite/Höhe\n• Runder Griff: drehen (Umschalt = 15°)\n" +
                   "• Mausrad: Größe, Strg+Mausrad: drehen\n• Pfeiltasten: fein verschieben\n• Entf: entfernen, Strg+D: duplizieren\n" +
                   "• Bild auf/ab: Ebene nach vorn/hinten\n• Dateien aus dem Explorer hierher ziehen",
        });

        _chkFrame.CheckedChanged += (_, _) => Edit(i => i.Frame = _chkFrame.Checked);
        _chkShadow.CheckedChanged += (_, _) => Edit(i => i.Shadow = _chkShadow.Checked);
        _chkSound.CheckedChanged += (_, _) => Edit(i => i.Sound = _chkSound.Checked);
        _chkShuffle.CheckedChanged += (_, _) => Edit(i => i.Shuffle = _chkShuffle.Checked);
        _cmbFit.SelectedIndexChanged += (_, _) => Edit(i => i.Fit = _cmbFit.SelectedIndex == 1 ? PinFit.Fit : PinFit.Fill);
        _numRotation.ValueChanged += (_, _) => Edit(i => i.Rotation = (double)_numRotation.Value);
        _numSeconds.ValueChanged += (_, _) => Edit(i => i.ImageSeconds = (int)_numSeconds.Value);

        _props.Controls.Add(flow);
        return _props;

        static Label Caption(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 9.5f), Margin = new Padding(3, 12, 3, 4) };
    }

    private Control BuildBottom()
    {
        var p = new Panel { Dock = DockStyle.Bottom, Height = 48, Padding = new Padding(12, 10, 12, 10) };
        // Das Fenster ist nicht modal: DialogResult allein schließt es nicht, daher ausdrücklich Close()
        var ok = new Button { Text = "Speichern", Width = 110, Dock = DockStyle.Right };
        var cancel = new Button { Text = "Abbrechen", Width = 110, Dock = DockStyle.Right };
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; _closingByButton = true; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; _closingByButton = true; Close(); };
        var spacer = new Panel { Width = 8, Dock = DockStyle.Right };
        _chkLive.Dock = DockStyle.Left;
        _chkLive.CheckedChanged += (_, _) => { if (_chkLive.Checked) _preview(_canvas.Board.Clone()); };
        p.Controls.Add(_chkLive);
        p.Controls.Add(ok);
        p.Controls.Add(spacer);
        p.Controls.Add(cancel);
        AcceptButton = ok;
        CancelButton = cancel;
        return p;
    }

    // ------------------------------------------------------------ Ereignisse

    private bool _changed, _closingByButton;

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_closingByButton && _changed && e.CloseReason == CloseReason.UserClosing)
        {
            var r = MessageBox.Show(this, "Änderungen an der Pinwand speichern?", "Pinwand",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            DialogResult = r == DialogResult.Yes ? DialogResult.OK : DialogResult.Cancel;
        }
        else if (!_closingByButton) DialogResult = DialogResult.Cancel;
        base.OnFormClosing(e);
    }

    private void OnLayoutChanged()
    {
        _changed = true;
        UpdateProps();
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void Edit(Action<PinItem> change)
    {
        if (_updatingProps || _canvas.Selected == null) return;
        change(_canvas.Selected);
        _canvas.NotifyChanged();
    }

    private void UpdateProps()
    {
        var i = _canvas.Selected;
        _updatingProps = true;
        foreach (Control c in new Control[] { _chkFrame, _chkShadow, _chkSound, _cmbFit, _numRotation }) c.Enabled = i != null;
        _chkShuffle.Enabled = _numSeconds.Enabled = i?.IsFolder == true;
        if (i != null)
        {
            _lblSource.Text = (i.IsFolder ? "Ordner: " : "") + Path.GetFileName(i.Source.TrimEnd('\\')) + "\n" + Path.GetDirectoryName(i.Source);
            _chkFrame.Checked = i.Frame;
            _chkShadow.Checked = i.Shadow;
            _chkSound.Checked = i.Sound;
            _chkShuffle.Checked = i.Shuffle;
            _cmbFit.SelectedIndex = i.Fit == PinFit.Fit ? 1 : 0;
            _numRotation.Value = (decimal)Math.Clamp(i.Rotation, -180, 180);
            _numSeconds.Value = Math.Clamp(i.ImageSeconds, 1, 3600);
        }
        else _lblSource.Text = "(nichts ausgewählt – auf ein Element klicken)";
        _updatingProps = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (ActiveControl is NumericUpDown or ComboBox) { base.OnKeyDown(e); return; }
        if (e.KeyCode == Keys.Delete) { RemoveSelected(); e.Handled = true; }
        else if (e.Control && e.KeyCode == Keys.D) { Duplicate(); e.Handled = true; }
        else if (e.KeyCode == Keys.PageUp) { MoveLayer(+1); e.Handled = true; }
        else if (e.KeyCode == Keys.PageDown) { MoveLayer(-1); e.Handled = true; }
        base.OnKeyDown(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _previewTimer.Stop();
        base.OnFormClosed(e);
    }

    /// <summary>Vorheriger Stand (für "Abbrechen").</summary>
    public PinboardLayout Original => _original;

    // ------------------------------------------------------------ Aktionen

    private void AddFiles()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Videos und Bilder hinzufügen",
            Multiselect = true,
            Filter = "Videos und Bilder|" + string.Join(";", Playlist.Extensions.Concat(Playlist.ImageExtensions).Select(x => "*" + x)) +
                     "|Videos|" + string.Join(";", Playlist.Extensions.Select(x => "*" + x)) +
                     "|Bilder|" + string.Join(";", Playlist.ImageExtensions.Select(x => "*" + x)) + "|Alle Dateien|*.*",
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddSources(dlg.FileNames, null);
    }

    private void AddFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Ordner wählen – Videos und Bilder darin laufen in diesem Element nacheinander",
            UseDescriptionForTitle = true,
        };
        if (dlg.ShowDialog(this) == DialogResult.OK) AddSources(new[] { dlg.SelectedPath }, null);
    }

    private void AddSources(IEnumerable<string> paths, PointF? at)
    {
        PinItem? last = null;
        int n = 0;
        foreach (var path in paths)
        {
            bool ok = Directory.Exists(path) || (File.Exists(path) && (Playlist.IsVideo(path) || Playlist.IsImage(path)));
            if (!ok) continue;
            var item = new PinItem { Source = path };
            // Größe: Seitenverhältnis des Inhalts, Höhe ca. 40 % des Bildschirms
            double aspect = ContentAspect(path);
            double hPx = _screen.Height * 0.4, wPx = hPx * aspect;
            if (wPx > _screen.Width * 0.6) { wPx = _screen.Width * 0.6; hPx = wPx / aspect; }
            item.W = wPx / _screen.Width;
            item.H = hPx / _screen.Height;
            var basePos = at ?? new PointF(0.3f + 0.08f * (_canvas.Board.Items.Count % 6), 0.35f + 0.06f * (_canvas.Board.Items.Count % 5));
            item.X = Math.Clamp(basePos.X + 0.03 * n, 0, 1);
            item.Y = Math.Clamp(basePos.Y + 0.03 * n, 0, 1);
            item.Rotation = Math.Round(_rnd.NextDouble() * 10 - 5, 1);
            _canvas.Board.Items.Add(item);
            last = item;
            n++;
        }
        if (last != null)
        {
            _canvas.Selected = last;
            _canvas.NotifyChanged();
        }
    }

    /// <summary>Seitenverhältnis (Breite/Höhe) des Inhalts aus der Explorer-Vorschau.</summary>
    private static double ContentAspect(string path)
    {
        var t = ShellThumbnail.Get(path);
        return t != null && t.Height > 0 ? (double)t.Width / t.Height : 16.0 / 9;
    }

    private void MatchAspect()
    {
        var i = _canvas.Selected;
        if (i == null) return;
        double a = ContentAspect(i.Source);
        double area = i.W * _screen.Width * i.H * _screen.Height;
        double h = Math.Sqrt(area / a), w = h * a;
        double s = Math.Min(1, Math.Min(_screen.Width / w, _screen.Height / h));
        i.W = w * s / _screen.Width;
        i.H = h * s / _screen.Height;
        _canvas.NotifyChanged();
    }

    private void Duplicate()
    {
        var i = _canvas.Selected;
        if (i == null) return;
        var c = i.Clone();
        c.Id = Guid.NewGuid();
        c.X = Math.Clamp(c.X + 0.03, 0, 1);
        c.Y = Math.Clamp(c.Y + 0.03, 0, 1);
        _canvas.Board.Items.Add(c);
        _canvas.Selected = c;
        _canvas.NotifyChanged();
    }

    private void RemoveSelected()
    {
        var i = _canvas.Selected;
        if (i == null) return;
        _canvas.Board.Items.Remove(i);
        _canvas.Selected = null;
        _canvas.NotifyChanged();
    }

    private void ClearAll()
    {
        if (_canvas.Board.Items.Count == 0) return;
        if (MessageBox.Show(this, "Alle Elemente von der Pinwand entfernen?\n(Die Dateien selbst bleiben unverändert.)",
                "Pinwand", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        _canvas.Board.Items.Clear();
        _canvas.Selected = null;
        _canvas.NotifyChanged();
    }

    private void MoveLayer(int dir)
    {
        var i = _canvas.Selected;
        if (i == null) return;
        var items = _canvas.Board.Items;
        int k = items.IndexOf(i), n = Math.Clamp(k + dir, 0, items.Count - 1);
        if (n == k) return;
        items.RemoveAt(k);
        items.Insert(n, i);
        _canvas.NotifyChanged();
    }

    private void RandomTilt()
    {
        var targets = _canvas.Selected != null ? new List<PinItem> { _canvas.Selected } : _canvas.Board.Items;
        foreach (var i in targets) i.Rotation = Math.Round(_rnd.NextDouble() * 16 - 8, 1);
        _canvas.NotifyChanged();
    }

    private void Straighten()
    {
        var targets = _canvas.Selected != null ? new List<PinItem> { _canvas.Selected } : _canvas.Board.Items;
        foreach (var i in targets) i.Rotation = 0;
        _canvas.NotifyChanged();
    }

    private void ChooseBackgroundColor()
    {
        using var dlg = new ColorDialog { Color = Color.FromArgb(_canvas.Board.BackgroundColor), FullOpen = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _canvas.Board.BackgroundColor = dlg.Color.ToArgb() | unchecked((int)0xFF000000);
        _canvas.NotifyChanged();
    }

    private void ChooseBackgroundImage()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Hintergrundbild wählen (z. B. Kork- oder Holzstruktur)",
            Filter = "Bilder|" + string.Join(";", Playlist.ImageExtensions.Select(x => "*" + x)),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _canvas.Board.BackgroundImage = dlg.FileName;
        _canvas.NotifyChanged();
    }
}
