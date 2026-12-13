namespace WALLPAPERmanager;

/// <summary>
/// Einstellungen einer Wallpaper-Konfiguration: Name (optional), Art und die passenden Optionen.
/// DialogResult.OK = speichern, DialogResult.Abort = löschen.
/// </summary>
internal sealed class ProfileEditForm : Form
{
    private readonly WallpaperProfile _p;   // Arbeitskopie
    private bool _loading;

    private readonly TextBox _txtName = new() { Width = 380, PlaceholderText = "optional, z. B. „Urlaub 2025“" };
    private readonly RadioButton _rbPinboard = Radio("Pinwand");
    private readonly RadioButton _rbImage = Radio("Bild");
    private readonly RadioButton _rbVideo = Radio("Video");
    private readonly RadioButton _rbFolder = Radio("Ordner (Videos und/oder Bilder)");
    private readonly RadioButton _rbScene = Radio("Szene (bewegt, live gerechnet)");
    private readonly TextBox _txtSource = new() { ReadOnly = true, Width = 300, BackColor = Color.White };
    private readonly Button _btnSource = new() { Text = "Wählen…", Width = 90, Height = 27 };
    private readonly Label _lblSourceCaption = Caption("Quelle");

    // Pinwand
    private readonly Label _lblPinInfo = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 3) };
    private readonly Button _btnEditPin = new() { Text = "Pinwand bearbeiten…", Width = 190, Height = 30 };
    // Bild / Ordner-Vollbild
    private readonly ComboBox _cmbFit = Combo("Füllen (zuschneiden)", "Einpassen (ganz zeigen)");
    // Video
    private readonly ComboBox _cmbScale = Combo("Füllen (zuschneiden)", "Einpassen (Balken)", "Strecken", "Kacheln (nebeneinander)");
    private readonly ComboBox _cmbTiles = Combo("Automatisch (nach Seitenverhältnis)", "2", "3", "4", "5", "6");
    // Ordner
    private readonly RadioButton _rbFull = Radio("Vollbild – Videos und Bilder nacheinander");
    private readonly RadioButton _rbTiles = Radio("Kacheln – mehrere Videos nebeneinander");
    private readonly ComboBox _cmbOrder = Combo("Nach Name (Ordnerreihenfolge)", "Zufällig");
    private readonly NumericUpDown _numSeconds = new() { Minimum = 1, Maximum = 3600, Width = 80 };
    private readonly CheckBox _chkDifferent = new() { Text = "Verschiedene Videos in den Kacheln", AutoSize = true };
    // Szene
    private readonly ComboBox _cmbScene = Combo(Scenes.All.Select(Scenes.Name).ToArray());
    private readonly ComboBox _cmbSceneTime = Combo(Scenes.Times.Select(Scenes.TimeName).ToArray());

    private readonly FlowLayoutPanel _pinPanel = Section(), _imagePanel = Section(), _videoPanel = Section(), _folderPanel = Section(), _scenePanel = Section();
    private readonly PictureBox _preview = new() { Size = new Size(320, 180), SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black, Margin = new Padding(3, 4, 3, 3) };

    public WallpaperProfile Result => _p;

    private readonly IProfileHost? _host;
    private bool _liveChanged;   // Desktop zeigt per Live-Vorschau einen noch nicht gespeicherten Stand

    public ProfileEditForm(WallpaperProfile profile, bool isNew, IProfileHost? host = null)
    {
        _p = profile.Clone();
        _host = host;
        FormClosed += (_, _) => { if (_liveChanged && DialogResult != DialogResult.OK) _host?.RestoreActiveProfile(); };
        Text = isNew ? "Neue Konfiguration" : $"Konfiguration – {profile.DisplayName}";
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(820, 640);
        MinimumSize = new Size(760, 560);
        Font = new Font("Segoe UI", 9.5f);
        ShowIcon = false;
        ShowInTaskbar = false;
        MaximizeBox = false;
        MinimizeBox = false;

        var left = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16, 10, 8, 8) };
        left.Controls.Add(Caption("Name"));
        left.Controls.Add(_txtName);
        left.Controls.Add(Caption("Art"));
        left.Controls.Add(Row(_rbPinboard, _rbImage, _rbVideo));
        left.Controls.Add(_rbFolder);
        left.Controls.Add(_rbScene);
        left.Controls.Add(_lblSourceCaption);
        _txtSource.Margin = new Padding(3, 5, 6, 3);
        left.Controls.Add(Row(_txtSource, _btnSource));

        // Pinwand
        _pinPanel.Controls.Add(Caption("Pinwand"));
        _pinPanel.Controls.Add(_lblPinInfo);
        _pinPanel.Controls.Add(_btnEditPin);
        // Bild
        _imagePanel.Controls.Add(Caption("Darstellung"));
        _imagePanel.Controls.Add(_cmbFit);
        // Video
        _videoPanel.Controls.Add(Caption("Skalierung"));
        _videoPanel.Controls.Add(_cmbScale);
        _videoPanel.Controls.Add(Row(Label("Anzahl Kacheln:"), _cmbTiles));
        // Ordner
        _folderPanel.Controls.Add(Caption("Darstellung"));
        _folderPanel.Controls.Add(_rbFull);
        _folderPanel.Controls.Add(_rbTiles);
        _folderPanel.Controls.Add(Row(Label("Reihenfolge:"), _cmbOrder));
        _folderPanel.Controls.Add(Row(Label("Vollbild:"), _cmbFitFolder));
        _folderPanel.Controls.Add(Row(Label("Bilder anzeigen (s):"), _numSeconds));
        _folderPanel.Controls.Add(Row(Label("Kacheln:"), _cmbTilesFolder));
        _folderPanel.Controls.Add(_chkDifferent);
        // Szene
        _scenePanel.Controls.Add(Caption("Szene"));
        _scenePanel.Controls.Add(Row(Label("Motiv:"), _cmbScene));
        _scenePanel.Controls.Add(Row(Label("Tageszeit:"), _cmbSceneTime));
        _scenePanel.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 8, 3, 3),
            Text = "Die Szene wird auf der Grafikkarte gerechnet – keine Dateien, kein Download. Im Tagesverlauf folgen " +
                   "Licht und Farben dem Sonnenstand: Morgenrot, Tag, Abendrot, Nacht mit Sternen.",
        });
        foreach (var p in new[] { _pinPanel, _imagePanel, _videoPanel, _folderPanel, _scenePanel }) left.Controls.Add(p);

        var right = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 350, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(8, 10, 12, 8) };
        right.Controls.Add(Caption("Vorschau"));
        right.Controls.Add(_preview);
        var refresh = new Button { Text = "Vorschau aktualisieren", Width = 190, Height = 28 };
        refresh.Click += (_, _) => RefreshPreview();
        right.Controls.Add(refresh);
        right.Controls.Add(new Label
        {
            AutoSize = true, MaximumSize = new Size(320, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 12, 3, 3),
            Text = "Linksklick auf die Kachel in der Sammlung aktiviert diese Konfiguration. Die Dateien werden direkt " +
                   "vom Originalort abgespielt; gespeichert wird nur dieses kleine Vorschaubild.",
        });

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, Padding = new Padding(14, 11, 14, 11), BackColor = Color.FromArgb(243, 243, 243) };
        var ok = new Button { Text = "Speichern", Width = 110, Dock = DockStyle.Right };
        var cancel = new Button { Text = "Abbrechen", Width = 110, Dock = DockStyle.Right, DialogResult = DialogResult.Cancel };
        ok.Click += (_, _) => { if (ValidateInput(out var msg)) { DialogResult = DialogResult.OK; Close(); } else MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); };
        bottom.Controls.Add(ok);
        bottom.Controls.Add(new Panel { Width = 8, Dock = DockStyle.Right });
        bottom.Controls.Add(cancel);
        if (!isNew)
        {
            var del = new Button { Text = "Löschen", Width = 100, Dock = DockStyle.Left };
            del.Click += (_, _) =>
            {
                if (MessageBox.Show(this, $"Konfiguration „{_p.DisplayName}“ löschen?\n(Die Dateien selbst bleiben unverändert.)", Text,
                        MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                { DialogResult = DialogResult.Abort; Close(); }
            };
            bottom.Controls.Add(del);
        }
        AcceptButton = ok;
        CancelButton = cancel;

        Controls.Add(left);
        Controls.Add(right);
        Controls.Add(bottom);

        LoadValues();
        Wire();
        UpdateVisibility();
        UpdatePreview();
    }

    // Ordner hat eigene Auswahlfelder (gleiche Inhalte wie bei Bild/Video)
    private readonly ComboBox _cmbFitFolder = Combo("Füllen (zuschneiden)", "Einpassen (ganz zeigen)");
    private readonly ComboBox _cmbTilesFolder = Combo("Automatisch (nach Seitenverhältnis)", "2", "3", "4", "5", "6");

    // ------------------------------------------------------------ Werte

    private void LoadValues()
    {
        _loading = true;
        _txtName.Text = _p.Name ?? "";
        _rbPinboard.Checked = _p.Kind == ProfileKind.Pinboard;
        _rbImage.Checked = _p.Kind == ProfileKind.Image;
        _rbVideo.Checked = _p.Kind == ProfileKind.Video;
        _rbFolder.Checked = _p.Kind == ProfileKind.Folder;
        _rbScene.Checked = _p.Kind == ProfileKind.Scene;
        _cmbScene.SelectedIndex = Math.Max(0, Array.IndexOf(Scenes.All, _p.Scene));
        _cmbSceneTime.SelectedIndex = Math.Max(0, Array.IndexOf(Scenes.Times, _p.SceneTime));
        _txtSource.Text = _p.Source ?? "";
        _cmbFit.SelectedIndex = _cmbFitFolder.SelectedIndex = _p.Fit == PinFit.Fit ? 1 : 0;
        _cmbScale.SelectedIndex = (int)_p.Scale;
        _cmbTiles.SelectedIndex = _cmbTilesFolder.SelectedIndex = _p.TileCount <= 0 ? 0 : Math.Clamp(_p.TileCount - 1, 1, 5);
        _rbFull.Checked = !_p.FolderTiles;
        _rbTiles.Checked = _p.FolderTiles;
        _cmbOrder.SelectedIndex = _p.Shuffle ? 1 : 0;
        _numSeconds.Value = Math.Clamp(_p.ImageSeconds, 1, 3600);
        _chkDifferent.Checked = _p.TileDifferent;
        _loading = false;
        UpdatePinInfo();
    }

    private void ReadValues()
    {
        _p.Name = string.IsNullOrWhiteSpace(_txtName.Text) ? null : _txtName.Text.Trim();
        _p.Kind = _rbPinboard.Checked ? ProfileKind.Pinboard : _rbImage.Checked ? ProfileKind.Image : _rbVideo.Checked ? ProfileKind.Video
                : _rbScene.Checked ? ProfileKind.Scene : ProfileKind.Folder;
        _p.Source = string.IsNullOrWhiteSpace(_txtSource.Text) ? null : _txtSource.Text;
        switch (_p.Kind)
        {
            case ProfileKind.Image:
                _p.Fit = _cmbFit.SelectedIndex == 1 ? PinFit.Fit : PinFit.Fill;
                break;
            case ProfileKind.Video:
                _p.Scale = (ScaleMode)_cmbScale.SelectedIndex;
                _p.TileCount = _cmbTiles.SelectedIndex <= 0 ? 0 : _cmbTiles.SelectedIndex + 1;
                break;
            case ProfileKind.Folder:
                _p.FolderTiles = _rbTiles.Checked;
                _p.Shuffle = _cmbOrder.SelectedIndex == 1;
                _p.Fit = _cmbFitFolder.SelectedIndex == 1 ? PinFit.Fit : PinFit.Fill;
                _p.ImageSeconds = (int)_numSeconds.Value;
                _p.TileCount = _cmbTilesFolder.SelectedIndex <= 0 ? 0 : _cmbTilesFolder.SelectedIndex + 1;
                _p.TileDifferent = _chkDifferent.Checked;
                break;
            case ProfileKind.Scene:
                _p.Scene = Scenes.All[Math.Max(0, _cmbScene.SelectedIndex)];
                _p.SceneTime = Scenes.Times[Math.Max(0, _cmbSceneTime.SelectedIndex)];
                break;
        }
    }

    private bool ValidateInput(out string message)
    {
        ReadValues();
        message = "";
        switch (_p.Kind)
        {
            case ProfileKind.Pinboard when !_p.Pinboard.HasContent:
                message = "Die Pinwand ist noch leer – bitte zuerst „Pinwand bearbeiten…“.";
                return false;
            case ProfileKind.Image or ProfileKind.Video or ProfileKind.Folder when string.IsNullOrEmpty(_p.Source):
                message = "Bitte eine Quelle wählen.";
                return false;
            case ProfileKind.Image when !Playlist.IsImage(_p.Source!):
                message = "Die Quelle ist kein Bild.";
                return false;
            case ProfileKind.Video when !Playlist.IsVideo(_p.Source!):
                message = "Die Quelle ist kein Video.";
                return false;
            case ProfileKind.Folder when Playlist.IsVideo(_p.Source!) || Playlist.IsImage(_p.Source!):
                message = "Die Quelle ist kein Ordner.";
                return false;
        }
        return true;
    }

    // ------------------------------------------------------------ Verhalten

    private void Wire()
    {
        foreach (var rb in new[] { _rbPinboard, _rbImage, _rbVideo, _rbFolder, _rbScene, _rbFull, _rbTiles })
            rb.CheckedChanged += (_, _) => { if (!_loading && ((RadioButton)rb).Checked) { UpdateVisibility(); UpdatePreview(); } };
        foreach (var cb in new[] { _cmbFit, _cmbScale, _cmbTiles, _cmbFitFolder, _cmbTilesFolder, _cmbOrder, _cmbScene, _cmbSceneTime })
            cb.SelectedIndexChanged += (_, _) => { if (!_loading) { UpdateVisibility(); UpdatePreview(); } };
        _chkDifferent.CheckedChanged += (_, _) => { if (!_loading) UpdatePreview(); };
        _btnSource.Click += (_, _) => ChooseSource();
        _btnEditPin.Click += (_, _) => EditPinboard();
    }

    private void UpdateVisibility()
    {
        bool pin = _rbPinboard.Checked, image = _rbImage.Checked, video = _rbVideo.Checked, folder = _rbFolder.Checked, scene = _rbScene.Checked;
        _pinPanel.Visible = pin;
        _imagePanel.Visible = image;
        _videoPanel.Visible = video;
        _folderPanel.Visible = folder;
        _scenePanel.Visible = scene;
        _lblSourceCaption.Visible = _txtSource.Parent!.Visible = !pin && !scene;
        _lblSourceCaption.Text = image ? "Bild" : video ? "Video" : "Ordner";
        _cmbTiles.Enabled = _cmbScale.SelectedIndex == (int)ScaleMode.Tile;
        bool tiles = _rbTiles.Checked;
        _cmbFitFolder.Enabled = _numSeconds.Enabled = !tiles;
        _cmbTilesFolder.Enabled = _chkDifferent.Enabled = tiles;
    }

    private void UpdatePinInfo()
    {
        int n = _p.Pinboard.Items.Count;
        _lblPinInfo.Text = n == 0 ? "Die Pinwand ist noch leer." : $"Die Pinwand enthält {n} Element{(n == 1 ? "" : "e")}.";
    }

    private void UpdatePreview()
    {
        ReadValues();
        var old = _preview.Image;
        try
        {
            // nur anzeigen, nicht speichern (das passiert beim Speichern der Konfiguration)
            var tmp = _p.Clone();
            tmp.Id = Guid.Empty;
            _preview.Image = ProfilePreview.RenderOnly(tmp);

        }
        catch { _preview.Image = null; }
        old?.Dispose();
    }

    private void ChooseSource()
    {
        string cur = _txtSource.Text;
        if (_rbFolder.Checked)
        {
            using var dlg = new FolderBrowserDialog { Description = "Ordner mit Videos und/oder Bildern wählen", UseDescriptionForTitle = true };
            if (Directory.Exists(cur)) dlg.SelectedPath = cur;
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtSource.Text = dlg.SelectedPath;
        }
        else
        {
            var exts = _rbImage.Checked ? Playlist.ImageExtensions : Playlist.Extensions;
            using var dlg = new OpenFileDialog
            {
                Title = _rbImage.Checked ? "Bild wählen" : "Video wählen",
                Filter = (_rbImage.Checked ? "Bilder|" : "Videos|") + string.Join(";", exts.Select(x => "*" + x)) + "|Alle Dateien|*.*",
            };
            if (File.Exists(cur)) dlg.InitialDirectory = Path.GetDirectoryName(cur);
            if (dlg.ShowDialog(this) == DialogResult.OK) _txtSource.Text = dlg.FileName;
        }
        UpdatePreview();
    }

    private void EditPinboard()
    {
        var screen = Screen.PrimaryScreen!.Bounds.Size;
        // Live-Vorschau auf dem Desktop nur, wenn diese Konfiguration gerade aktiv ist
        var live = _host?.LivePinboardPreview(_p.Id);
        using var ed = new PinboardEditor(_p.Pinboard, screen, live ?? (_ => { }), liveAvailable: live != null);
        if (ed.ShowDialog(this) == DialogResult.OK)
        {
            _p.Pinboard = ed.Result.Clone();
            if (live != null) _liveChanged = true;   // endgültig erst mit "Speichern"; "Abbrechen" stellt zurück
            UpdatePinInfo();
            UpdatePreview();
        }
        else if (live != null) _host!.RestoreActiveProfile();
    }

    /// <summary>"Vorschau aktualisieren": Vorschaubilder und Ordnerinhalte frisch laden (z. B. wenn ein
    /// Laufwerk vorher nicht erreichbar war) und neu zeichnen.</summary>
    private void RefreshPreview()
    {
        ReadValues();
        ShellThumbnail.Invalidate(_p.Source);
        ShellThumbnail.Invalidate(_p.Pinboard.BackgroundImage);
        foreach (var i in _p.Pinboard.Items) ShellThumbnail.Invalidate(i.Source);
        UpdatePreview();
    }

    // ------------------------------------------------------------ Bausteine

    private static RadioButton Radio(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 4, 12, 2) };
    private static Label Caption(string t) => new() { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(3, 14, 3, 4) };
    private static Label Label(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 7, 6, 3), MinimumSize = new Size(130, 0) };
    private static ComboBox Combo(params string[] items)
    {
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
        c.Items.AddRange(items);
        return c;
    }
    private static FlowLayoutPanel Section() => new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = new Padding(0) };
    private static FlowLayoutPanel Row(params Control[] cs)
    {
        var r = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 2, 0, 2) };
        r.Controls.AddRange(cs);
        return r;
    }
}
