using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;
using static WALLPAPERmanager.Native;
using Timer = System.Windows.Forms.Timer;

namespace WALLPAPERmanager;

/// <summary>Tray-Anwendung: Menü, Einstellungen, Pausieren wenn der Desktop nicht sichtbar ist.</summary>
internal sealed class App : ApplicationContext, IProfileHost
{
    private readonly Settings _s = Settings.Load();
    private readonly NotifyIcon _tray;
    private readonly List<IWallpaperSurface> _windows = new();   // pro Monitor: Kacheln oder Pinwand
    private readonly SynchronizationContext _ui;
    private readonly Timer _watchTimer = new() { Interval = 1000 };
    private readonly Timer _rebuildTimer = new() { Interval = 1500 };
    private readonly Timer _frontTimer = new() { Interval = 15 };   // nur kurz nach einem Desktopwechsel
    private long _frontUntil;
    private readonly ShellWatcher _shellWatcher;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private bool _locked;
    private readonly SantaManager _santas = new();
    private readonly VirtualDesktops.Watcher _desktopWatcher;
    private readonly DesktopHost.OrderWatcher _orderWatcher;
    private readonly NotesManager _notes;   // Notizen auf dem Desktop (eigene Datei, unabhängig vom Hintergrund)

    // ------------------------------------------------------------ Pinwand per Maus auf dem Desktop steuern
    // Mittelklick: normal ↔ angehalten (aus jedem Sondermodus zurück auf normal).
    // Umschalt+Mittelklick: Rahmen-Menü (Schleife vor/zurück mit Tempo).
    // Mausrad: angehalten = spulen, Schleife = Tempo/Richtung ändern.
    //
    // Der Maus-Hook läuft in einem eigenen Thread. Er arbeitet nur mit Momentaufnahmen (Layout, Modi)
    // und übergibt die eigentlichen Aktionen an den UI-Thread.

    private DesktopMouseHook? _mouseHook;
    private readonly Dictionary<Guid, FrameControl> _controls = new();                       // nur UI-Thread
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, FrameMode> _modeSnapshot = new();   // für den Hook-Thread

    private sealed record HitSnapshot(PinItem[] Items, Rectangle[] Bounds);
    private volatile HitSnapshot _hit = new(Array.Empty<PinItem>(), Array.Empty<Rectangle>());

    private FrameControl ControlOf(Guid id) => _controls.TryGetValue(id, out var c) ? c : FrameControl.Normal;

    // Marker, der gerade mit dem Mausrad eingestellt wird ('A' oder 'B'); endet mit jeder anderen Steuerung
    private readonly Dictionary<Guid, char> _markerEdit = new();                              // nur UI-Thread
    private System.Windows.Forms.Timer? _markerSaveTimer;

    private void SetControl(Guid id, FrameControl c)
    {
        EndMarkerEdit(id);
        if (c.Mode == FrameMode.Normal) { _controls.Remove(id); _modeSnapshot.TryRemove(id, out _); }
        else { _controls[id] = c; _modeSnapshot[id] = c.Mode; }
        Log.Write($"Rahmen {id.ToString()[..8]}: {c.Mode} {FrameControl.SpeedLabel(c.Speed)}");
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetControl(id, c);
    }

    /// <summary>Momentaufnahme für den Treffertest im Hook-Thread (nach jeder Layout-Änderung).</summary>
    private void UpdateHitSnapshot() =>
        _hit = new HitSnapshot(
            ActiveLayout.Items.Select(i => i.Clone()).ToArray(),
            _windows.OfType<PinboardRenderer>().Select(r => r.Bounds).ToArray());

    /// <summary>Rahmen, die sich per Maus steuern lassen, gibt es auf der Pinwand und im Vollbild (keine bei Szenen).</summary>
    private bool FramesControllable => _s.Mode is WallpaperMode.Pinboard or WallpaperMode.Single;

    private void UpdateMouseHook()
    {
        bool want = (FramesControllable && _s.PinboardMouseControl && _windows.Any(w => w is PinboardRenderer))
                    || NotesOn;   // Notizen: Doppelklick auf freie Desktopfläche
        if (want && _mouseHook == null) _mouseHook = new DesktopMouseHook(OnDesktopMouse);
        else if (!want && _mouseHook != null) { _mouseHook.Dispose(); _mouseHook = null; }
        if (_mouseHook != null) _mouseHook.ObserveDoubleClick = NotesOn;

        // Rahmen-Modi nach einem Neuaufbau wieder setzen; entfernte Rahmen vergessen
        var ids = ActiveLayout.Items.Select(i => i.Id).ToHashSet();
        foreach (var id in _controls.Keys.Where(k => !ids.Contains(k)).ToList()) { _controls.Remove(id); _modeSnapshot.TryRemove(id, out _); }
        if (_s.Mode == WallpaperMode.Classic) { _controls.Clear(); _modeSnapshot.Clear(); }
        foreach (var id in _markerEdit.Keys.Where(k => !ids.Contains(k) || !_controls.ContainsKey(k)).ToList()) _markerEdit.Remove(id);
        if (_pan != null && (!ids.Contains(_pan.Id) || _s.Mode != WallpaperMode.Pinboard)) _pan = null;
        if (_mouseHook != null) _mouseHook.PanMode = _pan != null;
        foreach (var r in _windows.OfType<PinboardRenderer>())
        {
            foreach (var (id, c) in _controls) r.SetControl(id, c);
            foreach (var (id, w) in _markerEdit) r.SetMarkerEdit(id, w);
            if (_pan != null) r.SetCropEdit(_pan.Id, true);
        }
        UpdateHitSnapshot();
    }

    /// <summary>Läuft im Hook-Thread: nur entscheiden (verschlucken ja/nein), Aktion an den UI-Thread geben.</summary>
    private bool OnDesktopMouse(Point pt, DesktopMouseHook.Kind kind, int delta, bool shift, bool ctrl)
    {
        if (_game != null && _game.Bounds.Contains(pt)) return false;
        if (kind == DesktopMouseHook.Kind.LeftDouble)
        {
            // Doppelklick auf freie Desktopfläche → neue Notiz (Prüfung auf Symbol im UI-Thread, nicht im Hook)
            _ui.Post(_ => { if (NotesOn && NotesManager.IsFreeDesktopSpot(pt)) _notes.AddAt(pt); }, null);
            return false;
        }
        if (kind == DesktopMouseHook.Kind.MiddleUp) return true;
        if (kind is DesktopMouseHook.Kind.PanDown or DesktopMouseHook.Kind.PanMove or DesktopMouseHook.Kind.PanUp)
            return OnPanMouse(pt, kind);
        // Alt + Linksklick bei offenem Rahmen-Menü: Menü schließen (umschalten), egal wo auf dem Desktop
        if (kind == DesktopMouseHook.Kind.AltLeft && _frameMenuOpen)
        {
            _ui.Post(_ => _frameMenu?.Close(ToolStripDropDownCloseReason.AppClicked), null);
            return true;
        }
        // Mittelklick/Mausrad nur für die Pinwand-Steuerung
        if (!(FramesControllable && _s.PinboardMouseControl)) return false;
        var item = HitPinItem(pt);
        if (item == null) return false;   // kein Rahmen getroffen: Desktop bekommt das Ereignis normal
        var id = item.Id;

        if (kind == DesktopMouseHook.Kind.AltLeft)
        {
            // Alt + Linksklick: Rahmen-Menü – aber nie auf einem Desktop-Symbol (Alt+Doppelklick = Eigenschaften)
            if (!NotesManager.IsFreeDesktopSpot(pt)) return false;
            _ui.Post(_ => ShowFrameMenu(id, pt), null);
            return true;
        }

        // Ausschnitt-Modus dieses Rahmens: Mausrad zoomt, Mittelklick beendet
        if (_pan?.Id == id)
        {
            if (kind == DesktopMouseHook.Kind.Wheel) { _ui.Post(_ => ZoomCrop(id, delta), null); return true; }
            if (kind == DesktopMouseHook.Kind.MiddleDown) { _ui.Post(_ => EndPan(), null); return true; }
        }

        if (kind == DesktopMouseHook.Kind.MiddleDown)
        {
            if (shift) _ui.Post(_ => ShowFrameMenu(id, pt), null);
            else _ui.Post(_ =>
            {
                var c = ControlOf(id);
                SetControl(id, c.Mode == FrameMode.Normal ? new FrameControl(FrameMode.Paused, 1) : FrameControl.Normal);
            }, null);
            return true;
        }

        // Mausrad: normal laufender Rahmen → nicht abfangen
        var mode = _modeSnapshot.TryGetValue(id, out var m) ? m : FrameMode.Normal;
        if (mode == FrameMode.Normal) return false;
        _ui.Post(_ => OnFrameWheel(id, delta, shift), null);
        return true;
    }

    // ---- Bildausschnitt eines Rahmens per Maus verschieben und zoomen (Rahmen-Menü → „Ausschnitt verschieben / zoomen“)

    private sealed record PanTarget(Guid Id);
    private volatile PanTarget? _pan;              // Rahmen im Ausschnitt-Modus (null = aus)
    private Point _panLast;                        // nur Hook-Thread
    private int _panAccX, _panAccY, _panPending;   // gesammelte Bewegung, per Interlocked an den UI-Thread

    /// <summary>Läuft im Hook-Thread: Ziehen auf dem Rahmen im Ausschnitt-Modus.</summary>
    private bool OnPanMouse(Point pt, DesktopMouseHook.Kind kind)
    {
        var t = _pan;
        if (t == null) return false;
        switch (kind)
        {
            case DesktopMouseHook.Kind.PanDown:
                // nur auf dem Rahmen und nicht auf einem Desktop-Symbol; Klick daneben beendet den Modus
                if (HitPinItem(pt)?.Id == t.Id && NotesManager.IsFreeDesktopSpot(pt)) { _panLast = pt; return true; }
                if (HitPinItem(pt)?.Id != t.Id) _ui.Post(_ => EndPan(), null);
                return false;
            case DesktopMouseHook.Kind.PanMove:
                Interlocked.Add(ref _panAccX, pt.X - _panLast.X);
                Interlocked.Add(ref _panAccY, pt.Y - _panLast.Y);
                _panLast = pt;
                if (Interlocked.Exchange(ref _panPending, 1) == 0) _ui.Post(_ => ApplyPanMove(t.Id), null);
                return false;
            case DesktopMouseHook.Kind.PanUp:
                _ui.Post(_ => ScheduleMarkerSave(), null);
                return true;
        }
        return false;
    }

    private void EnterPan(Guid id)
    {
        if (_pan != null) EndPan();
        _pan = new PanTarget(id);
        if (_mouseHook != null) _mouseHook.PanMode = true;
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetCropEdit(id, true);
        Log.Write($"Rahmen {id.ToString()[..8]}: Ausschnitt einstellen");
    }

    private void EndPan()
    {
        var t = _pan;
        if (t == null) return;
        _pan = null;
        if (_mouseHook != null) _mouseHook.PanMode = false;
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetCropEdit(t.Id, false);
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == t.Id);
        Log.Write($"Rahmen {t.Id.ToString()[..8]}: Ausschnitt Zoom={it?.Zoom:0.##} X={it?.PanX:0.##} Y={it?.PanY:0.##}");
        _markerSaveTimer?.Stop();
        SaveMarkers();
    }

    /// <summary>Gesammelte Mausbewegung auf den Ausschnitt anwenden (Bild folgt der Maus).</summary>
    private void ApplyPanMove(Guid id)
    {
        Interlocked.Exchange(ref _panPending, 0);
        int dx = Interlocked.Exchange(ref _panAccX, 0), dy = Interlocked.Exchange(ref _panAccY, 0);
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null || (dx == 0 && dy == 0)) return;
        // in Rahmen-Koordinaten (Drehung herausrechnen)
        double a = -it.Rotation * Math.PI / 180;
        double lx = dx * Math.Cos(a) - dy * Math.Sin(a), ly = dx * Math.Sin(a) + dy * Math.Cos(a);
        var range = _windows.OfType<PinboardRenderer>().Select(r => r.PanRange(id)).FirstOrDefault(p => p != null);
        if (range is not { } rg) return;
        if (rg.X > 0.5f) it.PanX = Math.Clamp(it.PanX - 2 * lx / rg.X, -1, 1);
        if (rg.Y > 0.5f) it.PanY = Math.Clamp(it.PanY - 2 * ly / rg.Y, -1, 1);
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetCrop(id, it.Zoom, it.PanX, it.PanY);
    }

    private void ZoomCrop(Guid id, int delta)
    {
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        it.Zoom = Math.Round(Math.Clamp(it.Zoom * Math.Pow(1.1, delta / 120.0), 1, 8), 3);
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetCrop(id, it.Zoom, it.PanX, it.PanY);
        ScheduleMarkerSave();
    }

    private void ResetCrop(Guid id)
    {
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        it.Zoom = 1; it.PanX = it.PanY = 0;
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.SetCrop(id, 1, 0, 0);
        SaveMarkers();
    }

    private void OnFrameWheel(Guid id, int delta, bool shift)
    {
        // Marker-Einstellmodus: Rad verschiebt den Marker (0,1 s, mit Umschalt 1 s) und zeigt das Bild dort
        if (_markerEdit.TryGetValue(id, out var which))
        {
            AdjustMarker(id, which, delta / 120.0 * (shift ? 1.0 : 0.1));
            return;
        }
        var c = ControlOf(id);
        switch (c.Mode)
        {
            case FrameMode.Paused:   // spulen: Rad hoch = vor; Umschalt = große Schritte
                double seconds = delta / 120.0 * (shift ? 1.0 : 0.1);
                foreach (var r in _windows.OfType<PinboardRenderer>()) r.Scrub(id, seconds);
                break;
            case FrameMode.Forward:
            case FrameMode.Backward:
                // Tempo auf der Skala ◀ 4× … ◀ 0,1× | ▶ 0,1× … ▶ 4×: Rad hoch = Richtung vorwärts.
                // Wird es langsamer als 0,1×, kehrt sich die Richtung automatisch um.
                SetControl(id, c.StepSigned(Math.Sign(delta)));
                break;
        }
    }

    private ContextMenuStrip? _frameMenu;
    /// <summary>Für den Hook-Thread: Ist das Rahmen-Menü gerade offen? (Alt+Linksklick schaltet dann aus.)</summary>
    private volatile bool _frameMenuOpen;

    /// <summary>Rahmen-Menü direkt auf dem Desktop (Alt+Linksklick oder Umschalt+Mittelklick; Alt+Linksklick schließt es wieder).</summary>
    private void ShowFrameMenu(Guid id, Point pt)
    {
        var item = ActiveLayout.Items.FirstOrDefault(i => i.Id == id);
        if (item == null) return;
        _frameMenu?.Dispose();
        var c = ControlOf(item.Id);
        var m = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = true };
        string name = Path.GetFileName(item.Source.TrimEnd('\\'));
        m.Items.Add(new ToolStripMenuItem((item.IsFolder ? "Ordner: " : "") + name) { Enabled = false, Font = new Font(m.Font, FontStyle.Bold) });
        if (_s.Mode == WallpaperMode.Pinboard)
        {
            // andere Datei/anderen Ordner in diesen Rahmen – wird in der Pinwand gespeichert
            var src = new ToolStripMenuItem("Quelle ändern");
            src.DropDownItems.Add("Video oder Bild wählen…", null, (_, _) => ChangeFrameSource(item.Id, folder: false));
            src.DropDownItems.Add("Ordner wählen…", null, (_, _) => ChangeFrameSource(item.Id, folder: true));
            m.Items.Add(src);
        }
        if (_s.Mode == WallpaperMode.Pinboard && item.Fit == PinFit.Fill)
        {
            // Bildausschnitt: Ziehen verschiebt, Mausrad zoomt – wird mit der Pinwand gespeichert
            bool panning = _pan?.Id == item.Id;
            m.Items.Add(new ToolStripMenuItem("Ausschnitt verschieben / zoomen", null, (_, _) =>
            {
                if (_pan?.Id == item.Id) EndPan(); else EnterPan(item.Id);
            }) { Checked = panning });
            m.Items.Add(new ToolStripMenuItem("Ausschnitt zurücksetzen", null, (_, _) => ResetCrop(item.Id)) { Enabled = item.HasCrop });
        }
        if (item.IsFolder)
        {
            // sofort die nächste Datei aus dem Ordner (auch angehalten oder in Schleife; der Modus bleibt)
            m.Items.Add(new ToolStripMenuItem("Nächstes Video aus dem Ordner", null, (_, _) =>
            {
                foreach (var r in _windows.OfType<PinboardRenderer>()) r.NextFile(item.Id);
            }));
        }
        m.Items.Add(new ToolStripSeparator());

        m.Items.Add(new ToolStripMenuItem("Normal abspielen", null, (_, _) => SetControl(item.Id, FrameControl.Normal))
            { Checked = c.Mode == FrameMode.Normal });
        m.Items.Add(new ToolStripMenuItem("Anhalten", null, (_, _) => SetControl(item.Id, new FrameControl(FrameMode.Paused, 1)))
            { Checked = c.Mode == FrameMode.Paused });

        // Ein Menüpunkt für beide Richtungen, von oben nach unten wie das Mausrad: ▶ 4× … ▶ 0,1× | ◀ 0,1× … ◀ 4×
        bool looping = c.Mode is FrameMode.Forward or FrameMode.Backward;
        var loop = new ToolStripMenuItem("Schleife vor / zurück") { Checked = looping };
        bool separated = false;
        foreach (double s in FrameControl.SignedSpeeds.Reverse())
        {
            if (s < 0 && !separated) { loop.DropDownItems.Add(new ToolStripSeparator()); separated = true; }
            var target = FrameControl.FromSigned(s);
            string label = (s > 0 ? "▶  vorwärts " : "◀  rückwärts ") + FrameControl.SpeedLabel(Math.Abs(s));
            loop.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => SetControl(item.Id, target))
                { Checked = looping && Math.Abs(c.Signed - s) < 0.001 });
        }
        m.Items.Add(loop);

        // Marker A/B: nur bei direkt gewählten Videos (nicht bei Ordnern oder Bildern) auf der Pinwand
        if (_s.Mode == WallpaperMode.Pinboard && !item.IsFolder && !item.IsImage)
        {
            m.Items.Add(new ToolStripSeparator());
            var pos = _windows.OfType<PinboardRenderer>().Select(r => r.VideoPosition(item.Id)).FirstOrDefault(p => p != null);
            m.Items.Add(new ToolStripMenuItem("Marker mit Schieberegler einstellen…", null, (_, _) => OpenMarkerSlider(item.Id, pt))
                { Enabled = pos is { } pz && double.IsFinite(pz.Dur) && pz.Dur > 0.3, Font = new Font(m.Font, FontStyle.Bold) });
            bool both = item.LoopA is double a && item.LoopB is double b && Math.Abs(b - a) >= 0.2;
            string range = both ? $"  ({PinItem.TimeLabel(Math.Min(item.LoopA!.Value, item.LoopB!.Value))} – {PinItem.TimeLabel(Math.Max(item.LoopA.Value, item.LoopB.Value))})" : "";
            m.Items.Add(new ToolStripMenuItem("Nur zwischen A und B abspielen" + range, null,
                (_, _) => SetLoopMarker(item.Id, item.LoopOn ? 'O' : 'I')) { Enabled = both, Checked = item.LoopOn && both });
            m.Items.Add(new ToolStripMenuItem("Marker löschen", null, (_, _) => SetLoopMarker(item.Id, 'X'))
                { Enabled = item.LoopA != null || item.LoopB != null });
            _markerEdit.TryGetValue(item.Id, out var editing);
            foreach (var w in new[] { 'A', 'B' })
            {
                char wc = w;
                m.Items.Add(new ToolStripMenuItem($"Marker {w} mit dem Mausrad einstellen", null, (_, _) =>
                    {
                        if (editing == wc) SetControl(item.Id, FrameControl.Normal);   // nochmal wählen = fertig
                        else EnterMarkerEdit(item.Id, wc, pos?.Pos);
                    })
                    { Enabled = pos != null || (wc == 'A' ? item.LoopA : item.LoopB) != null, Checked = editing == wc });
            }
        }

        if (_controls.Count > 0)
        {
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Alle Rahmen normal abspielen", null, (_, _) =>
            {
                foreach (var id in _controls.Keys.ToList()) SetControl(id, FrameControl.Normal);
            });
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem(_markerEdit.ContainsKey(item.Id)
            ? "Mausrad: Marker verschieben (Umschalt = 1 s), Mittelklick = fertig"
            : "Mausrad: angehalten spulen, in Schleife Tempo/Richtung ändern") { Enabled = false });

        _frameMenu = m;
        m.Opened += (_, _) => _frameMenuOpen = true;
        m.Closed += (_, _) => { if (ReferenceEquals(_frameMenu, m)) _frameMenuOpen = false; };
        m.Show(pt);
    }

    /// <summary>
    /// Marker eines Pinwand-Videos aus dem Menü: 'I'/'O' Schleife ein/aus, 'X' Marker löschen.
    /// Wird mit der Pinwand gespeichert. (Setzen geht über das Schieberegler-Fenster oder das Mausrad.)
    /// </summary>
    private void SetLoopMarker(Guid id, char what)
    {
        if (what == 'X') EndMarkerEdit(id);
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        switch (what)
        {
            case 'I': it.LoopOn = true; break;
            case 'O': it.LoopOn = false; break;
            case 'X': it.LoopA = it.LoopB = null; it.LoopOn = false; break;
            default: return;
        }
        Log.Write($"Rahmen {id.ToString()[..8]}: Marker A={it.LoopA} B={it.LoopB} Schleife={it.LoopOn}");
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
        UpdateHitSnapshot();
        _s.Save();
        SyncActiveProfile();
    }

    /// <summary>
    /// Marker mit dem Mausrad einstellen: Rahmen hält an und zeigt das Bild am Marker. Fehlt der Marker noch,
    /// beginnt er an der aktuellen Stelle. Mittelklick (oder eine andere Steuerung) beendet den Modus.
    /// </summary>
    private void EnterMarkerEdit(Guid id, char which, double? pos)
    {
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        SetControl(id, new FrameControl(FrameMode.Paused, 1));
        double? cur = which == 'A' ? it.LoopA : it.LoopB;
        double t = cur ?? pos ?? 0;
        if (cur == null)
        {
            if (which == 'A') it.LoopA = Math.Round(t, 2); else it.LoopB = Math.Round(t, 2);
            if (it.LoopA is double a && it.LoopB is double b && Math.Abs(b - a) >= 0.2) it.LoopOn = true;
        }
        _markerEdit[id] = which;
        foreach (var r in _windows.OfType<PinboardRenderer>())
        {
            r.Update(_s.Pinboard);
            r.SetMarkerEdit(id, which);
            r.ShowAt(id, t);
        }
        ScheduleMarkerSave();
    }

    private void AdjustMarker(Guid id, char which, double seconds)
    {
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        var pos = _windows.OfType<PinboardRenderer>().Select(r => r.VideoPosition(id)).FirstOrDefault(p => p != null);
        double dur = pos?.Dur ?? double.NaN;
        double t = ((which == 'A' ? it.LoopA : it.LoopB) ?? pos?.Pos ?? 0) + seconds;
        t = Math.Max(0, double.IsFinite(dur) && dur > 0 ? Math.Min(t, dur - 0.1) : t);
        t = Math.Round(t, 2);
        if (which == 'A') it.LoopA = t; else it.LoopB = t;
        foreach (var r in _windows.OfType<PinboardRenderer>())
        {
            r.Update(_s.Pinboard);
            r.ShowAt(id, t);
        }
        ScheduleMarkerSave();
    }

    /// <summary>Einstellmodus beenden: A vor B sortieren, sofort speichern.</summary>
    private void EndMarkerEdit(Guid id)
    {
        if (!_markerEdit.Remove(id)) return;
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it is { LoopA: double a, LoopB: double b } && a > b) (it.LoopA, it.LoopB) = (b, a);
        foreach (var r in _windows.OfType<PinboardRenderer>())
        {
            r.SetMarkerEdit(id, '\0');
            r.Update(_s.Pinboard);
        }
        Log.Write($"Rahmen {id.ToString()[..8]}: Marker A={it?.LoopA} B={it?.LoopB} Schleife={it?.LoopOn}");
        _markerSaveTimer?.Stop();
        SaveMarkers();
    }

    /// <summary>
    /// Quelle eines Pinwand-Rahmens direkt vom Desktop aus ändern. Lage, Größe, Rahmen bleiben; Marker und
    /// Wiedergabemodus gehörten zum alten Inhalt und werden zurückgesetzt. Gespeichert in Pinwand und aktiver Konfiguration.
    /// </summary>
    private void ChangeFrameSource(Guid id, bool folder)
    {
        var it = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        string? path = PinboardEditor.PickSource(null, it, folder);
        if (path == null || _s.Pinboard.Items.All(i => i.Id != id)) return;
        if (_markerSlider != null) _markerSlider.Close();
        SetControl(id, FrameControl.Normal);
        Log.Write($"Rahmen {id.ToString()[..8]}: Quelle {it.Source} → {path}");
        it.Source = path;
        it.LoopA = it.LoopB = null;
        it.LoopOn = false;
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
        UpdateHitSnapshot();
        _s.Save();
        SyncActiveProfile();
    }

    private MarkerSliderForm? _markerSlider;

    /// <summary>
    /// Fenster mit Zeitleiste zum Einstellen der Marker. Der Rahmen hält an und zeigt live das Bild an der
    /// gezogenen Stelle. "Fertig" übernimmt und spielt weiter, "Abbrechen" stellt den vorigen Stand wieder her.
    /// </summary>
    private void OpenMarkerSlider(Guid id, Point pt)
    {
        var item = _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        var pos = _windows.OfType<PinboardRenderer>().Select(r => r.VideoPosition(id)).FirstOrDefault(p => p != null);
        if (item == null || pos is not { } p || !double.IsFinite(p.Dur) || p.Dur <= 0.3) return;
        _markerSlider?.Close();

        var prevControl = ControlOf(id);
        var old = (item.LoopA, item.LoopB, item.LoopOn);
        SetControl(id, new FrameControl(FrameMode.Paused, 1));

        PinItem? Find() => _s.Pinboard.Items.FirstOrDefault(i => i.Id == id);
        var f = new MarkerSliderForm(Path.GetFileName(item.Source), p.Dur, item.LoopA, item.LoopB, item.LoopOn,
            t =>
            {
                if (ControlOf(id).Mode != FrameMode.Paused) SetControl(id, new FrameControl(FrameMode.Paused, 1));
                foreach (var r in _windows.OfType<PinboardRenderer>()) r.ShowAt(id, t);
            },
            (a, b, on, edit) =>
            {
                if (Find() is not { } it) return;
                it.LoopA = a; it.LoopB = b; it.LoopOn = on;
                foreach (var r in _windows.OfType<PinboardRenderer>()) { r.Update(_s.Pinboard); r.SetMarkerEdit(id, edit); }
            });
        f.FormClosed += (_, _) =>
        {
            if (_markerSlider == f) _markerSlider = null;
            var it = Find();
            if (it != null)
            {
                if (f.DialogResult == DialogResult.OK)
                {
                    if (it is { LoopA: double a, LoopB: double b } && a > b) (it.LoopA, it.LoopB) = (b, a);
                    if (it.LoopA == null || it.LoopB == null) it.LoopOn = false;
                }
                else (it.LoopA, it.LoopB, it.LoopOn) = old;
                Log.Write($"Rahmen {id.ToString()[..8]}: Marker A={it.LoopA} B={it.LoopB} Schleife={it.LoopOn} (Schieberegler {(f.DialogResult == DialogResult.OK ? "übernommen" : "abgebrochen")})");
            }
            foreach (var r in _windows.OfType<PinboardRenderer>()) { r.SetMarkerEdit(id, '\0'); r.Update(_s.Pinboard); }
            SetControl(id, f.DialogResult == DialogResult.OK ? FrameControl.Normal : prevControl);
            SaveMarkers();
        };

        // unter dem Mauszeiger, ganz auf dem Bildschirm
        var wa = Screen.FromPoint(pt).WorkingArea;
        f.Location = new Point(Math.Clamp(pt.X - f.Width / 2, wa.Left, Math.Max(wa.Left, wa.Right - f.Width)),
                               Math.Clamp(pt.Y + 16, wa.Top, Math.Max(wa.Top, wa.Bottom - f.Height)));
        _markerSlider = f;
        f.Show();
        f.Activate();
    }

    /// <summary>Beim Drehen am Rad nicht jeden Schritt speichern, sondern kurz danach einmal.</summary>
    private void ScheduleMarkerSave()
    {
        if (_markerSaveTimer == null)
        {
            _markerSaveTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _markerSaveTimer.Tick += (_, _) => { _markerSaveTimer.Stop(); SaveMarkers(); };
        }
        _markerSaveTimer.Stop();
        _markerSaveTimer.Start();
    }

    private void SaveMarkers()
    {
        UpdateHitSnapshot();
        _s.Save();
        SyncActiveProfile();
    }

    /// <summary>Oberstes Pinwand-Element unter dem Punkt (Bildschirmkoordinaten), Drehung berücksichtigt.</summary>
    private PinItem? HitPinItem(Point pt)
    {
        var snap = _hit;   // Momentaufnahme (threadsicher)
        foreach (var b in snap.Bounds)
        {
            if (!b.Contains(pt)) continue;
            var items = snap.Items;
            for (int k = items.Length - 1; k >= 0; k--)
            {
                var i = items[k];
                double w = i.W * b.Width, h = i.H * b.Height;
                double cx = b.X + i.X * b.Width, cy = b.Y + i.Y * b.Height;
                double a = -i.Rotation * Math.PI / 180, dx = pt.X - cx, dy = pt.Y - cy;
                double lx = dx * Math.Cos(a) - dy * Math.Sin(a), ly = dx * Math.Sin(a) + dy * Math.Cos(a);
                if (Math.Abs(lx) <= w / 2 && Math.Abs(ly) <= h / 2) return i;
            }
        }
        return null;
    }

    private ToolStripMenuItem _miPause = null!, _miCurrent = null!;

    public App(bool openEditor = false, bool openSettings = false, bool openGallery = false)
    {
        if (openGallery) Application.Idle += OpenGalleryOnce;
        if (openEditor) Application.Idle += OpenEditorOnce;
        if (openSettings) Application.Idle += OpenSettingsOnce;
        _ui = SynchronizationContext.Current as WindowsFormsSynchronizationContext ?? new WindowsFormsSynchronizationContext();   // immer dieser Thread
        _notes = new NotesManager(() => SetNotesEnabled(false));
        _tray = new NotifyIcon { Icon = CreateIcon(), Visible = true, Text = "WALLPAPERmanager" };
        _tray.ContextMenuStrip = BuildMenu();
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) TogglePause(); };

        _watchTimer.Tick += (_, _) =>
        {
            CheckDesktop();
            KeepInFront();
            _santas.EnsureReady(_s);
            CheckVisibility();
            _notes.KeepAbove();
            _santas.KeepBelow();
        };
        _frontTimer.Tick += (_, _) => { KeepInFront(); if (Environment.TickCount64 > _frontUntil) _frontTimer.Stop(); };
        _rebuildTimer.Tick += (_, _) => { _rebuildTimer.Stop(); RebuildWindows(); };

        _shellWatcher = new ShellWatcher(() => ScheduleRebuild());   // Explorer neu gestartet
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        _orderWatcher = new DesktopHost.OrderWatcher(KeepInFront);
        MigrateProfiles();
        CheckDesktop(starting: true);
        RebuildWindows();
        _desktopWatcher = new VirtualDesktops.Watcher(() => _ui.Post(_ => CheckDesktop(), null));
        _watchTimer.Start();

        if (string.IsNullOrEmpty(_s.Source) && _s.Mode == WallpaperMode.Classic)
            _tray.ShowBalloonTip(5000, "WALLPAPERmanager",
                "Rechtsklick auf das Symbol → Video oder Ordner wählen.", ToolTipIcon.Info);
    }

    private bool HasContent => _s.Mode switch
    {
        WallpaperMode.Pinboard => _s.Pinboard.HasContent,
        WallpaperMode.Scene => _s.Scene != SceneKind.None,
        _ => !string.IsNullOrEmpty(_s.Source),   // Classic und Single brauchen eine Quelle
    };

    /// <summary>Was der Pinwand-Renderer zeigt: die Pinwand, (Bild/Ordner im Vollbild) ein einzelnes Element oder eine Szene.</summary>
    private PinboardLayout ActiveLayout => _s.Mode switch
    {
        WallpaperMode.Single => WallpaperProfile.SingleLayout(_s),
        WallpaperMode.Scene => WallpaperProfile.SceneLayout(_s),
        _ => _s.Pinboard,
    };

    private IWallpaperSurface CreateSurface(Screen screen)
    {
        if (_s.Mode == WallpaperMode.Classic) return new TileGroup(screen.Bounds, _s);
        var r = new PinboardRenderer(screen.Bounds, ActiveLayout, _s);
        if (_resume != null) r.ResumeFrom(_resume);
        r.Failed += () => _ui.Post(_ => ScheduleRebuild(), null);
        return r;
    }

    // ------------------------------------------------------------ Wallpaper-Sammlung

    Settings IProfileHost.Settings => _s;
    public event Action? ProfilesChanged;
    private ProfilesForm? _profilesForm;

    private void OpenProfiles()
    {
        if (_profilesForm is { IsDisposed: false })
        {
            // auf einem anderen Windows-Desktop offen: hier neu öffnen (außer dort wird gerade eine Konfiguration bearbeitet)
            if (_profilesHome == _s.Desktop || _profilesForm.OwnedForms.Length > 0) { _profilesForm.Activate(); return; }
            _profilesForm.Close();
        }
        _profilesHome = _s.Desktop;
        var f = new ProfilesForm(this);
        _profilesForm = f;
        f.FormClosed += (_, _) => { f.Dispose(); if (_profilesForm == f) _profilesForm = null; };
        f.Show();
    }

    public void ActivateProfile(Guid id)
    {
        var p = _s.Profiles.FirstOrDefault(x => x.Id == id);
        if (p == null) return;
        p.ApplyTo(_s);
        _s.UseWindowsWallpaper = _s.DesktopInactive = false;   // eine Konfiguration wählen heißt: sie auch zeigen
        _s.ActiveProfileId = id;
        _s.Save();
        RebuildWindows();
        ProfilesChanged?.Invoke();
    }

    public void SaveProfile(WallpaperProfile p)
    {
        int i = _s.Profiles.FindIndex(x => x.Id == p.Id);
        if (i >= 0) _s.Profiles[i] = p; else _s.Profiles.Add(p);
        ProfilePreview.Create(p).Dispose();
        if (_s.ActiveProfileId == p.Id) { p.ApplyTo(_s); RebuildWindows(); }
        _s.Save();
        ProfilesChanged?.Invoke();
    }

    public void DeleteProfile(Guid id)
    {
        var p = _s.Profiles.FirstOrDefault(x => x.Id == id);
        if (p == null) return;
        _s.Profiles.Remove(p);
        ProfilePreview.Delete(p);
        if (_s.ActiveProfileId == id) _s.ActiveProfileId = null;   // der Hintergrund läuft weiter
        _s.Save();
        ProfilesChanged?.Invoke();
    }

    public WallpaperProfile? CurrentAsProfile() => WallpaperProfile.FromCurrent(_s);

    public Action<PinboardLayout>? LivePinboardPreview(Guid profileId) =>
        profileId == _s.ActiveProfileId && _s.Profiles.Any(p => p.Id == profileId && p.Kind == ProfileKind.Pinboard)
            ? ApplyPinboard : null;

    public void RestoreActiveProfile()
    {
        var p = _s.Profiles.FirstOrDefault(x => x.Id == _s.ActiveProfileId);
        if (p == null) return;
        p.ApplyTo(_s);
        if (_s.Mode == WallpaperMode.Pinboard && _windows.Count > 0 && _windows.All(w => w is PinboardRenderer))
            foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
        else RebuildWindows();
        UpdateHitSnapshot();
    }

    /// <summary>
    /// Nach Änderungen über Tray, Einstellungen oder Editor: die aktive Konfiguration übernimmt sie –
    /// solange die Art gleich bleibt. Sonst ist danach keine Konfiguration mehr aktiv.
    /// </summary>
    private void SyncActiveProfile()
    {
        var p = _s.Profiles.FirstOrDefault(x => x.Id == _s.ActiveProfileId);
        if (p == null) return;
        if (p.UpdateFrom(_s, allowKindChange: false)) ProfilePreview.Create(p).Dispose();
        else _s.ActiveProfileId = null;
        _s.Save();
        ProfilesChanged?.Invoke();
    }

    /// <summary>Beim ersten Start mit Sammlung: bisherige Einstellungen als Konfigurationen übernehmen.</summary>
    private void MigrateProfiles()
    {
        if (_s.Profiles.Count > 0) return;
        var cur = WallpaperProfile.FromCurrent(_s);
        if (cur != null) { _s.Profiles.Add(cur); _s.ActiveProfileId = cur.Id; }
        if (_s.Mode != WallpaperMode.Pinboard && _s.Pinboard.HasContent)
            _s.Profiles.Add(new WallpaperProfile { Kind = ProfileKind.Pinboard, Pinboard = _s.Pinboard.Clone() });
        if (_s.Profiles.Count > 0) _s.Save();
    }

    /// <summary>Live-Vorschau aus dem Editor: Layout an alle Pinwände geben (ohne Neuaufbau).</summary>
    public void ApplyPinboard(PinboardLayout layout)
    {
        if (_editor != null && _editorDesktop != _s.Desktop) return;   // Editor gehört zu einem anderen Windows-Desktop
        _s.Pinboard = layout.Clone();
        if (_s.UseWindowsWallpaper || _s.DesktopInactive) { _s.UseWindowsWallpaper = _s.DesktopInactive = false; _s.Mode = WallpaperMode.Pinboard; RebuildWindows(); return; }
        if (_s.Mode != WallpaperMode.Pinboard) { _s.Mode = WallpaperMode.Pinboard; RebuildWindows(); return; }
        if (_windows.Count == 0) { RebuildWindows(); return; }
        foreach (var r in _windows.OfType<PinboardRenderer>()) r.Update(_s.Pinboard);
        UpdateHitSnapshot();
    }

    // ------------------------------------------------------------ Fenster

    /// <summary>Wiedergabe je Windows-Desktop (nicht gespeichert): Modus jedes Rahmens sowie Datei und Position.</summary>
    private sealed record DesktopRun(Dictionary<Guid, FrameControl> Controls, Dictionary<Guid, (string File, double Pos)> Running);
    private readonly Dictionary<Guid, DesktopRun> _runs = new();
    private Dictionary<Guid, (string File, double Pos)>? _resume;   // Vorgabe für den nächsten Fensteraufbau

    private Dictionary<Guid, (string File, double Pos)> RunningFrames() =>
        _windows.OfType<PinboardRenderer>().FirstOrDefault()?.Running() ?? new();

    private bool NotesOn => _s.NotesEnabled && !_s.DesktopInactive;

    // ------------------------------------------------------------ Windows-Desktops (Win + Tab)

    /// <summary>
    /// Hat der aktive Windows-Desktop gewechselt? Dann den bisherigen Stand für den alten Desktop merken und den des
    /// neuen laden. Ein Desktop, für den es noch keinen gibt, übernimmt zunächst den laufenden Hintergrund.
    /// </summary>
    private Guid? _shownDesktop;

    private void CheckDesktop(bool starting = false)
    {
        if (VirtualDesktops.Current() is not { } cur) return;
        if (cur != _shownDesktop)
        {
            // Der Explorer holt sein Hintergrundbild erst im Lauf des Wechsels nach vorn: kurz in dichter Folge prüfen
            _shownDesktop = cur;
            // Auch bei identischer Konfiguration gehören Popups zum bisherigen Desktop.
            if (!starting) _santas.DesktopChanged();
            _frontUntil = Environment.TickCount64 + 2000;
            if (!starting) _frontTimer.Start();
        }
        if (!_s.PerDesktop || cur == _s.Desktop) return;
        bool show = false, known = false, same = false;
        if (_s.Desktop is { } old)
        {
            if (!starting)
            {
                // laufende Einstell-Modi gehören zum alten Desktop: beenden und speichern, bevor dessen Stand gemerkt wird
                _frameMenu?.Close();
                _markerSlider?.Close();
                foreach (var id in _markerEdit.Keys.ToList()) EndMarkerEdit(id);
                EndPan();
                if (_markerSaveTimer?.Enabled == true) { _markerSaveTimer.Stop(); SaveMarkers(); }
                _runs[old] = new DesktopRun(new(_controls), RunningFrames());
            }
            var before = DesktopState.Take(_s);
            _s.DesktopStates[old] = before;
            if (_s.DesktopStates.Remove(cur, out var st))
            {
                // während dort der Pinwand-Editor offen ist, den ungespeicherten Stand behalten
                if (_editor == null || _editorDesktop != cur) st.Refresh(_s.Profiles);
                show = known = true;
                same = st.SameContent(before);
                st.Put(_s);
            }
        }
        _s.Desktop = cur;
        var all = VirtualDesktops.All().Select(d => d.Id).ToHashSet();
        if (all.Count > 0) foreach (var gone in _s.DesktopStates.Keys.Where(k => !all.Contains(k)).ToList()) { _s.DesktopStates.Remove(gone); _runs.Remove(gone); }
        _s.Save();
        if (starting) return;
        Log.Write($"Windows-Desktop gewechselt: {DesktopName}{(known ? "" : " (neu, übernimmt den laufenden Hintergrund)")}");
        if (show) ShowState(_runs.GetValueOrDefault(cur), same); else CheckVisibility();
        // Einstellungsfenster ohne ungespeicherte Änderungen zeigt immer den aktiven Desktop
        if (_settingsForm is { IsDisposed: false, Dirty: false }) { _settingsDesktop = cur; _settingsForm.Reload(_s); }
        UpdateCurrentInfo();
        ProfilesChanged?.Invoke();
    }

    /// <summary>
    /// Geladenen Stand anzeigen; von Pinwand zu Pinwand ohne Neuaufbau der Fenster. <paramref name="same"/>: derselbe
    /// Hintergrund wie auf dem vorigen Desktop – läuft dann einfach weiter.
    /// </summary>
    private void ShowState(DesktopRun? run, bool same)
    {
        _controls.Clear();
        _modeSnapshot.Clear();
        if (run != null) foreach (var (id, c) in run.Controls) { _controls[id] = c; _modeSnapshot[id] = c.Mode; }

        if (_s.Mode == WallpaperMode.Pinboard && HasContent && !_s.UseWindowsWallpaper && !_s.DesktopInactive
            && _windows.Count > 0 && _windows.All(w => w is PinboardRenderer))
        {
            foreach (var r in _windows.OfType<PinboardRenderer>())
            {
                r.ApplySettings(_s);
                r.SwitchTo(_s.Pinboard, _controls, same ? null : run?.Running);
            }
            ShowExtras();
        }
        else if (same) ShowExtras();
        else { _resume = run?.Running ?? new(); RebuildWindows(); }

        void ShowExtras()
        {
            _notes.SetEnabled(NotesOn);
            _santas.Apply(_s);
            UpdateMouseHook();
            CheckVisibility();
        }
    }

    private string DesktopName => VirtualDesktops.All().FirstOrDefault(d => d.Id == _s.Desktop).Name ?? "Desktop";
    private bool SeveralDesktops => _s.PerDesktop && VirtualDesktops.All().Count > 1;

    /// <summary>Auf welchen Desktops läuft eine Konfiguration? Leer bei nur einem Desktop.</summary>
    public string DesktopsUsing(Guid profileId)
    {
        if (!_s.PerDesktop) return "";
        var all = VirtualDesktops.All();
        if (all.Count < 2) return "";
        return string.Join(", ", all.Where(d => d.Id == _s.Desktop
            ? _s.ActiveProfileId == profileId && !_s.UseWindowsWallpaper && !_s.DesktopInactive
            : _s.DesktopStates.TryGetValue(d.Id, out var st) && st.ProfileId == profileId && !st.WindowsWallpaper && !st.Inactive).Select(d => d.Name));
    }

    private void ToggleDesktopInactive()
    {
        _s.DesktopInactive = !_s.DesktopInactive;
        _s.Save();
        RebuildWindows();
        ProfilesChanged?.Invoke();
    }

    /// <summary>Auswahl je Desktop aus dem Einstellungsfenster; den aktiven Desktop zeigt danach der Aufrufer neu an.</summary>
    private void ApplyDesktopChoices(List<DesktopChoice> choices)
    {
        foreach (var c in choices)
        {
            bool current = c.Desktop == _s.Desktop;
            var st = !current && _s.DesktopStates.TryGetValue(c.Desktop, out var known) ? known : DesktopState.Take(_s);
            switch (c.Kind)
            {
                case DesktopChoiceKind.Inactive: st.Inactive = true; break;
                case DesktopChoiceKind.Windows: st.Inactive = false; st.WindowsWallpaper = true; break;
                case DesktopChoiceKind.Own: st.Inactive = st.WindowsWallpaper = false; break;
                case DesktopChoiceKind.Profile when _s.Profiles.FirstOrDefault(x => x.Id == c.ProfileId) is { } p: st.Use(p); break;
                default: continue;
            }
            if (current) st.Put(_s); else _s.DesktopStates[c.Desktop] = st;
        }
    }

    private void RebuildWindows()
    {
        _resume ??= RunningFrames();   // dieselben Videos laufen nach dem Neuaufbau an ihrer Stelle weiter
        foreach (var w in _windows) w.Dispose();
        _windows.Clear();

        if (HasContent && !_s.UseWindowsWallpaper && !_s.DesktopInactive)   // "Windows-Hintergrund": keine eigenen Fenster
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
        _resume = null;
        _orderWatcher.Attach();
        if (_windows.Count == 0) RefreshWallpaper();
        _notes.SetEnabled(NotesOn);   // nach Explorer-Neustart/Bildschirmwechsel neu einbetten
        _santas.Apply(_s);
        UpdateMouseHook();
        CheckVisibility();
        UpdateCurrentInfo();
    }

    /// <summary>Eigene Fenster vor dem Windows-Hintergrundbild halten; hat der Explorer sie entfernt, neu aufbauen.</summary>
    private void KeepInFront()
    {
        bool ok = true;
        foreach (var w in _windows.ToArray()) ok &= w.KeepInFront();
        if (!ok && !_rebuildTimer.Enabled) ScheduleRebuild();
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
        if (_windows.Count == 0 && !_santas.Active) return;

        bool globalPause = _locked ||
            (_s.PauseOnBattery && SystemInformation.PowerStatus.PowerLineStatus == PowerLineStatus.Offline);

        HashSet<IntPtr> coveredMonitors = new();
        List<Rectangle> rects = new();
        if (!globalPause && _s.PauseWhenCovered)
            CollectCoveringWindows(coveredMonitors, rects);

        bool Covered(Rectangle b)
        {
            if (globalPause || !_s.PauseWhenCovered) return false;
            var hMon = MonitorFromPoint(new POINT { X = b.X + b.Width / 2, Y = b.Y + b.Height / 2 }, MONITOR_DEFAULTTONEAREST);
            return coveredMonitors.Contains(hMon) || rects.Any(r => r.Contains(b));
        }

        foreach (var w in _windows) w.SetAutoPaused(globalPause || Covered(w.Bounds));
        if (_santas.Active)
        {
            var screens = _s.AllMonitors ? Screen.AllScreens : new[] { Screen.PrimaryScreen! };
            bool covered = !globalPause && !_s.Paused && screens.All(x => Covered(x.Bounds));
            _santas.SetPaused(globalPause || _s.Paused || covered, covered);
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

        // Wallpaper-Sammlung: Fenster und Schnellwahl
        menu.Items.Add(new ToolStripMenuItem("Wallpaper-Sammlung…", null, (_, _) => OpenProfiles()) { Font = new Font(menu.Font, FontStyle.Bold) });
        var quick = new ToolStripMenuItem("Konfiguration");
        quick.DropDownItems.Add("(leer)");
        menu.Items.Add(quick);
        menu.Opening += (_, _) =>
        {
            UpdateCurrentInfo();   // z. B. nach Umbenennen der aktiven Konfiguration
            quick.DropDownItems.Clear();
            foreach (var p in _s.Profiles)
            {
                var id = p.Id;
                quick.DropDownItems.Add(new ToolStripMenuItem(p.DisplayName, null, (_, _) => ActivateProfile(id)) { Checked = id == _s.ActiveProfileId });
            }
            if (_s.Profiles.Count == 0) quick.DropDownItems.Add(new ToolStripMenuItem("(noch keine gespeichert)") { Enabled = false });
        };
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
            miPinboard.Enabled = _s.Pinboard.HasContent;
        };

        // Szenen: live gerechnet, Tageszeit nach Uhr oder fest
        var scenes = new ToolStripMenuItem("Szenen");
        var sceneItems = new List<(ToolStripMenuItem Item, SceneKind Kind)>();
        foreach (var k in Scenes.All)
        {
            var kind = k;
            var mi = new ToolStripMenuItem(Scenes.Name(k), null, (_, _) => SetScene(kind));
            scenes.DropDownItems.Add(mi);
            sceneItems.Add((mi, k));
        }
        scenes.DropDownItems.Add(new ToolStripSeparator());
        scenes.DropDownItems.Add(new ToolStripMenuItem("Tageszeit") { Enabled = false });
        var timeItems = new List<(ToolStripMenuItem Item, SceneTime Time)>();
        foreach (var t in Scenes.Times)
        {
            var time = t;
            var mi = new ToolStripMenuItem(Scenes.TimeName(t), null, (_, _) => SetSceneTime(time));
            scenes.DropDownItems.Add(mi);
            timeItems.Add((mi, t));
        }
        menu.Items.Add(scenes);
        menu.Opening += (_, _) =>
        {
            bool on = _s.Mode == WallpaperMode.Scene && !_s.UseWindowsWallpaper;
            scenes.Checked = on;
            foreach (var (mi, k) in sceneItems) mi.Checked = on && Scenes.Resolve(_s.Scene) == k;
            foreach (var (mi, t) in timeItems) mi.Checked = _s.SceneTime == t;
        };
        menu.Items.Add(new ToolStripSeparator());

        // Weihnachtsmänner: unabhängig vom Hintergrund
        var miSanta = new ToolStripMenuItem("Figuren auf dem Desktop", null, (_, _) => SetSantaEnabled(!_s.SantaEnabled));
        menu.Opening += (_, _) => miSanta.Checked = _s.SantaEnabled;

        // Notizen: unabhängig vom Hintergrund, eigene Datei
        var notes = new ToolStripMenuItem("Notizen");
        var miNew = new ToolStripMenuItem("Neue Notiz", null, (_, _) => { if (!_s.NotesEnabled) SetNotesEnabled(true); _notes.AddDefault(); });
        var miShow = new ToolStripMenuItem("Notizen auf dem Desktop anzeigen", null, (_, _) => SetNotesEnabled(!_s.NotesEnabled));
        var miDelAll = new ToolStripMenuItem("Alle Notizen löschen…", null, (_, _) => _notes.DeleteAll());
        notes.DropDownItems.Add(miNew);
        notes.DropDownItems.Add(miShow);
        notes.DropDownItems.Add(new ToolStripSeparator());
        notes.DropDownItems.Add(miDelAll);
        notes.DropDownItems.Add(new ToolStripSeparator());
        notes.DropDownItems.Add(new ToolStripMenuItem("Doppelklick auf freie Desktopfläche = neue Notiz") { Enabled = false });
        menu.Items.Add(notes);
        menu.Items.Add(miSanta);
        menu.Opening += (_, _) =>
        {
            miNew.Enabled = !_s.DesktopInactive;
            miShow.Checked = _s.NotesEnabled;
            miDelAll.Enabled = _notes.Count > 0;
            notes.Text = _notes.Count > 0 ? $"Notizen ({_notes.Count})" : "Notizen";
        };
        menu.Items.Add(new ToolStripSeparator());

        _miPause = new ToolStripMenuItem("Pause", null, (_, _) => TogglePause()) { Checked = _s.Paused };
        menu.Items.Add(_miPause);
        // Nur sinnvoll, wenn keine Pinwand läuft: "Nächstes" bei einem Ordner, "Explorer" bei Datei oder Ordner
        var miNext = new ToolStripMenuItem("Nächstes Video", null, (_, _) => { foreach (var w in _windows) w.Next(); });
        var miExplorer = new ToolStripMenuItem("Aktuelle Datei im Explorer zeigen", null, (_, _) => ShowCurrentInExplorer());
        menu.Items.Add(miNext);
        menu.Items.Add(miExplorer);
        menu.Opening += (_, _) =>
        {
            bool own = (_s.Mode is WallpaperMode.Classic or WallpaperMode.Single) &&!_s.UseWindowsWallpaper && !string.IsNullOrEmpty(_s.Source);
            miExplorer.Visible = own;
            miNext.Visible = own && PathCache.IsFolder(_s.Source!);
            miNext.Text = _s.Mode == WallpaperMode.Single ? "Nächste Datei" : "Nächstes Video";   // Ordner im Vollbild: auch Bilder
        };
        menu.Items.Add(new ToolStripSeparator());

        var settings = new ToolStripMenuItem("Einstellungen…", null, (_, _) => OpenSettings());
        menu.Items.Add(settings);
        var play = new ToolStripMenuItem("Figurenspiel");
        menu.Items.Add(play);
        play.DropDownOpening += (_, _) =>
        {
            while (play.DropDownItems.Count > 0) play.DropDownItems[0].Dispose();
            int number = 0;
            foreach (var screen in Screen.AllScreens)
            {
                var b = screen.Bounds;
                var monitor = new ToolStripMenuItem($"Monitor {++number} · {b.Width} × {b.Height}" + (screen.Primary ? " (Hauptbildschirm)" : ""));
                play.DropDownItems.Add(monitor);
                foreach (var (label, index) in FigureGame.Effects.Select((text,i) => (text,i)))
                    monitor.DropDownItems.Add(label, null, (_, _) =>
                    {
                        if (_game != null) { _game.Activate(); return; }
                        _game = new WorldPreview(_s.Copy(), screen, index);
                        _game.FormClosed += (_, _) => _game = null;
                        _game.Show();
                        _game?.Activate();
                    });
            }
        };
        menu.Items.Add(new ToolStripSeparator());

        // Windows-Hintergrund: eigene Anzeige aus- und wieder einschalten, ohne die App zu beenden
        var miInactive = new ToolStripMenuItem("Auf diesem Desktop nicht aktiv", null, (_, _) => ToggleDesktopInactive());
        menu.Opening += (_, _) =>
        {
            miInactive.Visible = SeveralDesktops || _s.DesktopInactive;
            miInactive.Text = $"Auf „{DesktopName.Replace("&", "&&")}“ nicht aktiv";
            miInactive.Checked = _s.DesktopInactive;
        };
        var miWindows = new ToolStripMenuItem("Windows-Hintergrund anzeigen", null, (_, _) => ToggleWindowsWallpaper());
        menu.Items.Add(miWindows);
        menu.Items.Add(miInactive);
        menu.Opening += (_, _) => miWindows.Checked = _s.UseWindowsWallpaper;

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Über WALLPAPERmanager {AppVersion.Display} …", null, (_, _) => ShowAbout());
        menu.Items.Add("Beenden", null, (_, _) => ExitThread());
        return menu;
    }

    /// <summary>Szene im Vollbild zeigen.</summary>
    private void SetScene(SceneKind kind)
    {
        _s.Scene = kind;
        _s.Mode = WallpaperMode.Scene;
        _s.UseWindowsWallpaper = _s.DesktopInactive = false;
        _s.Save();
        RebuildWindows();
        SyncActiveProfile();
    }

    /// <summary>Tageszeit der Szenen (auch einer Szene als Pinwand-Hintergrund) – ohne Neuaufbau.</summary>
    private void SetSceneTime(SceneTime time)
    {
        _s.SceneTime = time;
        _s.Save();
        foreach (var w in _windows) w.ApplySettings(_s);
        if (_s.Mode == WallpaperMode.Scene) SyncActiveProfile();
    }

    /// <summary>Notizen ein-/ausblenden (bleiben gespeichert).</summary>
    private void SetNotesEnabled(bool on)
    {
        _s.NotesEnabled = on;
        _s.Save();
        _notes.SetEnabled(NotesOn);
        UpdateMouseHook();
    }

    private void SetSantaEnabled(bool on)
    {
        _s.SantaEnabled = on;
        _s.Save();
        _santas.Apply(_s);
        CheckVisibility();
    }

    // ------------------------------------------------------------ Einstellungen

    private SettingsForm? _settingsForm;
    private Guid? _editorDesktop, _settingsHome, _profilesHome;   // Windows-Desktop, auf dem das Fenster geöffnet wurde
    private Guid? _settingsDesktop;                               // Windows-Desktop, dessen Stand das Einstellungsfenster zeigt

    private void OpenSettings()
    {
        if (_settingsForm is { IsDisposed: false })
        {
            // Auf einem anderen Windows-Desktop offen: hier neu öffnen, statt dorthin zu springen (außer dort ist etwas ungespeichert)
            if (_settingsForm.Dirty || _settingsHome == _s.Desktop)
            {
                if (!_settingsForm.Dirty) _settingsForm.Reload(_s);
                _settingsForm.Activate();
                return;
            }
            _settingsForm.Close();
        }
        _settingsDesktop = _settingsHome = _s.Desktop;
        var f = new SettingsForm(_s, ApplyFromSettings, OpenEditor);
        f.WorldActivated += world =>
        {
            world.Load(_s);
            SetScene(_s.Scene);
        };
        _settingsForm = f;
        f.FormClosed += (_, _) => { f.Dispose(); if (_settingsForm == f) _settingsForm = null; };
        f.Show();
    }

    /// <summary>Übernimmt die Optionen aus dem Einstellungsfenster (die Pinwand selbst ändert nur der Editor).</summary>
    private void ApplyFromSettings(Settings n)
    {
        // nur übernehmen, was im Fenster wirklich geändert wurde
        var before = _settingsForm!.Baseline;
        _s.TakeChanges(before, n, Settings.CommonFields);
        if (!_s.PerDesktop || _settingsDesktop == _s.Desktop) _s.TakeChanges(before, n, Settings.DesktopFields);
        else if (_settingsDesktop is { } other && _s.DesktopStates.TryGetValue(other, out var st))
        {
            // Fenster zeigt noch den Stand eines anderen Desktops: dort eintragen
            var tmp = _s.Copy();
            st.Put(tmp);
            tmp.TakeChanges(before, n, Settings.DesktopFields);
            _s.DesktopStates[other] = DesktopState.Take(tmp);
        }
        if (n.PerDesktop && !_s.PerDesktop)
        {
            _s.Desktop = VirtualDesktops.Current();   // ab jetzt gehört der laufende Stand zu diesem Desktop
            if (_s.Desktop is { } d) _s.DesktopStates.Remove(d);
        }
        _s.PerDesktop = n.PerDesktop;
        if (!_s.PerDesktop) _s.DesktopInactive = false;
        else ApplyDesktopChoices(n.DesktopChoices);
        _s.Save();
        RebuildWindows();
        SyncActiveProfile();
        ProfilesChanged?.Invoke();
        _settingsDesktop = _s.Desktop;
        _settingsForm?.Reload(_s);   // zeigt den Stand, den die Auswahl je Desktop ergeben hat
    }

    private WorldPreview? _game;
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
        CheckVisibility();   // hält auch die Weihnachtsmänner an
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
        _s.UseWindowsWallpaper = _s.DesktopInactive = false;
        _s.Mode = WallpaperMode.Classic;
        _s.Save();
        RebuildWindows();
        SyncActiveProfile();
    }

    // ------------------------------------------------------------ Pinwand

    private PinboardEditor? _editor;

    private void OpenGalleryOnce(object? sender, EventArgs e)
    {
        Application.Idle -= OpenGalleryOnce;
        OpenProfiles();
    }

    private void OpenSettingsOnce(object? sender, EventArgs e)
    {
        Application.Idle -= OpenSettingsOnce;
        OpenSettings();
    }

    private void OpenEditorOnce(object? sender, EventArgs e)
    {
        Application.Idle -= OpenEditorOnce;
        OpenEditor();
    }

    /// <summary>Zwischen dem normalen Windows-Hintergrund und dem eigenen Hintergrund umschalten.</summary>
    private void ToggleWindowsWallpaper()
    {
        _s.UseWindowsWallpaper = _s.DesktopInactive || !_s.UseWindowsWallpaper;
        _s.DesktopInactive = false;
        _s.Save();
        RebuildWindows();   // aus: Fenster schließen und Windows-Hintergrund neu zeichnen; an: wieder aufbauen
        UpdateCurrentInfo();
    }

    private void TogglePinboard()
    {
        _s.Mode = _s.Mode == WallpaperMode.Pinboard ? WallpaperMode.Classic : WallpaperMode.Pinboard;
        _s.UseWindowsWallpaper = _s.DesktopInactive = false;
        _s.Save();
        RebuildWindows();
        SyncActiveProfile();
    }

    private void OpenEditor()
    {
        if (_editor is { IsDisposed: false }) { _editor.Activate(); return; }
        var modeBefore = _s.Mode;
        _editorDesktop = _s.Desktop;
        var screen = Screen.PrimaryScreen!.Bounds.Size;   // Arbeitsfläche = aktuelle Auflösung
        _editor = new PinboardEditor(_s.Pinboard, screen, ApplyPinboard);
        _editor.FormClosed += (_, _) =>
        {
            var ed = _editor!;
            if (_editorDesktop != _s.Desktop)
            {
                // inzwischen auf einem anderen Windows-Desktop: Ergebnis beim Stand des Desktops ablegen, zu dem der Editor gehört
                if (_editorDesktop is { } d && _s.DesktopStates.TryGetValue(d, out var st))
                {
                    bool ok = ed.DialogResult == DialogResult.OK;
                    st.Pinboard = (ok ? ed.Result : ed.Original).Clone();
                    st.Mode = ok ? WallpaperMode.Pinboard : modeBefore;
                    var prof = _s.Profiles.FirstOrDefault(x => x.Id == st.ProfileId);
                    if (ok && prof is { Kind: ProfileKind.Pinboard }) { prof.Pinboard = st.Pinboard.Clone(); ProfilePreview.Create(prof).Dispose(); }
                    else if (ok) st.ProfileId = null;
                    _s.Save();
                }
            }
            else if (ed.DialogResult == DialogResult.OK)
            {
                _s.Pinboard = ed.Result.Clone();
                _s.Mode = WallpaperMode.Pinboard;
                _s.Save();
                SyncActiveProfile();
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
            UpdateHitSnapshot();
            if (_settingsForm is { IsDisposed: false }) _settingsForm.RefreshPinboardInfo(_s);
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
        string name;
        if (_s.DesktopInactive) name = "Hier nicht aktiv";
        else if (_s.UseWindowsWallpaper) name = "Windows-Hintergrund";
        else if (_s.Mode == WallpaperMode.Pinboard)
        {
            // Pinwand: Name der aktiven Konfiguration statt einer Datei daraus
            var p = _s.Profiles.FirstOrDefault(x => x.Id == _s.ActiveProfileId && x.Kind == ProfileKind.Pinboard);
            int n = _s.Pinboard.Items.Count;
            name = p != null && !string.IsNullOrWhiteSpace(p.Name) ? "Pinwand: " + p.Name.Trim()
                 : $"Pinwand ({n} Element{(n == 1 ? "" : "e")})";
        }
        else if (_s.Mode == WallpaperMode.Scene)
        {
            var p = _s.Profiles.FirstOrDefault(x => x.Id == _s.ActiveProfileId && x.Kind == ProfileKind.Scene);
            name = p != null && !string.IsNullOrWhiteSpace(p.Name) ? "Szene: " + p.Name.Trim() : "Szene: " + Scenes.Name(_s.Scene);
        }
        else
        {
            var file = _windows.FirstOrDefault()?.CurrentFile;
            name = file != null ? Path.GetFileName(file) : "(kein Video)";
        }
        if (SeveralDesktops) name = $"{DesktopName}: {name}";
        _miCurrent.Text = name.Replace("&", "&&");
        string text = $"WALLPAPERmanager {AppVersion.Display}" + (_s.UseWindowsWallpaper ? " (Windows-Hintergrund)" : _s.Paused ? " (pausiert)" : "") + "\n" + name;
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
        _frontTimer.Stop();
        _desktopWatcher.Dispose();
        _orderWatcher.Dispose();
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        foreach (var w in _windows) w.Dispose();
        _windows.Clear();
        _shellWatcher.DestroyHandle();
        _notes.Dispose();
        _game?.Close();
        _santas.Dispose();
        _mouseHook?.Dispose();
        _mouseHook = null;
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
