using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;
using static WALLPAPERmanager.Native;
using Timer = System.Windows.Forms.Timer;

namespace WALLPAPERmanager;

/// <summary>Tray-Anwendung: Menü, Einstellungen, Pausieren wenn der Desktop nicht sichtbar ist.</summary>
internal sealed class App : ApplicationContext
{
    private readonly Settings _s = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly List<IWallpaperSurface> _windows = new();   // pro Monitor: Kacheln oder Pinwand
    private readonly SynchronizationContext _ui;
    private readonly Timer _watchTimer = new() { Interval = 1000 };
    private readonly Timer _rebuildTimer = new() { Interval = 1500 };
    private readonly ShellWatcher _shellWatcher;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private bool _locked;

    private ToolStripMenuItem _miPause = null!, _miCurrent = null!;

    public App(bool openEditor = false)
    {
        if (openEditor) Application.Idle += OpenEditorOnce;
        _ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _tray = new NotifyIcon { Icon = CreateIcon(), Visible = true, Text = "WALLPAPERmanager" };
        _tray.ContextMenuStrip = BuildMenu();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) TogglePause(); };

        _watchTimer.Tick += (_, _) => CheckVisibility();
        _rebuildTimer.Tick += (_, _) => { _rebuildTimer.Stop(); RebuildWindows(); };

        _shellWatcher = new ShellWatcher(() => ScheduleRebuild());   // Explorer neu gestartet
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        RebuildWindows();
        _watchTimer.Start();

        if (string.IsNullOrEmpty(_s.Source) && _s.Mode == WallpaperMode.Classic)
            _tray.ShowBalloonTip(5000, "WALLPAPERmanager",
                "Rechtsklick auf das Symbol → Video oder Ordner wählen.", ToolTipIcon.Info);
    }

    private bool HasContent => _s.Mode == WallpaperMode.Pinboard
        ? _s.Pinboard.Items.Count > 0 || !string.IsNullOrEmpty(_s.Pinboard.BackgroundImage)
        : !string.IsNullOrEmpty(_s.Source);

    private IWallpaperSurface CreateSurface(Screen screen)
    {
        if (_s.Mode == WallpaperMode.Classic) return new TileGroup(screen.Bounds, _s);
        var r = new PinboardRenderer(screen.Bounds, _s.Pinboard, _s);
        r.Failed += () => _ui.Post(_ => ScheduleRebuild(), null);
        return r;
    }

    /// <summary>Live-Vorschau aus dem Editor: Layout an alle Pinwände geben (ohne Neuaufbau).</summary>
    public void ApplyPinboard(PinboardLayout layout)
    {
        _s.Pinboard = layout.Clone();
        if (_s.Mode != WallpaperMode.Pinboard) { _s.Mode = WallpaperMode.Pinboard; RebuildWindows(); return; }
        if (_windows.Count == 0) { RebuildWindows(); return; }
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
    }

    // ------------------------------------------------------------ Fenster

    private void RebuildWindows()
    {
        foreach (var w in _windows) w.Dispose();
        _windows.Clear();

        if (HasContent)
        {
            var screens = _s.AllMonitors ? Screen.AllScreens : new[] { Screen.PrimaryScreen! };
            foreach (var screen in screens)
            {
                var w = CreateSurface(screen);
                w.CurrentChanged += () => _ui.Post(_ => UpdateCurrentInfo(), null);
                try
                {
                    if (w.Start()) _windows.Add(w);
                    else { Log.Write("Desktop-Fenster nicht gefunden"); w.Dispose(); }
                }
                catch (Exception ex)
                {
                    Log.Write("Start fehlgeschlagen: " + ex);
                    w.Dispose();
                    _tray.ShowBalloonTip(5000, "WALLPAPERmanager", "Fehler beim Start: " + ex.Message, ToolTipIcon.Error);
                }
            }
        }
        if (_windows.Count == 0) RefreshWallpaper();
        CheckVisibility();
        UpdateCurrentInfo();
    }

    private void ScheduleRebuild()
    {
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => ScheduleRebuild();

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
            or SessionSwitchReason.RemoteDisconnect)
            _locked = true;
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
                 or SessionSwitchReason.RemoteConnect)
            _locked = false;
        CheckVisibility();
    }

    // ------------------------------------------------------------ Ressourcen sparen

    /// <summary>Pausiert Videos, deren Monitor verdeckt ist (maximiertes/Vollbild-Fenster),
    /// bei gesperrtem PC oder im Akkubetrieb. Pausiert = keine Dekodierung, kaum Last.</summary>
    private void CheckVisibility()
    {
        if (_windows.Count == 0) return;

        bool globalPause = _locked ||
            (_s.PauseOnBattery && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline);

        HashSet<IntPtr> coveredMonitors = new();
        List<Rectangle> rects = new();
        if (!globalPause && _s.PauseWhenCovered)
            CollectCoveringWindows(coveredMonitors, rects);

        foreach (var w in _windows)
        {
            bool covered = false;
            if (!globalPause && _s.PauseWhenCovered)
            {
                var b = w.Bounds;
                var hMon = MonitorFromPoint(new POINT { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 },
                    MONITOR_DEFAULTTONEAREST);
                covered = coveredMonitors.Contains(hMon) || rects.Any(r => r.Contains(b));
            }
            w.SetAutoPaused(globalPause || covered);
        }
    }

    private void CollectCoveringWindows(HashSet<IntPtr> zoomedMonitors, List<Rectangle> rects)
    {
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h)) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == _ownPid) return true;

            int ex = GetExStyle(h);
            if ((ex & (WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0) return true;

            if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, 4) == 0 && cloaked != 0) return true;

            string cls = Native.GetClassName(h);
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;

            if (IsZoomed(h))
            {
                zoomedMonitors.Add(MonitorFromWindow(h, MONITOR_DEFAULTTONEAREST));
                return true;
            }

            if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, 16) != 0)
                GetWindowRect(h, out r);
            if (r.Right - r.Left > 0 && r.Bottom - r.Top > 0)
                rects.Add(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom));
            return true;
        }, IntPtr.Zero);
    }

    // ------------------------------------------------------------ Menü

    private ContextMenuStrip BuildMenu()
    {
        var menu = new ContextMenuStrip();

        _miCurrent = new ToolStripMenuItem("(kein Video)") { Enabled = false };
        menu.Items.Add(_miCurrent);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add("Video wählen…", null, (_, _) => ChooseFile());
        menu.Items.Add("Ordner wählen…", null, (_, _) => ChooseFolder());
        menu.Items.Add(new ToolStripSeparator());

        // Pinwand
        var miPinboard = new ToolStripMenuItem("Pinwand anzeigen", null, (_, _) => TogglePinboard());
        menu.Items.Add(miPinboard);
        menu.Items.Add("Pinwand bearbeiten…", null, (_, _) => OpenEditor());
        menu.Opening += (_, _) =>
        {
            miPinboard.Checked = _s.Mode == WallpaperMode.Pinboard;
            miPinboard.Enabled = _s.Pinboard.Items.Count > 0 || !string.IsNullOrEmpty(_s.Pinboard.BackgroundImage);
        };
        menu.Items.Add(new ToolStripSeparator());

        _miPause = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause()) { Checked = _s.Paused };
        menu.Items.Add(_miPause);
        menu.Items.Add("Nächstes Video", null, (_, _) => { foreach (var w in _windows) w.Next(); });
        menu.Items.Add("Aktuelle Datei im Explorer zeigen", null, (_, _) => ShowCurrentInExplorer());
        menu.Items.Add(new ToolStripSeparator());

        var options = new ToolStripMenuItem("Optionen");
        options.DropDownItems.Add(Toggle("Zufällige Reihenfolge", () => _s.Shuffle, v => _s.Shuffle = v, rebuild: true));
        options.DropDownItems.Add(Toggle("Ton an", () => !_s.Mute, v => _s.Mute = !v));
        options.DropDownItems.Add(Toggle("Pausieren, wenn Desktop verdeckt", () => _s.PauseWhenCovered, v => _s.PauseWhenCovered = v));
        options.DropDownItems.Add(Toggle("Pausieren im Akkubetrieb", () => _s.PauseOnBattery, v => _s.PauseOnBattery = v));
        options.DropDownItems.Add(Toggle("Auf allen Monitoren", () => _s.AllMonitors, v => _s.AllMonitors = v, rebuild: true));

        var scale = new ToolStripMenuItem("Skalierung");
        foreach (var (mode, label) in new[]
                 {
                     (ScaleMode.Fill, "Füllen (zuschneiden)"), (ScaleMode.Fit, "Einpassen (Balken)"),
                     (ScaleMode.Stretch, "Strecken"), (ScaleMode.Tile, "Kacheln (nebeneinander)"),
                 })
        {
            var item = new ToolStripMenuItem(label) { Tag = mode };
            item.Click += (_, _) =>
            {
                bool rebuild = mode == ScaleMode.Tile || _s.Scale == ScaleMode.Tile;
                _s.Scale = mode;
                if (rebuild) { _s.Save(); RebuildWindows(); } else SaveAndApply();
            };
            scale.DropDownItems.Add(item);
        }

        // Kachel-Optionen
        scale.DropDownItems.Add(new ToolStripSeparator());
        var tileCount = new ToolStripMenuItem("Anzahl Kacheln");
        foreach (int n in new[] { 0, 2, 3, 4, 5, 6 })
        {
            var item = new ToolStripMenuItem(n == 0 ? "Automatisch (nach Seitenverhältnis)" : n.ToString()) { Tag = n };
            item.Click += (_, _) =>
            {
                _s.TileCount = n;
                _s.Scale = ScaleMode.Tile;
                _s.Save();
                RebuildWindows();
            };
            tileCount.DropDownItems.Add(item);
        }
        tileCount.DropDownOpening += (_, _) =>
        {
            foreach (ToolStripMenuItem i in tileCount.DropDownItems) i.Checked = (int)i.Tag! == _s.TileCount;
        };
        scale.DropDownItems.Add(tileCount);

        var tileDifferent = new ToolStripMenuItem("Verschiedene Videos aus dem Ordner");
        tileDifferent.Click += (_, _) =>
        {
            _s.TileDifferent = !_s.TileDifferent;
            _s.Scale = ScaleMode.Tile;
            _s.Save();
            RebuildWindows();
        };
        scale.DropDownItems.Add(tileDifferent);

        scale.DropDownOpening += (_, _) =>
        {
            foreach (var i in scale.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is ScaleMode m) i.Checked = m == _s.Scale;
            tileDifferent.Checked = _s.TileDifferent;
            tileDifferent.Enabled = Directory.Exists(_s.Source);
        };
        options.DropDownItems.Add(scale);

        options.DropDownItems.Add(new ToolStripSeparator());
        var autostart = new ToolStripMenuItem("Mit Windows starten");
        autostart.Click += (_, _) =>
        {
            try { Settings.Autostart = !Settings.Autostart; }
            catch (Exception ex) { MessageBox.Show(ex.Message, "WALLPAPERmanager"); }
        };
        options.DropDownOpening += (_, _) =>
        {
            autostart.Checked = Settings.Autostart;
            foreach (var i in options.DropDownItems.OfType<ToolStripMenuItem>())
                if (i.Tag is Func<bool> get) i.Checked = get();
        };
        options.DropDownItems.Add(autostart);
        menu.Items.Add(options);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Über WALLPAPERmanager {AppVersion.Display} …", null, (_, _) => ShowAbout());
        menu.Items.Add("Beenden", null, (_, _) => ExitThread());
        return menu;
    }

    private ToolStripMenuItem Toggle(string text, Func<bool> get, Action<bool> set, bool rebuild = false)
    {
        var item = new ToolStripMenuItem(text) { Tag = get, Checked = get() };
        item.Click += (_, _) =>
        {
            set(!get());
            if (rebuild) { _s.Save(); RebuildWindows(); }
            else SaveAndApply();
        };
        return item;
    }

    private void SaveAndApply()
    {
        _s.Save();
        foreach (var w in _windows) w.ApplySettings(_s);
        CheckVisibility();
    }

    private AboutForm? _about;

    private void ShowAbout()
    {
        if (_about is { IsDisposed: false }) { _about.Activate(); return; }
        _about = new AboutForm();
        _about.FormClosed += (_, _) => { _about.Dispose(); _about = null; };
        _about.Show();
    }

    private void TogglePause()
    {
        _s.Paused = !_s.Paused;
        _miPause.Checked = _s.Paused;
        _s.Save();
        foreach (var w in _windows) w.SetUserPaused(_s.Paused);
        UpdateCurrentInfo();
    }

    private void ChooseFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Video als Hintergrund wählen",
            Filter = "Videos|" + string.Join(";", Playlist.Extensions.Select(e => "*" + e)) + "|Alle Dateien|*.*",
        };
        if (File.Exists(_s.Source)) dlg.InitialDirectory = Path.GetDirectoryName(_s.Source);
        else if (Directory.Exists(_s.Source)) dlg.InitialDirectory = _s.Source;
        if (dlg.ShowDialog() != DialogResult.OK) return;
        SetSource(dlg.FileName);
    }

    private void ChooseFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Ordner mit Videos wählen – alle Videos werden nacheinander abgespielt",
            UseDescriptionForTitle = true,
        };
        if (Directory.Exists(_s.Source)) dlg.SelectedPath = _s.Source;
        if (dlg.ShowDialog() != DialogResult.OK) return;
        if (!Directory.EnumerateFiles(dlg.SelectedPath).Any(Playlist.IsVideo))
        {
            MessageBox.Show("In diesem Ordner wurden keine Videos gefunden.", "WALLPAPERmanager",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SetSource(dlg.SelectedPath);
    }

    private void SetSource(string path)
    {
        _s.Source = path;
        _s.Mode = WallpaperMode.Classic;
        _s.Save();
        RebuildWindows();
    }

    // ------------------------------------------------------------ Pinwand

    private PinboardEditor? _editor;

    private void OpenEditorOnce(object? sender, EventArgs e)
    {
        Application.Idle -= OpenEditorOnce;
        OpenEditor();
    }

    private void TogglePinboard()
    {
        _s.Mode = _s.Mode == WallpaperMode.Pinboard ? WallpaperMode.Classic : WallpaperMode.Pinboard;
        _s.Save();
        RebuildWindows();
    }

    private void OpenEditor()
    {
        if (_editor is { IsDisposed: false }) { _editor.Activate(); return; }
        var modeBefore = _s.Mode;
        var screen = Screen.PrimaryScreen!.Bounds.Size;   // Arbeitsfläche = aktuelle Auflösung
        _editor = new PinboardEditor(_s.Pinboard, screen, ApplyPinboard);
        _editor.FormClosed += (_, _) =>
        {
            var ed = _editor!;
            if (ed.DialogResult == DialogResult.OK)
            {
                _s.Pinboard = ed.Result.Clone();
                _s.Mode = WallpaperMode.Pinboard;
                _s.Save();
                if (_windows.Count == 0 || _windows.Any(w => w is not PinboardRenderer)) RebuildWindows();
                else foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
            }
            else
            {
                // Abbrechen: alten Stand wiederherstellen
                _s.Pinboard = ed.Original.Clone();
                if (modeBefore != _s.Mode) { _s.Mode = modeBefore; RebuildWindows(); }
                else foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
            }
            ed.Dispose();
            _editor = null;
        };
        _editor.Show();
    }

    private void ShowCurrentInExplorer()
    {
        var file = _windows.FirstOrDefault()?.CurrentFile;
        if (file != null && File.Exists(file))
            Process.Start("explorer.exe", $"/select,\"{file}\"");
    }

    private void UpdateCurrentInfo()
    {
        var file = _windows.FirstOrDefault()?.CurrentFile;
        string name = file != null ? Path.GetFileName(file) : "(kein Video)";
        _miCurrent.Text = name;
        string text = $"WALLPAPERmanager {AppVersion.Display}" + (_s.Paused ? " (pausiert)" : "") + "\n" + name;
        _tray.Text = text.Length > 120 ? text[..120] : text;
    }

    private static Icon CreateIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            path.AddArc(1, 4, 8, 8, 180, 90);
            path.AddArc(23, 4, 8, 8, 270, 90);
            path.AddArc(23, 20, 8, 8, 0, 90);
            path.AddArc(1, 20, 8, 8, 90, 90);
            path.CloseFigure();
            using var bg = new SolidBrush(Color.FromArgb(0, 120, 215));
            g.FillPath(bg, path);
            g.FillPolygon(Brushes.White, new[] { new PointF(12, 10), new PointF(22, 16), new PointF(12, 22) });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    // ------------------------------------------------------------ Beenden

    protected override void ExitThreadCore()
    {
        _watchTimer.Stop();
        _rebuildTimer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        foreach (var w in _windows) w.Dispose();
        _windows.Clear();
        _shellWatcher.DestroyHandle();
        _tray.Visible = false;
        _tray.Dispose();
        RefreshWallpaper();   // normales Hintergrundbild wieder zeichnen
        base.ExitThreadCore();
    }

    /// <summary>Unsichtbares Fenster, das die "TaskbarCreated"-Nachricht (Explorer-Neustart) empfängt.</summary>
    private sealed class ShellWatcher : NativeWindow
    {
        private readonly uint _msgTaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        private readonly Action _onRestart;

        public ShellWatcher(Action onRestart)
        {
            _onRestart = onRestart;
            CreateHandle(new CreateParams { Caption = "WALLPAPERmanagerShellWatcher" });
        }

        protected override void WndProc(ref Message m)
        {
            if ((uint)m.Msg == _msgTaskbarCreated) _onRestart();
            base.WndProc(ref m);
        }
    }
}
