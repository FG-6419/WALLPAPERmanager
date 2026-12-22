using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Einstellungsfenster mit Navigation links (wie die Windows-Einstellungen).
/// Bearbeitet eine Kopie; "Übernehmen"/"OK" geben sie an die App, "Abbrechen" verwirft sie.
/// </summary>
internal sealed partial class SettingsForm : Form
{
    private const string IconFont = "Segoe Fluent Icons";
    private static readonly Color Accent = Color.FromArgb(0, 103, 192);
    private static readonly Color NavBack = Color.FromArgb(243, 243, 243);

    private Settings _s;                    // Kopie, die hier bearbeitet wird
    private readonly Action<Settings> _apply;
    private readonly Action _openEditor;
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(28, 18, 20, 10) };
    private readonly FlowLayoutPanel _nav = new() { Dock = DockStyle.Left, Width = 210, BackColor = NavBack, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 14, 8, 8) };
    private readonly List<(NavButton Button, Control Page)> _pages = new();
    private readonly Button _btnApply = new() { Text = "Übernehmen", Width = 110, Dock = DockStyle.Right, Enabled = false };
    private bool _loading;

    // Steuerelemente
    private readonly RadioButton _rbClassic = Radio("Video oder Ordner");
    private readonly RadioButton _rbPinboard = Radio("Pinwand");
    private readonly RadioButton _rbSingle = Radio("Bild oder Ordner im Vollbild");
    private readonly RadioButton _rbScene = Radio("Szene (bewegt, live gerechnet)");
    private readonly ComboBox _cmbScene = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly ComboBox _cmbSceneTime = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly TextBox _txtSource = new() { ReadOnly = true, Width = 360, BackColor = Color.White };
    private readonly CheckBox _chkShuffle = Check("Zufällige Reihenfolge");
    private readonly Label _lblDisplayHint = new()
    {
        AutoSize = true, MaximumSize = new Size(560, 0), Padding = new Padding(10, 8, 10, 8), Margin = new Padding(0, 0, 0, 6),
        BackColor = Color.FromArgb(255, 244, 206), ForeColor = Color.FromArgb(80, 60, 0),
        Text = "Diese Einstellungen gelten nur für „Video oder Ordner“. Gerade ist die Pinwand gewählt – deren Elemente, " +
               "Rahmen und Ordner-Reihenfolge stellst du im Pinwand-Editor ein.",
    };
    private readonly Label _lblGeneralHint = new()
    {
        AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Color.DimGray, Margin = new Padding(0, 0, 0, 4),
        Text = "Gerade ist die Pinwand gewählt. Video/Ordner wählen schaltet auf „Video oder Ordner“ um.",
    };
    private readonly CheckBox _chkAllMonitors = Check("Auf allen Monitoren anzeigen");
    private readonly CheckBox _chkAutostart = Check("Mit Windows starten");
    private readonly RadioButton[] _rbScale =
    {
        Radio("Füllen – zuschneiden, damit keine Balken entstehen"),
        Radio("Einpassen – ganzes Bild, ggf. mit schwarzen Balken"),
        Radio("Strecken – auf den Bildschirm verzerren"),
        Radio("Kacheln – mehrere Videos nebeneinander"),
    };
    private readonly ComboBox _cmbTiles = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
    private readonly CheckBox _chkTileDifferent = Check("Verschiedene Videos aus dem Ordner (sonst überall dasselbe)");
    private readonly TrackBar _trkFps = new() { Minimum = 10, Maximum = 60, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 320 };
    private readonly Label _lblFps = new() { AutoSize = true, Margin = new Padding(8, 14, 0, 0) };
    private readonly Label _lblPinInfo = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 3) };
    private readonly CheckBox _chkMouse = Check("Rahmen auf dem Desktop mit der Maus steuern");
    private readonly CheckBox _chkPerDesktop = Check("Für jeden Windows-Desktop eigene Auswahl merken");
    private readonly TableLayoutPanel _tblDesktops = new() { AutoSize = true, ColumnCount = 2, Margin = new Padding(0, 4, 0, 4) };
    private readonly List<(Guid Desktop, ComboBox Combo, int Initial, List<DesktopChoice> Choices)> _desktopRows = new();
    private readonly CheckBox _chkSanta = Check("Figuren über den Desktop wandern lassen");
    private readonly CheckBox[] _specials = SpecialScenes.Items.Select(item => Check(item.Title)).ToArray();
    private readonly CheckBox _solo = Check("Zufallsmodus · nur eine Sonderszene gleichzeitig");
    private readonly CheckBox _effects = Check("Geräusche der Sonderszenen");
    private readonly NumericUpDown _speedPercent = new() { Minimum = 25, Maximum = 250, Increment = 5, Width = 70 };
    private readonly NumericUpDown _interval = new() { Minimum = 1, Maximum = 180, Width = 70 };
    private readonly NumericUpDown _effectVolume = new() { Maximum = 100, Width = 70 };
    private SpecialScenes ReadSpecials() => new(_specials.Select((box, i) => box.Checked ? 1 << i : 0).Sum(),
        _solo.Checked, (int)_speedPercent.Value, (int)_interval.Value, _effects.Checked, (int)_effectVolume.Value);

    private readonly CheckBox _chkFlyingPirate = Check("Piratin reitet auf Kanonenkugel");
    private readonly CheckBox _chkFlyingWitch = Check("Hexe auf dem Besen vorbeifliegen lassen");
    private readonly CheckBox _chkSleigh = Check("Ab und zu fliegt ein Schlitten mit Rentieren vorbei");
    private readonly NumericUpDown _numSantas = new() { Minimum = 1, Maximum = Settings.MaxSantas, Width = 70 };
    private readonly CheckBox[] _types = { Check("Weihnachtsmann"), Check("Weihnachtsfrau"), Check("Hexe"), Check("Bunny"), Check("Krankenschwester"), Check("Catwoman"), Check("Stewardess"), Check("Waitress"), Check("Piratin"), Check("Policewoman"), Check("Cybergirl") };
    private SantaFigures SelectedTypes => (SantaFigures)(Wardrobe.SelectionMarker | _types.Select((box, i) => box.Checked ? 1 << i : 0).Sum());
    private readonly TextBox _txtSantaNames = new() { Width = 240, MaxLength = 200 };
    private readonly ComboBox _cmbSantaSize = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly CheckBox _chkSound = Check("Ton abspielen");
    private readonly TrackBar _trkVolume = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 320 };
    private readonly Label _lblVolume = new() { AutoSize = true, Margin = new Padding(8, 14, 0, 0) };
    private readonly CheckBox _chkPauseCovered = Check("Pausieren, wenn der Desktop verdeckt ist (maximiertes oder Vollbild-Fenster)");
    private readonly CheckBox _chkPauseBattery = Check("Pausieren im Akkubetrieb");

    public SettingsForm(Settings current, Action<Settings> apply, Action openEditor)
    {
        _s = current.Copy();
        _apply = apply;
        _openEditor = openEditor;

        Text = "Einstellungen – WALLPAPERmanager";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(900, 640);
        MinimumSize = new Size(780, 520);
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Color.White;
        ShowIcon = false;

        Controls.Add(_content);
        Controls.Add(_nav);
        Controls.Add(BuildBottom());

        AddPage("", "Allgemein", PageGeneral());
        AddPage("\uE7C4", "Desktops", PageDesktops());
        AddPage("", "Darstellung", PageDisplay());
        AddPage("", "Pinwand", PagePinboard());
        AddPage("", "Szenen", PageScenes());
        AddPage("\uE734", "Figuren", PageFigures());
        AddPage("", "Ton", PageSound());
        AddPage("", "Energie sparen", PageEnergy());
        AddPage("", "Info", PageInfo());

        AddPage("\uE774", "Welten", PageWorlds());
        _nav.AutoScroll = true;
        LoadValues();
        MarkBaseline();
        WireChanges();
        ShowPage(0);
    }

    // ------------------------------------------------------------ Gerüst

    private Control BuildBottom()
    {
        var p = new Panel { Dock = DockStyle.Bottom, Height = 56, Padding = new Padding(12, 12, 16, 12), BackColor = NavBack };
        var ok = new Button { Text = "OK", Width = 110, Dock = DockStyle.Right };
        var cancel = new Button { Text = "Abbrechen", Width = 110, Dock = DockStyle.Right };
        ok.Click += (_, _) => { Apply(); Close(); };
        cancel.Click += (_, _) => Close();
        _btnApply.Click += (_, _) => Apply();
        p.Controls.Add(ok);
        p.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right });
        p.Controls.Add(cancel);
        p.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right });
        p.Controls.Add(_btnApply);
        AcceptButton = ok;
        CancelButton = cancel;
        return p;
    }

    private void AddPage(string glyph, string title, Control page)
    {
        int index = _pages.Count;
        var btn = new NavButton(glyph, title);
        btn.Click += (_, _) => ShowPage(index);
        _nav.Controls.Add(btn);
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _pages.Add((btn, page));
    }

    private void ShowPage(int index)
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            _pages[i].Button.Selected = i == index;
            _pages[i].Page.Visible = i == index;
        }
    }

    /// <summary>Seite: Titel oben, darunter Abschnitte.</summary>
    private static FlowLayoutPanel Page(string title)
    {
        var f = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        f.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font("Segoe UI Semibold", 18f), Margin = new Padding(0, 0, 0, 8) });
        return f;
    }

    private static Label Section(string text) => new()
    {
        Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 11f), Margin = new Padding(0, 16, 0, 4),
    };

    private static Label Hint(string text) => new()
    {
        Text = text, AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = Color.DimGray, Margin = new Padding(22, 0, 0, 6),
    };

    private static RadioButton Radio(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 4, 3, 2) };
    private static CheckBox Check(string text) => new() { Text = text, AutoSize = true, Margin = new Padding(3, 6, 3, 2) };

    private static FlowLayoutPanel Row(params Control[] controls)
    {
        var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        r.Controls.AddRange(controls);
        return r;
    }

    // ------------------------------------------------------------ Seiten

    private Control PageGeneral()
    {
        var p = Page("Allgemein");
        p.Controls.Add(Section("Was soll auf dem Desktop laufen?"));
        p.Controls.Add(_rbClassic);
        p.Controls.Add(Hint("Ein Video in Endlosschleife oder alle Videos eines Ordners nacheinander."));
        p.Controls.Add(_rbPinboard);
        p.Controls.Add(Hint("Frei angeordnete Videos, Bilder und Ordner – gestaltet im Pinwand-Editor."));
        p.Controls.Add(_rbSingle);
        p.Controls.Add(Hint("Ein Bild oder ein Ordner mit Videos und Bildern über den ganzen Bildschirm. Am einfachsten in der Wallpaper-Sammlung einzustellen."));
        p.Controls.Add(_rbScene);
        p.Controls.Add(Hint("Animierte Themenwelten mit Tagesverlauf. Auswahl unter „Szenen“."));

        p.Controls.Add(Section("Video oder Ordner"));
        p.Controls.Add(_lblGeneralHint);
        var btnFile = new Button { Text = "Video…", Width = 90, Height = 27 };
        var btnFolder = new Button { Text = "Ordner…", Width = 90, Height = 27 };
        btnFile.Click += (_, _) => ChooseFile();
        btnFolder.Click += (_, _) => ChooseFolder();
        _txtSource.Margin = new Padding(3, 5, 6, 3);
        p.Controls.Add(Row(_txtSource, btnFile, btnFolder));
        p.Controls.Add(Hint("Die Dateien werden direkt vom Originalort abgespielt, nichts wird kopiert."));
        p.Controls.Add(_chkShuffle);
        p.Controls.Add(Hint("Gilt für Ordner: Videos in zufälliger Reihenfolge statt nach Name."));

        p.Controls.Add(Section("Start und Monitore"));
        p.Controls.Add(_chkAutostart);
        p.Controls.Add(_chkAllMonitors);
        p.Controls.Add(Hint("Jeder Monitor dekodiert sein Video selbst – mit mehreren Monitoren steigt die Last entsprechend."));
        return p;
    }

    private Control PageDesktops()
    {
        var p = Page("Desktops");
        p.Controls.Add(_chkPerDesktop);
        p.Controls.Add(Hint("Gemeint sind die virtuellen Desktops von Windows (Win + Tab). Wechselst du den Desktop, zeigt die App, was du dort zuletzt gewählt hast – Hintergrund, Notizen an oder aus, Figuren, angehaltene Rahmen und Zeitlupe. " +
                            "Alles, was du über Tray-Menü, Wallpaper-Sammlung oder Einstellungen wählst, gilt dann nur für den gerade aktiven Desktop. Ton, Bildrate, Monitore und Energie sparen gelten überall. Aus: überall dasselbe."));
        p.Controls.Add(Section("Was läuft wo?"));
        p.Controls.Add(_tblDesktops);
        p.Controls.Add(Hint("Zur Wahl stehen die Konfigurationen aus der Wallpaper-Sammlung, der normale Windows-Hintergrund oder „App hier nicht aktiv“ – dann gibt es auf diesem Desktop auch keine Notizen und keine Figuren.\n" +
                            "Ein neuer Desktop übernimmt beim ersten Besuch den gerade laufenden Hintergrund."));
        return p;
    }

    /// <summary>Eine Zeile je Windows-Desktop mit der dort geltenden Auswahl.</summary>
    private void BuildDesktopRows()
    {
        _tblDesktops.SuspendLayout();
        foreach (Control c in _tblDesktops.Controls.Cast<Control>().ToList()) c.Dispose();
        _tblDesktops.Controls.Clear();
        _desktopRows.Clear();
        var current = VirtualDesktops.Current();
        var all = VirtualDesktops.All();
        if (all.Count < 2)
            _tblDesktops.Controls.Add(new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 4, 3, 4),
                Text = "Zurzeit gibt es nur einen Windows-Desktop. Weitere legst du mit Win + Strg + D an." });
        else foreach (var (id, name) in all)
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 330, Margin = new Padding(3, 3, 3, 5) };
            var choices = new List<DesktopChoice>();
            void Add(string text, DesktopChoiceKind kind, Guid? profile = null) { combo.Items.Add(text); choices.Add(new DesktopChoice(id, kind, profile)); }

            var st = id == current ? DesktopState.Take(_s) : _s.DesktopStates.GetValueOrDefault(id);
            bool hasProfile = st != null && _s.Profiles.Any(x => x.Id == st.ProfileId);
            if (st == null) Add("Noch nicht festgelegt", DesktopChoiceKind.Keep);
            else if (!hasProfile && st.Describe() is { } own) Add("Ohne Konfiguration: " + own, DesktopChoiceKind.Own);
            foreach (var pr in _s.Profiles) Add(pr.DisplayName, DesktopChoiceKind.Profile, pr.Id);
            Add("Windows-Hintergrund", DesktopChoiceKind.Windows);
            Add("App hier nicht aktiv", DesktopChoiceKind.Inactive);

            int sel = st == null ? 0
                : st.Inactive ? choices.FindIndex(c => c.Kind == DesktopChoiceKind.Inactive)
                : st.WindowsWallpaper ? choices.FindIndex(c => c.Kind == DesktopChoiceKind.Windows)
                : hasProfile ? choices.FindIndex(c => c.ProfileId == st.ProfileId)
                : choices.FindIndex(c => c.Kind == DesktopChoiceKind.Own);
            combo.SelectedIndex = sel;   // -1, wenn dort noch gar nichts eingestellt ist
            combo.Enabled = _chkPerDesktop.Checked;
            combo.SelectedIndexChanged += (_, _) => Changed();
            _tblDesktops.Controls.Add(new Label { Text = id == current ? name + " (aktiv)" : name, AutoSize = true, MinimumSize = new Size(120, 0),
                MaximumSize = new Size(200, 0), Margin = new Padding(3, 7, 10, 3) });
            _tblDesktops.Controls.Add(combo);
            _desktopRows.Add((id, combo, sel, choices));
        }
        _tblDesktops.ResumeLayout();
    }

    /// <summary>Nach dem Übernehmen: Stand der App neu einlesen.</summary>
    public void Reload(Settings current)
    {
        _s = current.Copy();
        LoadValues();
        _btnApply.Enabled = false;
        MarkBaseline();
    }

    /// <summary>Stand ohne Änderungen des Benutzers, so wie die Felder ihn wiedergeben – Vergleichswert beim Übernehmen.</summary>
    public Settings Baseline { get; private set; } = new();
    public bool Dirty => _btnApply.Enabled;

    private void MarkBaseline()
    {
        ReadValues();
        Baseline = _s.Copy();
    }

    private Control PageDisplay()
    {
        var p = Page("Darstellung");
        p.Controls.Add(_lblDisplayHint);
        p.Controls.Add(Section("Skalierung (Video oder Ordner)"));
        foreach (var rb in _rbScale) p.Controls.Add(rb);

        p.Controls.Add(Section("Kacheln"));
        _cmbTiles.Items.Add("Automatisch (nach Seitenverhältnis)");
        for (int n = 2; n <= 6; n++) _cmbTiles.Items.Add($"{n} Kacheln");
        p.Controls.Add(Row(new Label { Text = "Anzahl:", AutoSize = true, Margin = new Padding(3, 7, 6, 3) }, _cmbTiles));
        p.Controls.Add(Hint("Automatisch: z. B. drei Hochkant-Videos vom Handy nebeneinander auf einem 16:9-Bildschirm."));
        p.Controls.Add(_chkTileDifferent);
        p.Controls.Add(Hint("Jede Kachel spielt das nächste Video im Ordner, das gerade nicht in einer anderen Kachel läuft. Jede Kachel dekodiert ihr Video selbst."));
        return p;
    }

    private Control PagePinboard()
    {
        var p = Page("Pinwand");
        var edit = new Button { Text = "Pinwand bearbeiten…", Width = 200, Height = 32, Margin = new Padding(3, 8, 3, 3) };
        edit.Click += (_, _) => _openEditor();
        p.Controls.Add(edit);
        p.Controls.Add(_lblPinInfo);

        p.Controls.Add(Section("Steuerung auf dem Desktop"));
        p.Controls.Add(_chkMouse);
        p.Controls.Add(Hint("• Mittelklick (aufs Mausrad drücken) auf einen Rahmen: anhalten bzw. wieder normal abspielen.\n" +
                            "• Alt + Linksklick oder Umschalt + Mittelklick: Rahmen-Menü – Quelle ändern, Ausschnitt verschieben/zoomen, nächstes Video (bei Ordnern), Schleife vor/zurück (0,1× bis 4×), Marker A/B. " +
                            "Alt + Linksklick wirkt nur auf Rahmen an Stellen ohne Desktop-Symbol; ein zweiter Alt + Linksklick schließt das Menü wieder.\n" +
                            "• Mausrad über einem angehaltenen Rahmen: spulen (0,1 s je Raste, mit Umschalt 1 s); über einem Rahmen in Schleife: Tempo ändern – unterhalb von 0,1× kehrt sich die Richtung um.\n" +
                            "Ein gesteuerter Rahmen lädt keine neuen Videos oder Bilder aus seinem Ordner nach und zeigt oben rechts seinen Zustand. " +
                            "Linksklick, Doppelklick und Rechtsklick auf dem Desktop bleiben unverändert."));

        p.Controls.Add(Section("Bildrate"));
        p.Controls.Add(Row(_trkFps, _lblFps));
        p.Controls.Add(Hint("Wie oft die Pinwand höchstens pro Sekunde neu gezeichnet wird. Weniger spart Grafikleistung; Videos laufen trotzdem in Echtzeit, zeigen dann aber nicht jedes Bild. Ohne bewegte Inhalte wird gar nicht neu gezeichnet."));
        return p;
    }

    private readonly TrackBar _sceneSpeed = AnimationBar(10);
    private readonly TrackBar _sceneFrequency = AnimationBar(0);
    private readonly Label _speedText = new() { AutoSize = true };
    private readonly Label _frequencyText = new() { AutoSize = true };
    private readonly Label _sceneEffect = Hint("");
    private readonly ComboBox _weather = new() { Width=230, DropDownStyle=ComboBoxStyle.DropDownList };
    private readonly TrackBar _strength = new() { Minimum=0, Maximum=100, TickFrequency=10, Width=285, Height=32, AutoSize=false };
    private readonly Label _strengthText = new() { AutoSize=true };
    private bool _readingAnimation;

    private static TrackBar AnimationBar(int min) => new()
    {
        Minimum = min, Maximum = 300, Value = 100, Width = 285, TickFrequency = 50, LargeChange = 10,
        AutoSize = false, Height = 32
    };

    private void ReadAnimation()
    {
        if (_cmbScene.SelectedIndex < 0) return;
        var kind = Scenes.All[_cmbScene.SelectedIndex];
        var a = _s.SceneAnimations.GetValueOrDefault(kind) ?? SceneAnimation.Default;
        _readingAnimation = true;
        _sceneSpeed.Value = Math.Clamp(a.Speed, 10, 300);
        _sceneFrequency.Value = Math.Clamp(a.Frequency, 0, 300);
        _weather.SelectedIndex = Math.Clamp(a.Weather,0,5);
        _strength.Value = Math.Clamp(a.Strength,0,100);
        _readingAnimation = false;
        AnimationLabels(kind, a);
    }

    private void AnimationLabels(SceneKind kind, SceneAnimation a)
    {
        _speedText.Text = $"{_sceneSpeed.Value} %";
        _frequencyText.Text = _sceneFrequency.Value == 0 ? "Aus" : $"{_sceneFrequency.Value} %";
        _sceneEffect.Text = a.Description(kind);
        _strengthText.Text = $"{_strength.Value} %";
        _strength.Enabled = _weather.SelectedIndex is >=1 and <=4;
    }

    private void EditAnimation()
    {
        if (_readingAnimation || _loading || _cmbScene.SelectedIndex < 0) return;
        var kind = Scenes.All[_cmbScene.SelectedIndex];
        var a = new SceneAnimation(_sceneSpeed.Value, _sceneFrequency.Value, _weather.SelectedIndex, _strength.Value);
        if (a == SceneAnimation.Default) _s.SceneAnimations.Remove(kind);
        else _s.SceneAnimations[kind] = a;
        AnimationLabels(kind, a);
        Changed();
    }

    private Control PageScenes()
    {
        var p = Page("Szenen");
        foreach (var k in Scenes.All) _cmbScene.Items.Add(Scenes.Name(k));
        foreach (var t in Scenes.Times) _cmbSceneTime.Items.Add(Scenes.TimeName(t));
        p.Controls.Add(Section("Motiv"));
        p.Controls.Add(Row(new Label { Text = "Szene:", AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(3, 7, 6, 3) }, _cmbScene));
        p.Controls.Add(Hint("Gilt, wenn unter „Allgemein“ die Szene gewählt ist. Eine Szene kann auch Hintergrund einer Pinwand sein (Pinwand-Editor → Hintergrund)."));
        p.Controls.Add(Section("Animation der gewählten Szene"));
        void AddSlider(string title, TrackBar bar, Label value)
        {
            p.Controls.Add(Row(new Label { Text = title, Width = 132, Margin = new Padding(3,5,0,0) }, bar, value));
            bar.ValueChanged += (_, _) => EditAnimation();
        }
        AddSlider("Geschwindigkeit", _sceneSpeed, _speedText);
        AddSlider("Häufigkeit", _sceneFrequency, _frequencyText);
        _cmbScene.SelectedIndexChanged += (_, _) => ReadAnimation();
        p.Controls.Add(_sceneEffect);
        _weather.Items.AddRange(new[] { "Wie im Motiv", "Regen", "Schnee", "Gewitter mit Blitzen", "Nebel", "Ohne Niederschlag" });
        _weather.SelectedIndexChanged += (_,_) => EditAnimation();
        p.Controls.Add(Row(new Label { Text="Wetter", Width=132 },_weather));
        AddSlider("Intensität",_strength,_strengthText);
        var reset = new Button { Text = "Diese Szene zurücksetzen", AutoSize = true };
        reset.Click += (_, _) => { _sceneSpeed.Value = 100; _sceneFrequency.Value = 100; _weather.SelectedIndex=0; _strength.Value=65; };
        p.Controls.Add(reset);
        p.Controls.Add(Section("Tageszeit"));
        p.Controls.Add(Row(new Label { Text = "Licht:", AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(3, 7, 6, 3) }, _cmbSceneTime));
        p.Controls.Add(Hint("Licht und Farben folgen der Uhrzeit oder einer festen Tageszeit. In der Piratenwelt wandert auch die Sonne."));
        p.Controls.Add(Section("Leistung"));
        p.Controls.Add(Hint("Höchstens 30 Bilder pro Sekunde in höchstens 1080 Zeilen, hochskaliert. Ist der Desktop verdeckt oder der PC gesperrt, steht die Szene still und kostet nichts."));
        return p;
    }

    private Control PageFigures()
    {
        var root = new Panel();
        var header = Page("Figuren");
        header.FlowDirection = FlowDirection.LeftToRight;
        header.Dock = DockStyle.Top;
        header.AutoScroll = false;
        header.AutoSize = true;
        var tabs = new TabControl { Dock = DockStyle.Fill };
        root.Controls.AddRange(new Control[] { tabs, header });
        FlowLayoutPanel Group(string title)
        {
            var page = new TabPage(title) { UseVisualStyleBackColor = true };
            var group = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(6),
                FlowDirection = FlowDirection.TopDown, WrapContents = false };
            page.Controls.Add(group);
            tabs.TabPages.Add(page);
            return group;
        }
        var p = Group("Figuren");
        var scenes = Group("Szenen");
        header.Controls.Add(_chkSanta);
        p.Controls.Add(Hint("Die Figuren kommen vom Bildschirmrand, spazieren kreuz und quer über den Desktop, bleiben stehen und grüßen. " +
                            "Sie laufen über jedem Hintergrund, hinter deinen Fenstern und lassen sich durchklicken. Schnell ein- und ausschalten geht auch im Tray-Menü."));
        p.Controls.Add(Section("Aktive Typen"));
        var types = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = (_types.Length + 1) / 2,
            Margin = new Padding(0, 0, 0, 10) };
        for (int i = 0; i < _types.Length; i++)
        {
            _types[i].Margin = new Padding(3, 4, 24, 4);
            types.Controls.Add(_types[i], i % 2, i / 2);
        }
        p.Controls.Add(types);
        p.Controls.Add(Row(new Label { Text = "Anzahl:", AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(3, 7, 6, 3) }, _numSantas));
        _cmbSantaSize.Format += (_, e) => e.Value = $"{e.ListItem} %";
        _cmbSantaSize.FormattingEnabled = true;
        p.Controls.Add(Row(new Label { Text = "Größe:", AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(3, 7, 6, 3) }, _cmbSantaSize));
        p.Controls.Add(Row(new Label { Text = "Namen:", AutoSize = true, MinimumSize = new Size(80, 0), Margin = new Padding(3, 7, 6, 3) }, _txtSantaNames));
        p.Controls.Add(Hint("Stehen bei den Weihnachtsfrauen auf dem Mützenrand, durch Komma getrennt. Leer lassen = keine Namen. Kurze Namen sind am besten lesbar."));
        var edit = new Button { Text = "Figuren bearbeiten …", AutoSize = true };
        edit.Click += (_, _) =>
        {
            using var editor = new CostumeEditor(_s.Costumes ?? new(), _txtSantaNames.Text,
                SelectedTypes, _chkSanta.Checked && Wardrobe.Mask(SelectedTypes) != 0 ? (int)_numSantas.Value : 0,
                (int)(_cmbSantaSize.SelectedItem ?? 100), _chkSanta.Checked && _chkSleigh.Checked, _chkFlyingWitch.Checked, _chkFlyingPirate.Checked, ReadSpecials());
            if (tabs.SelectedIndex == 1) editor.SelectScenes();
            if (editor.ShowDialog(this) != DialogResult.OK) return;
            _s.Costumes = editor.Result;
            Changed();
        };
        header.Controls.Add(edit);
        scenes.Controls.Add(_chkSleigh);
        scenes.Controls.Add(_chkFlyingWitch);
        scenes.Controls.Add(_chkFlyingPirate);
        foreach (var box in _specials) scenes.Controls.Add(box);
        scenes.Controls.Add(_solo);
        void NumberRow(string title, NumericUpDown value)
        {
            scenes.Controls.Add(Row(new Label { Text = title, Width = 210, Margin = new Padding(3, 6, 3, 0) }, value));
            value.ValueChanged += (_, _) => Changed();
        }
        NumberRow("Geschwindigkeit (%)", _speedPercent);
        NumberRow("Mittlere Pause (Sekunden)", _interval);
        scenes.Controls.Add(_effects);
        NumberRow("Lautstärke (%)", _effectVolume);
        p.Controls.Add(Hint("Die ersten Plätze bis zur gewählten Anzahl sind aktiv. Eigene Größen bleiben erhalten. Abgewählte Typen werden vorübergehend ersetzt. Ohne Auswahl laufen keine Figuren."));
        p.Controls.Add(Hint("Ist der Desktop verdeckt, der PC gesperrt oder „Pause“ gewählt, bleiben die Figuren stehen. Mit „Auf allen Monitoren anzeigen“ (Allgemein) sind sie auf allen Bildschirmen unterwegs."));
        return root;
    }

    private Control PageSound()
    {
        var p = Page("Ton");
        p.Controls.Add(_chkSound);
        p.Controls.Add(Hint("Klassisch spielt nur die erste Kachel Ton ab. Auf der Pinwand nur Elemente, bei denen im Editor „Ton“ angehakt ist."));
        p.Controls.Add(Section("Lautstärke"));
        p.Controls.Add(Row(_trkVolume, _lblVolume));
        return p;
    }

    private Control PageEnergy()
    {
        var p = Page("Energie sparen");
        p.Controls.Add(_chkPauseCovered);
        p.Controls.Add(Hint("Ist der Desktop nicht zu sehen, wird nichts dekodiert und nichts gezeichnet – die CPU-Last liegt dann bei 0 %."));
        p.Controls.Add(_chkPauseBattery);
        p.Controls.Add(Hint("Spart auf Notebooks Akku. Bei gesperrtem PC wird immer pausiert."));
        return p;
    }

    private Control PageInfo()
    {
        var p = Page("Info");
        p.Controls.Add(new Label { Text = $"WALLPAPERmanager {AppVersion.Display}", AutoSize = true, Font = new Font("Segoe UI", 12f), Margin = new Padding(0, 4, 0, 2) });
        p.Controls.Add(new Label { Text = "Videos und Bilder als Desktop-Hintergrund", AutoSize = true, ForeColor = Color.DimGray });

        var changes = new Button { Text = "Änderungen anzeigen…", Width = 200, Height = 30, Margin = new Padding(3, 16, 3, 3) };
        changes.Click += (_, _) => new AboutForm().Show(this);
        var log = new Button { Text = "Fehlerprotokoll öffnen", Width = 200, Height = 30 };
        log.Click += (_, _) => OpenPath(Path.Combine(Path.GetTempPath(), "WALLPAPERmanager.log"));
        var folder = new Button { Text = "Einstellungsordner öffnen", Width = 200, Height = 30 };
        folder.Click += (_, _) => OpenPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WALLPAPERmanager"));
        p.Controls.Add(changes);
        p.Controls.Add(log);
        p.Controls.Add(folder);
        p.Controls.Add(Hint("Gespeichert werden nur die Einstellungen (settings.json) – keine Videos, keine Kopien, kein Cache."));
        return p;
    }

    private void OpenPath(string path)
    {
        if (File.Exists(path) || Directory.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else
            MessageBox.Show(this, "Noch nicht vorhanden:\n" + path, "WALLPAPERmanager", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ------------------------------------------------------------ Werte

    private void LoadValues()
    {
        _loading = true;
        RefreshWorlds();
        _rbClassic.Checked = _s.Mode == WallpaperMode.Classic;
        _rbPinboard.Checked = _s.Mode == WallpaperMode.Pinboard;
        _rbSingle.Checked = _s.Mode == WallpaperMode.Single;
        _rbScene.Checked = _s.Mode == WallpaperMode.Scene;
        _cmbScene.SelectedIndex = Math.Max(0, Array.IndexOf(Scenes.All, _s.Scene));
        ReadAnimation();
        _cmbSceneTime.SelectedIndex = Math.Max(0, Array.IndexOf(Scenes.Times, _s.SceneTime));
        _txtSource.Text = _s.Source ?? "";
        _chkShuffle.Checked = _s.Shuffle;
        _chkPerDesktop.Checked = _s.PerDesktop;
        BuildDesktopRows();
        _chkAllMonitors.Checked = _s.AllMonitors;
        try { _chkAutostart.Checked = Settings.Autostart; } catch { }
        _rbScale[(int)_s.Scale].Checked = true;
        _cmbTiles.SelectedIndex = _s.TileCount <= 0 ? 0 : Math.Clamp(_s.TileCount - 1, 1, 5);
        _chkTileDifferent.Checked = _s.TileDifferent;
        _trkFps.Value = Math.Clamp(_s.PinboardFps, _trkFps.Minimum, _trkFps.Maximum);
        _chkMouse.Checked = _s.PinboardMouseControl;
        _chkSanta.Checked = _s.SantaEnabled;
        _chkSleigh.Checked = _s.SantaSleigh;
        _chkFlyingWitch.Checked = _s.FlyingWitch;
        _chkFlyingPirate.Checked = _s.FlyingPirate;
        var special = _s.Specials ?? new();
        for (int i = 0; i < _specials.Length; i++) _specials[i].Checked = special.Active(Wardrobe.CannonSlot + 1 + i);
        _solo.Checked = special.Solo;
        _effects.Checked = special.Sound;
        _speedPercent.Value = Math.Clamp(special.Speed, 25, 250);
        _interval.Value = Math.Clamp(special.Pause, 1, 180);
        _effectVolume.Value = Math.Clamp(special.Volume, 0, 100);
        for (int i = 0; i < _types.Length; i++) _types[i].Checked = (Wardrobe.Mask(_s.SantaFigures) & (1 << i)) != 0;
        _txtSantaNames.Text = _s.SantaNames;
        _numSantas.Value = Math.Clamp(_s.SantaCount, 1, Settings.MaxSantas);
        int percent = Settings.SantaPercent(_s.SantaSize);
        _cmbSantaSize.Items.Clear();
        for (int step = 10; step <= Settings.MaxSantaPercent; step += 10)
        {
            _cmbSantaSize.Items.Add(step);
            if (step == 60 && percent == 65) _cmbSantaSize.Items.Add(65);
        }
        _cmbSantaSize.SelectedItem = percent;
        _chkSound.Checked = !_s.Mute;
        _trkVolume.Value = (int)Math.Round(Math.Clamp(_s.Volume, 0, 1) * 100);
        _chkPauseCovered.Checked = _s.PauseWhenCovered;
        _chkPauseBattery.Checked = _s.PauseOnBattery;
        int n = _s.Pinboard.Items.Count;
        _lblPinInfo.Text = n == 0 ? "Die Pinwand ist noch leer." : $"Die Pinwand enthält {n} Element{(n == 1 ? "" : "e")}.";
        _loading = false;
        UpdateDependent();
    }

    private void ReadValues()
    {
        _s.Mode = _rbPinboard.Checked ? WallpaperMode.Pinboard : _rbSingle.Checked ? WallpaperMode.Single
                : _rbScene.Checked ? WallpaperMode.Scene : WallpaperMode.Classic;
        _s.Scene = Scenes.All[Math.Max(0, _cmbScene.SelectedIndex)];
        _s.SceneTime = Scenes.Times[Math.Max(0, _cmbSceneTime.SelectedIndex)];
        _s.Source = string.IsNullOrWhiteSpace(_txtSource.Text) ? null : _txtSource.Text;
        _s.Shuffle = _chkShuffle.Checked;
        _s.PerDesktop = _chkPerDesktop.Checked;
        _s.DesktopChoices = _desktopRows.Where(r => r.Combo.SelectedIndex != r.Initial && r.Combo.SelectedIndex >= 0)
                                        .Select(r => r.Choices[r.Combo.SelectedIndex]).ToList();
        _s.AllMonitors = _chkAllMonitors.Checked;
        _s.Scale = (ScaleMode)Array.FindIndex(_rbScale, r => r.Checked);
        _s.TileCount = _cmbTiles.SelectedIndex <= 0 ? 0 : _cmbTiles.SelectedIndex + 1;
        _s.TileDifferent = _chkTileDifferent.Checked;
        _s.PinboardFps = _trkFps.Value;
        _s.PinboardMouseControl = _chkMouse.Checked;
        _s.SantaEnabled = _chkSanta.Checked;
        _s.SantaSleigh = _chkSleigh.Checked;
        _s.FlyingWitch = _chkFlyingWitch.Checked;
        _s.FlyingPirate = _chkFlyingPirate.Checked;
        _s.Specials = ReadSpecials();
        _s.SantaFigures = SelectedTypes;
        _s.SantaNames = _txtSantaNames.Text.Trim();
        _s.SantaCount = (int)_numSantas.Value;
        if (_cmbSantaSize.SelectedItem is int size && size != Settings.SantaPercent(_s.SantaSize))
            _s.SantaSize = size;
        _s.Mute = !_chkSound.Checked;
        _s.Volume = _trkVolume.Value / 100.0;
        _s.PauseWhenCovered = _chkPauseCovered.Checked;
        _s.PauseOnBattery = _chkPauseBattery.Checked;
    }

    private void WireChanges()
    {
        _cmbScene.SelectedIndexChanged += (_, _) => Changed();
        _cmbSceneTime.SelectedIndexChanged += (_, _) => Changed();
        foreach (var c in new Control[] { _rbClassic, _rbPinboard, _rbSingle, _rbScene, _chkShuffle, _chkMouse, _chkPerDesktop, _chkAllMonitors, _chkAutostart, _chkTileDifferent, _chkSanta, _chkSleigh, _chkFlyingWitch, _chkFlyingPirate, _solo, _effects, _chkSound, _chkPauseCovered, _chkPauseBattery }.Concat(_rbScale))
        {
            if (c is RadioButton rb) rb.CheckedChanged += (_, _) => Changed();
            else if (c is CheckBox cb) cb.CheckedChanged += (_, _) => Changed();
        }
        _cmbTiles.SelectedIndexChanged += (_, _) => Changed();
        _numSantas.ValueChanged += (_, _) => Changed();
        foreach (var box in _types.Concat(_specials)) box.CheckedChanged += (_, _) => Changed();
        _txtSantaNames.TextChanged += (_, _) => Changed();
        _cmbSantaSize.SelectedIndexChanged += (_, _) => Changed();
        _trkFps.ValueChanged += (_, _) => Changed();
        _trkVolume.ValueChanged += (_, _) => Changed();
        _txtSource.TextChanged += (_, _) => Changed();
    }

    private void Changed()
    {
        if (_loading) return;
        _btnApply.Enabled = true;
        UpdateDependent();
    }

    /// <summary>Abhängige Felder aktivieren/deaktivieren und Anzeigen aktualisieren.</summary>
    private void UpdateDependent()
    {
        bool tiles = _rbScale[(int)ScaleMode.Tile].Checked;
        // Als Ordner gilt alles, was keine Videodatei ist – auch wenn das Laufwerk gerade nicht erreichbar ist
        string src = _txtSource.Text;
        bool folder = !string.IsNullOrWhiteSpace(src) && !Playlist.IsVideo(src);
        foreach (var r in _desktopRows) r.Combo.Enabled = _chkPerDesktop.Checked;
        bool classic = _rbClassic.Checked;
        foreach (var rb in _rbScale) rb.Enabled = classic;
        _cmbTiles.Enabled = classic && tiles;
        _chkTileDifferent.Enabled = classic && tiles && folder;
        _chkShuffle.Enabled = classic && folder;
        _lblDisplayHint.Visible = !classic;
        _lblGeneralHint.Visible = !classic;
        _trkVolume.Enabled = _chkSound.Checked;
        _txtSantaNames.Enabled = _chkSanta.Checked;
        foreach (var box in _types) box.Enabled = _chkSanta.Checked;
        _numSantas.Enabled = _chkSleigh.Enabled = _chkSanta.Checked;
        _cmbSantaSize.Enabled = _chkSanta.Checked || _chkFlyingWitch.Checked || _chkFlyingPirate.Checked || _specials.Any(box => box.Checked);
        _effectVolume.Enabled = _effects.Checked;
        _lblFps.Text = $"{_trkFps.Value} Bilder/s";
        _lblVolume.Text = $"{_trkVolume.Value} %";
    }

    private void Apply()
    {
        if (!_btnApply.Enabled) return;
        ReadValues();
        try { if (Settings.Autostart != _chkAutostart.Checked) Settings.Autostart = _chkAutostart.Checked; }
        catch (Exception ex) { MessageBox.Show(this, "Autostart konnte nicht geändert werden:\n" + ex.Message, "WALLPAPERmanager"); }
        _apply(_s);
        _btnApply.Enabled = false;
    }

    private void ChooseFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Video als Hintergrund wählen",
            Filter = "Videos|" + string.Join(";", Playlist.Extensions.Select(e => "*" + e)) + "|Alle Dateien|*.*",
        };
        if (File.Exists(_txtSource.Text)) dlg.InitialDirectory = Path.GetDirectoryName(_txtSource.Text);
        else if (Directory.Exists(_txtSource.Text)) dlg.InitialDirectory = _txtSource.Text;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _txtSource.Text = dlg.FileName;
        _rbClassic.Checked = true;
    }

    private void ChooseFolder()
    {
        using var dlg = new FolderBrowserDialog { Description = "Ordner mit Videos wählen", UseDescriptionForTitle = true };
        if (Directory.Exists(_txtSource.Text)) dlg.SelectedPath = _txtSource.Text;
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (!Directory.EnumerateFiles(dlg.SelectedPath).Any(Playlist.IsVideo))
        {
            MessageBox.Show(this, "In diesem Ordner wurden keine Videos gefunden.", "WALLPAPERmanager", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _txtSource.Text = dlg.SelectedPath;
        _rbClassic.Checked = true;
    }

    /// <summary>Die Pinwand ändert der Editor; nach dem Speichern dort hier die Anzeige aktualisieren.</summary>
    public void RefreshPinboardInfo(Settings current)
    {
        _s.Pinboard = current.Pinboard;
        int n = _s.Pinboard.Items.Count;
        _lblPinInfo.Text = n == 0 ? "Die Pinwand ist noch leer." : $"Die Pinwand enthält {n} Element{(n == 1 ? "" : "e")}.";
        if (current.Mode != _s.Mode && !_btnApply.Enabled)
        {
            _loading = true;
            _s.Mode = current.Mode;
            _rbClassic.Checked = current.Mode == WallpaperMode.Classic;
            _rbPinboard.Checked = current.Mode == WallpaperMode.Pinboard;
            _rbSingle.Checked = current.Mode == WallpaperMode.Single;
            _rbScene.Checked = current.Mode == WallpaperMode.Scene;
            _loading = false;
        }
    }

    // ------------------------------------------------------------ Navigationsknopf

    private sealed class NavButton : Control
    {
        private readonly string _glyph;
        private bool _hover, _selected;

        public NavButton(string glyph, string text)
        {
            _glyph = glyph;
            Text = text;
            Size = new Size(192, 40);
            Margin = new Padding(0, 1, 0, 1);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = NavBack;
        }

        public bool Selected
        {
            get => _selected;
            set { if (_selected != value) { _selected = value; Invalidate(); } }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(NavBack);
            if (_selected || _hover)
            {
                using var path = Rounded(new Rectangle(2, 2, Width - 5, Height - 5), 6);
                using var b = new SolidBrush(_selected ? Color.FromArgb(230, 230, 230) : Color.FromArgb(236, 236, 236));
                g.FillPath(b, path);
            }
            if (_selected)
            {
                using var bar = Rounded(new Rectangle(3, Height / 2 - 8, 3, 16), 1);
                using var ab = new SolidBrush(Accent);
                g.FillPath(ab, bar);
            }
            using var icon = new Font(IconFont, 13f);
            TextRenderer.DrawText(g, _glyph, icon, new Rectangle(14, 0, 28, Height), Color.FromArgb(40, 40, 40),
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            using var f = new Font("Segoe UI", 10f, _selected ? FontStyle.Bold : FontStyle.Regular);
            TextRenderer.DrawText(g, Text, f, new Rectangle(50, 0, Width - 52, Height), Color.FromArgb(30, 30, 30),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
