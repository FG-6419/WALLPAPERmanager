using System.Text.Json;

namespace WALLPAPERmanager;

/// <summary>
/// Editor für die Pinwand. Änderungen erscheinen (abschaltbar) sofort live auf dem Desktop;
/// "Abbrechen" stellt den vorherigen Stand wieder her.
/// </summary>
internal sealed class PinboardEditor : Form
{
    private const string IconFont = "Segoe Fluent Icons";

    private readonly Size _screen;
    private readonly Action<PinboardLayout> _preview;
    private readonly PinboardLayout _original;
    private readonly PinboardCanvas _canvas;
    private readonly System.Windows.Forms.Timer _previewTimer = new() { Interval = 150 };
    private readonly System.Windows.Forms.Timer _historyTimer = new() { Interval = 400 };
    private readonly Random _rnd = new();
    private readonly ToolTip _tip = new() { InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 8000 };

    // Rückgängig / Wiederholen (Schnappschüsse als JSON)
    private readonly List<string> _history = new();
    private int _historyIndex = -1;

    // Symbolleiste: Buttons, die eine Auswahl brauchen
    private readonly List<ToolStripItem> _needsSelection = new();
    private ToolStripButton _btnUndo = null!, _btnRedo = null!;

    // Eigenschaften des ausgewählten Elements
    private readonly Label _lblSource = new() { AutoSize = false, Width = 200, Height = 54 };
    private readonly Button _btnSource = new() { Text = "Quelle ändern…", Width = 196, Height = 28, Margin = new Padding(3, 2, 3, 3) };
    private readonly ComboBox _cmbFrame = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly ComboBox _cmbShape = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly Label _lblPoints = new() { Text = "Zacken", AutoSize = true, Margin = new Padding(3, 6, 3, 2) };
    private readonly NumericUpDown _numPoints = new() { Minimum = 3, Maximum = 24, Value = 5, Width = 80 };
    private readonly Label _lblInner = new() { Text = "Zackentiefe (Innenradius in %)", AutoSize = true, Margin = new Padding(3, 6, 3, 2) };
    private readonly NumericUpDown _numInner = new() { Minimum = 20, Maximum = 85, Value = 50, Increment = 5, Width = 80 };
    private readonly Label _lblWidth = new() { Text = "Rahmenbreite: 100 %", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
    private readonly TrackBar _trkWidth = new()
    {
        Minimum = 25, Maximum = 400, Value = 100, TickFrequency = 25, SmallChange = 5, LargeChange = 25,
        Width = 200, AutoSize = false, Height = 32, TickStyle = TickStyle.BottomRight,
    };
    private readonly ComboBox _cmbMaterial =new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly ComboBox _cmbProfile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly Label _lblProfile = new() { Text = "Profil der Leiste", AutoSize = true, Margin = new Padding(3, 6, 3, 2) };
    private readonly Label _lblFrameColor = new() { Text = "Rahmenfarbe", AutoSize = true, Margin = new Padding(3, 8, 3, 2) };
    private readonly SwatchPicker _frameColor;
    private readonly SwatchPicker _accentColor;
    private readonly Label _lblAccent = new() { Text = "Farbe der Befestigung", AutoSize = true, Margin = new Padding(3, 8, 3, 2) };
    private readonly ComboBox _cmbDeco = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly CheckBox _chkShadow = new() { Text = "Schatten", AutoSize = true };
    private readonly Button _btnApplyAll = new() { Text = "Rahmen für alle übernehmen", Width = 196, Height = 28, Margin = new Padding(3, 8, 3, 3) };
    private readonly CheckBox _chkSound = new() { Text = "Ton (wenn Ton an)", AutoSize = true };
    private readonly ComboBox _cmbOrder = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly CheckBox _chkDistinct = new() { Text = "Verschiedene Dateien zeigen", AutoSize = true, Margin = new Padding(3, 6, 3, 2) };
    private readonly ComboBox _cmbFit = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 196 };
    private readonly NumericUpDown _numRotation = new() { Minimum = -180, Maximum = 180, DecimalPlaces = 1, Increment = 1, Width = 80 };
    private readonly NumericUpDown _numSeconds = new() { Minimum = 1, Maximum = 3600, Width = 80 };
    private readonly CheckBox _chkLive = new() { Text = "Live auf dem Desktop anzeigen", Checked = true, AutoSize = true };
    private bool _updatingProps;

    /// <summary>Rahmen für neu hinzugefügte Elemente (zuletzt benutzter Stil).</summary>
    private PinItem _styleTemplate = new();

    public PinboardLayout Result => _canvas.Board;
    /// <summary>Vorheriger Stand (für "Abbrechen").</summary>
    public PinboardLayout Original => _original;

    public PinboardEditor(PinboardLayout layout, Size screen, Action<PinboardLayout> preview, bool liveAvailable = true)
    {
        _screen = screen;
        _preview = preview;
        _original = layout.Clone();
        if (layout.Items.Count > 0) _styleTemplate = layout.Items[^1].Clone();

        Text = $"Pinwand bearbeiten – WALLPAPERmanager {AppVersion.Display}";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1300, 860);
        MinimumSize = new Size(960, 600);
        Font = new Font("Segoe UI", 9f);
        KeyPreview = true;

        _frameColor = new SwatchPicker(PinColors.FramePresets, _tip);
        _accentColor = new SwatchPicker(PinColors.AccentPresets, _tip);

        _canvas = new PinboardCanvas(screen, layout.Clone()) { Dock = DockStyle.Fill };
        _canvas.LayoutChanged += OnLayoutChanged;
        _canvas.SelectionChanged += UpdateProps;
        _canvas.FilesDropped += (files, at) => AddSources(files, at);

        Controls.Add(_canvas);
        Controls.Add(BuildProps());
        Controls.Add(BuildBottom());
        Controls.Add(BuildToolbar());

        _previewTimer.Tick += (_, _) => { _previewTimer.Stop(); if (_chkLive.Checked) _preview(_canvas.Board.Clone()); };
        _historyTimer.Tick += (_, _) => { _historyTimer.Stop(); CommitHistory(); };
        CommitHistory();
        UpdateProps();

        if (!liveAvailable)
        {
            // z. B. eine Konfiguration aus der Sammlung, die gerade nicht aktiv ist
            _chkLive.Checked = false;
            _chkLive.Enabled = false;
            _chkLive.Text = "Live auf dem Desktop (nur bei der aktiven Konfiguration)";
        }
    }

    // ------------------------------------------------------------ Symbolleiste

    private ToolStrip BuildToolbar()
    {
        var ts = new ToolStrip
        {
            GripStyle = ToolStripGripStyle.Hidden,
            Padding = new Padding(8, 4, 8, 4),
            Renderer = new ModernToolStripRenderer(),
            ShowItemToolTips = true,
            AutoSize = false,
            Height = 48,
        };

        ts.Items.Add(Icon("", "Videos oder Bilder hinzufügen… (Strg+O)\nAuch per Drag & Drop aus dem Explorer", (_, _) => AddFiles()));
        ts.Items.Add(Icon("", "Ordner hinzufügen…\nVideos und Bilder darin laufen in einem Element nacheinander", (_, _) => AddFolder()));
        ts.Items.Add(new ToolStripSeparator());
        _btnUndo = Icon("", "Rückgängig (Strg+Z)", (_, _) => Undo());
        _btnRedo = Icon("", "Wiederholen (Strg+Y)", (_, _) => Redo());
        ts.Items.Add(_btnUndo);
        ts.Items.Add(_btnRedo);
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Sel(Icon("", "Duplizieren (Strg+D)", (_, _) => Duplicate())));
        ts.Items.Add(Sel(Icon("", "Entfernen (Entf)", (_, _) => RemoveSelected())));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Sel(Icon("", "Eine Ebene nach vorn (Bild auf)", (_, _) => MoveLayer(+1))));
        ts.Items.Add(Sel(Icon("", "Eine Ebene nach hinten (Bild ab)", (_, _) => MoveLayer(-1))));
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Icon("", "Zufällig neigen\nAusgewähltes Element – oder alle, wenn nichts ausgewählt ist", (_, _) => RandomTilt()));
        ts.Items.Add(Icon("", "Gerade ausrichten (Drehung 0°)\nAusgewähltes Element – oder alle, wenn nichts ausgewählt ist", (_, _) => Straighten()));
        ts.Items.Add(Sel(Icon("", "Seitenverhältnis wie Inhalt\nPasst die Form an das Video/Bild an, Fläche bleibt gleich", (_, _) => MatchAspect())));
        ts.Items.Add(new ToolStripSeparator());

        var bg = new ToolStripDropDownButton("")
        {
            Font = new Font(IconFont, 15f),
            ToolTipText = "Hintergrund der Pinwand: Farbe, Bild oder bewegte Szene",
            AutoSize = false,
            Size = new Size(52, 40),
            ShowDropDownArrow = true,
        };
        bg.DropDownItems.Add(MenuItem("Hintergrundfarbe…", (_, _) => ChooseBackgroundColor()));
        bg.DropDownItems.Add(MenuItem("Hintergrundbild… (z. B. Kork oder Holz)", (_, _) => ChooseBackgroundImage()));
        bg.DropDownItems.Add(MenuItem("Kein Hintergrundbild", (_, _) => { _canvas.Board.BackgroundImage = null; _canvas.NotifyChanged(); }));
        // Szene: live gerechnet, bewegt sich hinter den Rahmen
        var sceneMenu = new ToolStripMenuItem("Szene als Hintergrund (bewegt)");
        var sceneItems = new List<(ToolStripMenuItem, SceneKind)>();
        foreach (var k in Scenes.All.Prepend(SceneKind.None))
        {
            var kind = k;
            var mi = new ToolStripMenuItem(k == SceneKind.None ? "Keine Szene" : Scenes.Name(k), null, (_, _) =>
            {
                _canvas.Board.BackgroundScene = kind;
                _canvas.NotifyChanged();
            });
            sceneMenu.DropDownItems.Add(mi);
            sceneItems.Add((mi, k));
            if (k == SceneKind.None) sceneMenu.DropDownItems.Add(new ToolStripSeparator());
        }
        sceneMenu.DropDownItems.Add(new ToolStripSeparator());
        sceneMenu.DropDownItems.Add(new ToolStripMenuItem("Tageszeit: im Tray-Menü unter „Szenen“") { Enabled = false });
        bg.DropDownItems.Add(new ToolStripSeparator());
        bg.DropDownItems.Add(sceneMenu);
        bg.DropDownOpening += (_, _) =>
        {
            foreach (var (mi, k) in sceneItems) mi.Checked = Scenes.Resolve(_canvas.Board.BackgroundScene) == k;
        };
        ts.Items.Add(bg);
        ts.Items.Add(new ToolStripSeparator());
        ts.Items.Add(Icon("", "Alles entfernen\nDie Dateien selbst bleiben unverändert", (_, _) => ClearAll()));
        return ts;

        ToolStripButton Icon(string glyph, string tip, EventHandler click) => new(glyph, null, click)
        {
            DisplayStyle = ToolStripItemDisplayStyle.Text,
            Font = new Font(IconFont, 15f),
            ToolTipText = tip,
            AutoSize = false,
            Size = new Size(40, 40),
            Margin = new Padding(1, 0, 1, 0),
        };
        ToolStripItem Sel(ToolStripItem i) { _needsSelection.Add(i); return i; }
        ToolStripMenuItem MenuItem(string text, EventHandler click) => new(text, null, click) { Font = Font };
    }

    // ------------------------------------------------------------ Eigenschaften

    private Control BuildProps()
    {
        var panel = new Panel { Dock = DockStyle.Right, Width = 240, Padding = new Padding(10, 6, 4, 6) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };

        foreach (var s in PinFrame.Styles) _cmbFrame.Items.Add(PinFrame.Label(s));
        foreach (var d in PinFrame.Decorations) _cmbDeco.Items.Add(PinFrame.Label(d));
        _cmbFit.Items.AddRange(new object[] { "Füllen (zuschneiden)", "Einpassen (ganz zeigen)" });

        flow.Controls.Add(Caption("Ausgewähltes Element"));
        flow.Controls.Add(_lblSource);
        flow.Controls.Add(_btnSource);
        _tip.SetToolTip(_btnSource, "Anderes Video, Bild oder anderen Ordner in diesen Rahmen setzen –\nPosition, Größe, Drehung, Rahmen und Befestigung bleiben erhalten");
        var sourceMenu = new ContextMenuStrip();
        sourceMenu.Items.Add("Video oder Bild wählen…", null, (_, _) => ChangeSource(folder: false));
        sourceMenu.Items.Add("Ordner wählen…", null, (_, _) => ChangeSource(folder: true));
        _btnSource.Click += (_, _) => sourceMenu.Show(_btnSource, new Point(0, _btnSource.Height));

        flow.Controls.Add(Caption("Form"));
        foreach (var s in PinShapes.All) _cmbShape.Items.Add(PinShapes.Label(s));
        flow.Controls.Add(_cmbShape);
        _tip.SetToolTip(_cmbShape, "Umriss des Rahmens – das Video wird in die Form ausgestanzt.\n" +
            "Kreis, Stern, Herz und Vieleck behalten ihre Proportionen, das Oval füllt das ganze Element.");
        flow.Controls.Add(_lblPoints);
        flow.Controls.Add(_numPoints);
        flow.Controls.Add(_lblInner);
        flow.Controls.Add(_numInner);

        flow.Controls.Add(Caption("Rahmen"));
        flow.Controls.Add(_cmbFrame);
        flow.Controls.Add(_lblWidth);
        flow.Controls.Add(_trkWidth);
        _tip.SetToolTip(_trkWidth, "Breite der Rahmenleiste: 100 % = Standard des Rahmenstils (25 % bis 400 %).\nDoppelklick auf den Text darüber: zurück auf 100 %.");
        _lblWidth.DoubleClick += (_, _) => _trkWidth.Value = 100;
        flow.Controls.Add(new Label { Text = "Material", AutoSize = true, Margin = new Padding(3, 8, 3, 2) });
        foreach (var mt in FrameMaterial.All) _cmbMaterial.Items.Add(FrameMaterial.Label(mt));
        foreach (var pr in FrameMaterial.Profiles) _cmbProfile.Items.Add(FrameMaterial.Label(pr));
        flow.Controls.Add(_cmbMaterial);
        _tip.SetToolTip(_cmbMaterial, "Werkstoff der Rahmenleiste – mit Licht von oben links.\nLack nutzt die Rahmenfarbe, Metalle und Hölzer haben ihre eigene Farbe.");
        flow.Controls.Add(_lblProfile);
        flow.Controls.Add(_cmbProfile);
        _tip.SetToolTip(_cmbProfile, "Gewölbt: runde Leiste · Flach mit Fase: abgeschrägte Kanten · Flach: ohne Wölbung");
        flow.Controls.Add(_lblFrameColor);
        flow.Controls.Add(_frameColor);
        flow.Controls.Add(new Label { Text = "Befestigung", AutoSize = true, Font = new Font("Segoe UI Semibold", 10f), Margin = new Padding(3, 14, 3, 4) });
        flow.Controls.Add(_cmbDeco);
        flow.Controls.Add(_lblAccent);
        flow.Controls.Add(_accentColor);
        flow.Controls.Add(_chkShadow);
        flow.Controls.Add(_btnApplyAll);
        _tip.SetToolTip(_btnApplyAll, "Form, Rahmenstil, Befestigung, Farben und Schatten dieses Elements auf alle Elemente der Pinwand übertragen");

        flow.Controls.Add(Caption("Inhalt"));
        flow.Controls.Add(_cmbFit);
        flow.Controls.Add(_chkSound);
        flow.Controls.Add(new Label { Text = "Drehung (Grad)", AutoSize = true, Margin = new Padding(3, 8, 3, 2) });
        flow.Controls.Add(_numRotation);

        flow.Controls.Add(Caption("Ordner"));
        flow.Controls.Add(new Label { Text = "Reihenfolge", AutoSize = true, Margin = new Padding(3, 2, 3, 2) });
        _cmbOrder.Items.AddRange(new object[] { "Nach Name (Ordnerreihenfolge)", "Zufällig" });
        flow.Controls.Add(_cmbOrder);
        flow.Controls.Add(_chkDistinct);
        _tip.SetToolTip(_chkDistinct,
            "Mehrere Elemente mit demselben Ordner zeigen verschiedene Videos/Bilder:\n" +
            "jedes nimmt die nächste Datei, die gerade in keinem anderen läuft.\n" +
            "Aus: jedes Element läuft den Ordner für sich ab (zeigt dann oft dasselbe).");
        flow.Controls.Add(new Label { Text = "Bilder anzeigen (Sekunden):", AutoSize = true, Margin = new Padding(3, 6, 3, 0) });
        flow.Controls.Add(_numSeconds);

        flow.Controls.Add(Caption("Bedienung"));
        flow.Controls.Add(new Label
        {
            AutoSize = false, Width = 200, Height = 220, ForeColor = SystemColors.GrayText,
            Text = "• Ziehen: verschieben\n• Ecken: Größe (Umschalt = frei)\n• Kanten: Breite/Höhe\n• Runder Griff: drehen (Umschalt = 15°)\n" +
                   "• Mausrad: Größe, Strg+Mausrad: drehen\n• Pfeiltasten: fein verschieben\n• Strg+Z / Strg+Y: rückgängig / wiederholen\n" +
                   "• Dateien aus dem Explorer hierher ziehen",
        });

        _cmbShape.SelectedIndexChanged += (_, _) =>
        {
            EditStyle(i => i.Shape = PinShapes.All[Math.Max(0, _cmbShape.SelectedIndex)]);
            UpdateShapeControls(_canvas.Selected);
        };
        _numPoints.ValueChanged += (_, _) => EditStyle(i => i.ShapePoints = (int)_numPoints.Value);
        _numInner.ValueChanged += (_, _) => EditStyle(i => i.ShapeInner = (double)_numInner.Value / 100.0);
        _cmbFrame.SelectedIndexChanged += (_, _) => EditStyle(i => i.FrameStyle = PinFrame.Styles[Math.Max(0, _cmbFrame.SelectedIndex)]);
        _trkWidth.ValueChanged += (_, _) =>
        {
            _lblWidth.Text = $"Rahmenbreite: {_trkWidth.Value} %";
            EditStyle(i => i.FrameWidth = _trkWidth.Value / 100.0);
        };
        _cmbMaterial.SelectedIndexChanged +=(_, _) => EditStyle(i => i.Material = FrameMaterial.All[Math.Max(0, _cmbMaterial.SelectedIndex)]);
        _cmbProfile.SelectedIndexChanged += (_, _) => EditStyle(i => i.Profile = FrameMaterial.Profiles[Math.Max(0, _cmbProfile.SelectedIndex)]);
        _cmbDeco.SelectedIndexChanged += (_, _) => EditStyle(i =>
        {
            i.Decoration = PinFrame.Decorations[Math.Max(0, _cmbDeco.SelectedIndex)];
            // passende Standardfarbe, solange keine eigene gewählt wurde: Klebeband beige, Pinnnadel rot
            // passende Standardfarbe, solange keine eigene gewählt wurde: Klebeband beige, Pinnnadel rot, Büroklammer silber
            bool std = i.AccentColor is PinColors.PinRed or PinColors.Tape or PinColors.Silver;
            if (std && PinFrame.IsTape(i.Decoration)) i.AccentColor = PinColors.Tape;
            if (std && PinFrame.IsPin(i.Decoration)) i.AccentColor = PinColors.PinRed;
            if (std && i.Decoration == PinDecoration.Clip) i.AccentColor = PinColors.Silver;
            if (i == _canvas.Selected) _accentColor.Selected = i.AccentColor;
        });
        _frameColor.ColorPicked += c => EditStyle(i => i.FrameColor = c);
        _accentColor.ColorPicked += c => EditStyle(i => i.AccentColor = c);
        _chkShadow.CheckedChanged += (_, _) => EditStyle(i => i.Shadow = _chkShadow.Checked);
        _btnApplyAll.Click += (_, _) => ApplyFrameToAll();
        _chkSound.CheckedChanged += (_, _) => Edit(i => i.Sound = _chkSound.Checked);
        // Reihenfolge und "verschiedene Dateien" gelten für alle Elemente mit demselben Ordner,
        // sonst könnten sie sich keine gemeinsame Liste teilen.
        _cmbOrder.SelectedIndexChanged += (_, _) => EditFolderGroup(i => i.Shuffle = _cmbOrder.SelectedIndex == 1);
        _chkDistinct.CheckedChanged += (_, _) => EditFolderGroup(i => i.FolderDistinct = _chkDistinct.Checked);
        _cmbFit.SelectedIndexChanged += (_, _) => Edit(i => i.Fit = _cmbFit.SelectedIndex == 1 ? PinFit.Fit : PinFit.Fill);
        _numRotation.ValueChanged += (_, _) => Edit(i => i.Rotation = (double)_numRotation.Value);
        _numSeconds.ValueChanged += (_, _) => Edit(i => i.ImageSeconds = (int)_numSeconds.Value);

        panel.Controls.Add(flow);
        return panel;

        static Label Caption(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 10f), Margin = new Padding(3, 14, 3, 4) };
    }

    private Control BuildBottom()
    {
        var p = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(12, 10, 12, 10) };
        // Das Fenster ist nicht modal: DialogResult allein schließt es nicht, daher ausdrücklich Close()
        var ok = new Button { Text = "Speichern", Width = 110, Dock = DockStyle.Right };
        var cancel = new Button { Text = "Abbrechen", Width = 110, Dock = DockStyle.Right };
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; _closingByButton = true; Close(); };
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; _closingByButton = true; Close(); };
        var spacer = new Panel { Width = 8, Dock = DockStyle.Right };
        _chkLive.Dock = DockStyle.Left;
        _chkLive.CheckedChanged += (_, _) => { if (_chkLive.Checked) _preview(_canvas.Board.Clone()); };
        _tip.SetToolTip(_chkLive, "Jede Änderung sofort auf dem Desktop zeigen. \"Abbrechen\" stellt den alten Stand wieder her.");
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

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _previewTimer.Stop();
        _historyTimer.Stop();
        base.OnFormClosed(e);
    }

    /// <summary>
    /// Wird bei jeder Änderung aufgerufen – beim Ziehen also bei jeder Mausbewegung.
    /// Deshalb hier nur das Nötigste aktualisieren (Drehwinkel), nicht das ganze Eigenschaftenfeld.
    /// </summary>
    private void OnLayoutChanged()
    {
        _changed = true;
        var i = _canvas.Selected;
        if (i != null && _numRotation.Value != (decimal)Math.Clamp(i.Rotation, -180, 180))
        {
            _updatingProps = true;
            _numRotation.Value = (decimal)Math.Clamp(i.Rotation, -180, 180);
            _updatingProps = false;
        }
        _previewTimer.Stop();
        _previewTimer.Start();
        _historyTimer.Stop();
        _historyTimer.Start();
        if (!_btnUndo.Enabled) UpdateUndoButtons();
    }

    private void Edit(Action<PinItem> change)
    {
        if (_updatingProps || _canvas.Selected == null) return;
        change(_canvas.Selected);
        _canvas.NotifyChanged();
    }

    /// <summary>Ordner-Einstellung für alle Elemente mit demselben Ordner übernehmen.</summary>
    private void EditFolderGroup(Action<PinItem> change)
    {
        var sel = _canvas.Selected;
        if (_updatingProps || sel == null || !sel.IsFolder) return;
        string folder = sel.Source.TrimEnd('\\', '/');
        foreach (var i in _canvas.Board.Items.Where(i => string.Equals(i.Source.TrimEnd('\\', '/'), folder, StringComparison.OrdinalIgnoreCase)))
            change(i);
        _canvas.NotifyChanged();
    }

    /// <summary>Rahmen-Änderung: gilt fürs Element und als Vorlage für neue Elemente.</summary>
    private void EditStyle(Action<PinItem> change)
    {
        if (_updatingProps) return;
        change(_styleTemplate);
        Edit(change);
        UpdateStyleEnabled(_canvas.Selected);
    }

    /// <summary>Farbauswahl je nach Rahmenstil aktivieren (ändert sich nur bei Stilwechsel).</summary>
    private void UpdateStyleEnabled(PinItem? i)
    {
        bool accent = i != null && i.Decoration != PinDecoration.None;
        bool frame = i != null && i.FrameStyle != PinFrameStyle.None;
        bool color = frame && FrameMaterial.UsesColor(i!.Material);
        bool profile = frame && i!.Material != PinMaterial.None;
        if (_accentColor.Enabled != accent) _accentColor.Enabled = _lblAccent.Enabled = accent;
        if (_frameColor.Enabled != color) _frameColor.Enabled = _lblFrameColor.Enabled = color;
        if (_cmbMaterial.Enabled != frame) _cmbMaterial.Enabled = frame;
        if (_trkWidth.Enabled != frame) _trkWidth.Enabled = _lblWidth.Enabled = frame;
        if (_cmbProfile.Enabled != profile) _cmbProfile.Enabled = _lblProfile.Enabled = profile;
    }

    /// <summary>Zacken/Ecken und Zackentiefe nur bei Stern bzw. Vieleck zeigen.</summary>
    private void UpdateShapeControls(PinItem? i)
    {
        var shape = i?.Shape ?? PinShape.Rectangle;
        bool points = PinShapes.HasPoints(shape), inner = shape == PinShape.Star;
        _lblPoints.Text = shape == PinShape.Polygon ? "Ecken" : "Zacken";
        _lblPoints.Visible = _numPoints.Visible = points;
        _lblInner.Visible = _numInner.Visible = inner;
    }

    private void ApplyFrameToAll()
    {
        var s = _canvas.Selected;
        if (s == null) return;
        foreach (var i in _canvas.Board.Items)
        {
            i.Shape = s.Shape;
            i.ShapePoints = s.ShapePoints;
            i.ShapeInner = s.ShapeInner;
            i.FrameStyle = s.FrameStyle;
            i.Material = s.Material;
            i.FrameWidth = s.FrameWidth;
            i.Profile = s.Profile;
            i.Decoration = s.Decoration;
            i.FrameColor = s.FrameColor;
            i.AccentColor = s.AccentColor;
            i.Shadow = s.Shadow;
        }
        _canvas.NotifyChanged();
    }

    private void UpdateProps()
    {
        var i = _canvas.Selected;
        _updatingProps = true;
        foreach (Control c in new Control[] { _btnSource, _cmbShape, _numPoints, _numInner, _cmbFrame, _trkWidth, _cmbMaterial, _cmbProfile, _cmbDeco, _frameColor, _accentColor, _chkShadow, _btnApplyAll, _chkSound, _cmbFit, _numRotation })
            c.Enabled = i != null;
        _cmbOrder.Enabled = _chkDistinct.Enabled = _numSeconds.Enabled = i?.IsFolder == true;
        foreach (var b in _needsSelection) b.Enabled = i != null;
        if (i != null)
        {
            _lblSource.Text = (i.IsFolder ? "Ordner: " : "") + Path.GetFileName(i.Source.TrimEnd('\\')) + "\n" + Path.GetDirectoryName(i.Source);
            _cmbShape.SelectedIndex = Math.Max(0, Array.IndexOf(PinShapes.All, i.Shape));
            _numPoints.Value = Math.Clamp(i.ShapePoints, 3, 24);
            _numInner.Value = (decimal)Math.Clamp(Math.Round(i.ShapeInner * 100), 20, 85);
            _cmbFrame.SelectedIndex = Math.Max(0, Array.IndexOf(PinFrame.Styles, i.FrameStyle));
            _cmbMaterial.SelectedIndex = Math.Max(0, Array.IndexOf(FrameMaterial.All, i.Material));
            _trkWidth.Value = (int)Math.Clamp(Math.Round(i.FrameWidth * 100), 25, 400);
            _lblWidth.Text = $"Rahmenbreite: {_trkWidth.Value} %";
            _cmbProfile.SelectedIndex = Math.Max(0, Array.IndexOf(FrameMaterial.Profiles, i.Profile));
            _cmbDeco.SelectedIndex = Math.Max(0, Array.IndexOf(PinFrame.Decorations, i.Decoration));
            _frameColor.Selected = i.FrameColor;
            _accentColor.Selected = i.AccentColor;
            UpdateStyleEnabled(i);
            _chkShadow.Checked = i.Shadow;
            _chkSound.Checked = i.Sound;
            _cmbOrder.SelectedIndex = i.Shuffle ? 1 : 0;
            _chkDistinct.Checked = i.FolderDistinct;
            _cmbFit.SelectedIndex = i.Fit == PinFit.Fit ? 1 : 0;
            _numRotation.Value = (decimal)Math.Clamp(i.Rotation, -180, 180);
            _numSeconds.Value = Math.Clamp(i.ImageSeconds, 1, 3600);
        }
        else _lblSource.Text = "(nichts ausgewählt – auf ein Element klicken)";
        UpdateShapeControls(i);
        _updatingProps = false;
        UpdateUndoButtons();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        bool inEditField = ActiveControl is NumericUpDown or ComboBox or TextBox;
        switch (keyData)
        {
            case Keys.Control | Keys.Z: Undo(); return true;
            case Keys.Control | Keys.Y:
            case Keys.Control | Keys.Shift | Keys.Z: Redo(); return true;
            case Keys.Control | Keys.O: AddFiles(); return true;
            case Keys.Control | Keys.D: Duplicate(); return true;
            case Keys.Delete when !inEditField: RemoveSelected(); return true;
            case Keys.PageUp when !inEditField: MoveLayer(+1); return true;
            case Keys.PageDown when !inEditField: MoveLayer(-1); return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    // ------------------------------------------------------------ Rückgängig / Wiederholen

    private string Snapshot() => JsonSerializer.Serialize(_canvas.Board);

    private void CommitHistory()
    {
        var snap = Snapshot();
        if (_historyIndex >= 0 && _history[_historyIndex] == snap) return;
        if (_historyIndex < _history.Count - 1) _history.RemoveRange(_historyIndex + 1, _history.Count - _historyIndex - 1);
        _history.Add(snap);
        if (_history.Count > 100) _history.RemoveAt(0);
        _historyIndex = _history.Count - 1;
        UpdateUndoButtons();
    }

    private void Undo()
    {
        if (_historyTimer.Enabled) { _historyTimer.Stop(); CommitHistory(); }
        if (_historyIndex <= 0) return;
        _historyIndex--;
        RestoreSnapshot();
    }

    private void Redo()
    {
        if (_historyTimer.Enabled) { _historyTimer.Stop(); CommitHistory(); }
        if (_historyIndex >= _history.Count - 1) return;
        _historyIndex++;
        RestoreSnapshot();
    }

    private void RestoreSnapshot()
    {
        var selId = _canvas.Selected?.Id;
        var layout = JsonSerializer.Deserialize<PinboardLayout>(_history[_historyIndex]) ?? new PinboardLayout();
        _canvas.Board = layout;
        if (selId != null) _canvas.Selected = layout.Items.FirstOrDefault(i => i.Id == selId);
        _changed = true;
        _previewTimer.Stop();
        _previewTimer.Start();
        UpdateProps();
    }

    private void UpdateUndoButtons()
    {
        if (_btnUndo == null) return;
        _btnUndo.Enabled = _historyIndex > 0 || _historyTimer.Enabled;
        _btnRedo.Enabled = _historyIndex < _history.Count - 1;
    }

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
            var item = new PinItem
            {
                Source = path,
                FrameStyle = _styleTemplate.FrameStyle,
                Decoration = _styleTemplate.Decoration,
                FrameColor = _styleTemplate.FrameColor,
                AccentColor = _styleTemplate.AccentColor,
                Shadow = _styleTemplate.Shadow,
            };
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

    /// <summary>Quelle des ausgewählten Rahmens ersetzen; alles andere (Lage, Größe, Rahmen …) bleibt.</summary>
    private void ChangeSource(bool folder)
    {
        var i = _canvas.Selected;
        if (i == null) return;
        string? path = PickSource(this, i, folder);
        if (path == null) return;
        i.Source = path;
        i.LoopA = i.LoopB = null; i.LoopOn = false;   // Marker gehörten zum alten Video
        _canvas.NotifyChanged();
        UpdateProps();
    }

    /// <summary>
    /// Dialog für eine neue Quelle eines Rahmens (Datei: Video/Bild, oder Ordner), beginnend beim bisherigen Ort.
    /// null = abgebrochen oder unverändert. Auch vom Rahmen-Menü auf dem Desktop benutzt.
    /// </summary>
    internal static string? PickSource(IWin32Window? owner, PinItem i, bool folder)
    {
        string? path = null;
        if (folder)
        {
            using var dlg = new FolderBrowserDialog
            {
                Description = "Ordner für diesen Rahmen wählen – Videos und Bilder darin laufen nacheinander",
                UseDescriptionForTitle = true,
            };
            if (i.IsFolder) dlg.SelectedPath = i.Source;
            if (dlg.ShowDialog(owner) == DialogResult.OK) path = dlg.SelectedPath;
        }
        else
        {
            using var dlg = new OpenFileDialog
            {
                Title = "Video oder Bild für diesen Rahmen wählen",
                Filter = "Videos und Bilder|" + string.Join(";", Playlist.Extensions.Concat(Playlist.ImageExtensions).Select(x => "*" + x)) +
                         "|Videos|" + string.Join(";", Playlist.Extensions.Select(x => "*" + x)) +
                         "|Bilder|" + string.Join(";", Playlist.ImageExtensions.Select(x => "*" + x)) + "|Alle Dateien|*.*",
            };
            try
            {
                var dir = i.IsFolder ? i.Source : Path.GetDirectoryName(i.Source);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            }
            catch { }
            if (dlg.ShowDialog(owner) == DialogResult.OK) path = dlg.FileName;
        }
        return path == null || string.Equals(path, i.Source, StringComparison.OrdinalIgnoreCase) ? null : path;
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
        if (MessageBox.Show(this, "Alle Elemente von der Pinwand entfernen?\n(Die Dateien selbst bleiben unverändert. Rückgängig mit Strg+Z.)",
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
        _canvas.Board.BackgroundScene = SceneKind.None;   // ein Bild wählen heißt: das Bild zeigen
        _canvas.NotifyChanged();
    }
}
