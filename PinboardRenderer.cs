using System.Collections.Concurrent;
using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Vortice.MediaFoundation;
using Vortice.WIC;
using static WALLPAPERmanager.Native;
using Vortice;
using AlphaMode = Vortice.DCommon.AlphaMode;
using FeatureLevel = Vortice.Direct3D.FeatureLevel;
using Color = System.Drawing.Color;
using Rect = Vortice.Mathematics.Rect;
using Rectangle = System.Drawing.Rectangle;
using Size = System.Drawing.Size;
using PixelFormat = Vortice.DCommon.PixelFormat;

namespace WALLPAPERmanager;

/// <summary>
/// Zeichnet eine Pinwand auf einen Monitor: ein einziges Fenster hinter den Desktop-Symbolen,
/// in das alle Videos und Bilder per Direct2D gedreht, skaliert und überlappend gezeichnet werden.
/// Videos werden von der Media Engine in Hardware dekodiert und direkt als GPU-Textur übernommen.
/// Alle Grafik- und Videoobjekte leben auf einem eigenen Render-Thread.
/// </summary>
internal sealed class PinboardRenderer : IWallpaperSurface
{
    private readonly Rectangle _bounds;
    private readonly HostWindow _host = new();
    private readonly ConcurrentQueue<Action> _commands = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private volatile bool _stop;
    private volatile bool _dirty = true;

    // Zustand (nur auf dem Render-Thread verwendet)
    private PinboardLayout _layout;
    private bool _paused, _userPaused, _autoPaused, _mute;
    private double _volume;
    private readonly int _fps;

    private ID3D11Device? _device;
    private IDXGISwapChain1? _swapChain;
    private ID2D1Factory1? _d2dFactory;
    private ID2D1Device? _d2dDevice;
    private ID2D1DeviceContext? _dc;
    private ID2D1Bitmap1? _target;
    private IMFDXGIDeviceManager? _dxgiManager;
    private IMFMediaEngineClassFactory? _engineFactory;
    private IWICImagingFactory? _wic;
    private Vortice.DirectWrite.IDWriteFactory? _dwrite;
    private ID2D1SolidColorBrush? _brush, _shadow, _placeholder;
    private ID2D1StrokeStyle? _roundStroke;
    private ID2D1Bitmap1? _background;
    private string? _backgroundPath;
    // Live gerechnete Szene als Hintergrund
    private SceneRenderer? _scene;
    private ID2D1Bitmap1? _sceneBitmap;
    private bool _sceneFailed;
    private SceneTime _sceneTime;
    private Dictionary<SceneKind, SceneAnimation> _animations;
    private double _sceneClock = 40;   // Sekunden Szenenzeit (läuft nur, solange nicht pausiert)
    private long _sceneLast;
    private readonly Dictionary<Guid, Slot> _slots = new();

    public Rectangle Bounds => _bounds;
    public string? CurrentFile { get; private set; }
    public event Action? CurrentChanged;
    /// <summary>Grafikgerät verloren o. Ä. – die App baut die Pinwand neu auf.</summary>
    public event Action? Failed;

    public PinboardRenderer(Rectangle bounds, PinboardLayout layout, Settings s)
    {
        _bounds = bounds;
        _layout = layout.Clone();
        _userPaused = s.Paused;
        _mute = s.Mute;
        _volume = s.Volume;
        _fps = Math.Clamp(s.PinboardFps, 10, 60);
        _sceneTime = s.SceneTime;
        _animations = new(s.SceneAnimations);
    }

    public bool Start()
    {
        if (!_host.Create(_bounds, () => { _dirty = true; _wake.Set(); })) return false;
        _thread = new Thread(Run) { IsBackground = true, Name = "Pinwand" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        return true;
    }

    // ------------------------------------------------------------ Steuerung (UI-Thread)

    public bool KeepInFront() => DesktopHost.KeepInFront(_host.Handle);

    public void Update(PinboardLayout layout)
    {
        var copy = layout.Clone();
        Post(() => { _layout = copy; SyncSlots(); _dirty = true; });
    }

    // ---- Wiedergabe fortsetzen (Windows-Desktop gewechselt, Fenster neu aufgebaut) ----

    // Datei und Position je Rahmen – vom Render-Thread geschrieben, vom UI-Thread gelesen
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (string File, double Pos)> _running = new();
    // noch nicht verbrauchte Vorgaben – vor Start() vom UI-Thread gesetzt, danach nur Render-Thread
    private Dictionary<Guid, (string File, double Pos)> _resume = new();

    /// <summary>Was jeder Rahmen gerade zeigt und an welcher Stelle.</summary>
    public Dictionary<Guid, (string File, double Pos)> Running() => new(_running);

    /// <summary>Vor Start(): dort weitermachen, wo ein früherer Renderer aufgehört hat.</summary>
    public void ResumeFrom(Dictionary<Guid, (string File, double Pos)> state) => _resume = new(state);

    /// <summary>
    /// Auf die Pinwand eines anderen Windows-Desktops umschalten, samt Modus (angehalten, Zeitlupe …) und Position jedes
    /// Rahmens. Kopierte Pinwände können dieselben Rahmen-Ids haben, deshalb wird nichts vom vorigen Desktop behalten.
    /// </summary>
    public void SwitchTo(PinboardLayout layout, Dictionary<Guid, FrameControl> controls, Dictionary<Guid, (string File, double Pos)>? resume)
    {
        var copy = layout.Clone();
        var ctl = new Dictionary<Guid, FrameControl>(controls);
        Post(() =>
        {
            _layout = copy;
            _controls.Clear();
            foreach (var (id, c) in ctl) _controls[id] = c;
            _markerEdit.Clear();
            _resume = resume != null ? new(resume) : new();
            var kept = _slots.ToDictionary(x => x.Key, x => x.Value);
            SyncSlots();
            foreach (var (id, s) in _slots)
            {
                if (!kept.TryGetValue(id, out var old) || old != s) continue;   // neu angelegte sind schon richtig eingestellt
                var want = ctl.TryGetValue(id, out var c) ? c : FrameControl.Normal;
                if (s.Mode != want.Mode || s.Speed != want.Speed) s.SetControl(want);
                if (_resume.Remove(id, out var st)) s.ResumeAt(st.File, st.Pos);
            }
            _resume.Clear();
            _dirty = true;
        });
    }

    public void SetUserPaused(bool paused) => Post(() => { _userPaused = paused; ApplyPause(); });
    public void SetAutoPaused(bool paused) => Post(() => { if (_autoPaused != paused) { _autoPaused = paused; ApplyPause(); } });
    public void ApplySettings(Settings s)
    {
        bool mute = s.Mute; double vol = s.Volume; var st = s.SceneTime;
        var animations = new Dictionary<SceneKind, SceneAnimation>(s.SceneAnimations);
        Post(() => { _mute = mute; _volume = vol; _animations = animations; _sceneTime = st; _dirty = true; foreach (var sl in _slots.Values) sl.ApplyAudio(); });
    }
    public void Next() => Post(() => { foreach (var sl in _slots.Values) if (!sl.Frozen) sl.Advance(); _dirty = true; });

    // ---- Steuerung einzelner Rahmen per Maus (Aufruf vom UI-Thread) ----

    private readonly Dictionary<Guid, FrameControl> _controls = new();   // nur Render-Thread

    /// <summary>Wiedergabe eines Rahmens: normal, angehalten, vorwärts/rückwärts in Schleife mit Tempo.</summary>
    public void SetControl(Guid id, FrameControl c) => Post(() =>
    {
        if (c.Mode == FrameMode.Normal) _controls.Remove(id); else _controls[id] = c;
        if (_slots.TryGetValue(id, out var s)) s.SetControl(c);
        _dirty = true;
    });

    // Marker, der gerade mit dem Mausrad eingestellt wird ('A'/'B') – nur Render-Thread
    private readonly Dictionary<Guid, char> _markerEdit = new();

    /// <summary>Marker-Einstellmodus anzeigen ('\0' = aus).</summary>
    public void SetMarkerEdit(Guid id, char which) => Post(() =>
    {
        if (which == '\0') _markerEdit.Remove(id); else _markerEdit[id] = which;
        _dirty = true;
    });

    /// <summary>Angehaltenen Rahmen an eine Stelle springen lassen und das Bild dort zeigen.</summary>
    public void ShowAt(Guid id, double seconds) => Post(() =>
    {
        if (_slots.TryGetValue(id, out var s)) s.ShowAt(seconds);
    });

    /// <summary>Angehaltenen Rahmen vor-/zurückspulen.</summary>
    public void Scrub(Guid id, double seconds) => Post(() =>
    {
        if (_slots.TryGetValue(id, out var s)) s.Scrub(seconds);
    });

    /// <summary>Ordner-Rahmen: sofort die nächste Datei aus dem Ordner laden (Modus/Tempo bleiben).</summary>
    public void NextFile(Guid id) => Post(() =>
    {
        if (_slots.TryGetValue(id, out var s)) s.Next();
    });

    // Aktuelle Position je Video (Sekunden, Länge) – vom Render-Thread geschrieben, vom UI-Thread gelesen
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (double Pos, double Dur)> _positions = new();

    /// <summary>Position des gerade gezeigten Bildes eines Video-Rahmens (null, wenn unbekannt).</summary>
    public (double Pos, double Dur)? VideoPosition(Guid id) => _positions.TryGetValue(id, out var p) ? p : null;

    private void Post(Action a)
    {
        _commands.Enqueue(a);
        _wake.Set();
    }

    public void Dispose()
    {
        _stop = true;
        _wake.Set();
        _thread?.Join(3000);
        _host.Destroy();
    }

    // ------------------------------------------------------------ Render-Thread

    private void Run()
    {
        try
        {
            MediaFactory.MFStartup(true).CheckError();
            CreateDevice();
            SyncSlots();

            var clock = System.Diagnostics.Stopwatch.StartNew();
            long frameTicks = TimeSpan.TicksPerSecond / _fps;
            while (!_stop)
            {
                while (_commands.TryDequeue(out var cmd)) cmd();
                if (_stop) break;

                long start = clock.Elapsed.Ticks;
                bool dirty = _dirty;
                _dirty = false;
                long? nextDue = null;   // Ticks bis zur nächsten nötigen Aktualisierung

                if (!_paused)
                {
                    var now = DateTime.UtcNow;
                    foreach (var slot in _slots.Values)
                    {
                        // Fehler eines Elements (z. B. beim Dateiwechsel) betreffen nur dieses Element
                        try { dirty |= slot.Tick(now); }
                        catch (Exception ex) { slot.Fault(ex); dirty = true; }
                        var due = slot.NextDue(now, frameTicks);
                        if (due != null) nextDue = nextDue == null ? due : Math.Min(nextDue.Value, due.Value);
                    }
                }

                // Szene: läuft gleichmäßig weiter, angehalten steht sie (kein Zeichnen, keine Last)
                long nowTicks = clock.Elapsed.Ticks;
                if (_layout.BackgroundScene != SceneKind.None && !_sceneFailed && !_paused)
                {
                    if (_sceneLast != 0)
                        _sceneClock += Math.Min(0.2, (nowTicks - _sceneLast) / (double)TimeSpan.TicksPerSecond);
                    dirty = true;
                    long due = Math.Max(frameTicks, TimeSpan.TicksPerSecond / 30);   // Szenen höchstens 30 Bilder/s
                    nextDue = nextDue == null ? due : Math.Min(nextDue.Value, due);
                }
                _sceneLast = _paused ? 0 : nowTicks;

                if (dirty) Draw();

                if (nextDue == null) _wake.WaitOne();   // nichts bewegt sich: schlafen bis zum nächsten Befehl
                else
                {
                    long elapsed = clock.Elapsed.Ticks - start;
                    int ms = (int)Math.Max(1, (nextDue.Value - elapsed) / TimeSpan.TicksPerMillisecond);
                    _wake.WaitOne(ms);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("Pinwand-Fehler: " + ex);
            if (!_stop) Failed?.Invoke();
        }
        finally
        {
            Cleanup();
        }
    }

    private void CreateDevice()
    {
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0 };
        D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware,
            DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, levels,
            out _device).CheckError();
        using (var mt = _device!.QueryInterface<ID3D11Multithread>())
            mt.SetMultithreadProtected(true);   // die Media Engine nutzt das Gerät aus eigenen Threads

        using var dxgiDevice = _device.QueryInterface<IDXGIDevice>();
        using var adapter = dxgiDevice.GetAdapter();
        using var factory = adapter.GetParent<IDXGIFactory2>();
        var desc = new SwapChainDescription1
        {
            Width = (uint)_bounds.Width,
            Height = (uint)_bounds.Height,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            BufferUsage = Usage.RenderTargetOutput,
            BufferCount = 1,
            SwapEffect = SwapEffect.Discard,   // Blt-Modell: funktioniert in "layered" Kindfenstern
            Scaling = Scaling.Stretch,
            AlphaMode = Vortice.DXGI.AlphaMode.Ignore,
        };
        _swapChain = factory.CreateSwapChainForHwnd(_device, _host.Handle, desc);
        factory.MakeWindowAssociation(_host.Handle, WindowAssociationFlags.IgnoreAll);

        _d2dFactory = D2D1.D2D1CreateFactory<ID2D1Factory1>();
        _d2dDevice = _d2dFactory.CreateDevice(dxgiDevice);
        _dc = _d2dDevice.CreateDeviceContext(DeviceContextOptions.None);
        using (var surface = _swapChain.GetBuffer<IDXGISurface>(0))
            _target = _dc.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Ignore), 96, 96,
                BitmapOptions.Target | BitmapOptions.CannotDraw));
        _dc.Target = _target;
        _dc.AntialiasMode = Vortice.Direct2D1.AntialiasMode.PerPrimitive;

        _brush = _dc.CreateSolidColorBrush(new Color4(0.97f, 0.97f, 0.95f, 1f));
        _shadow = _dc.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 0.10f));
        _placeholder = _dc.CreateSolidColorBrush(new Color4(0.12f, 0.12f, 0.12f, 1f));
        // Rand von Formen: runde Ecken, sonst sticht die Linie an Kerben (Herz) weit ins Bild
        _roundStroke = _d2dFactory!.CreateStrokeStyle(new StrokeStyleProperties
        {
            LineJoin = LineJoin.Round, StartCap = CapStyle.Round, EndCap = CapStyle.Round, MiterLimit = 1,
        });

        _dxgiManager = MediaFactory.MFCreateDXGIDeviceManager();
        _dxgiManager.ResetDevice(_device).CheckError();
        _engineFactory = new IMFMediaEngineClassFactory();
        _dwrite = Vortice.DirectWrite.DWrite.DWriteCreateFactory<Vortice.DirectWrite.IDWriteFactory>();
        _wic = new IWICImagingFactory();
    }

    private void Cleanup()
    {
        foreach (var s in _slots.Values) s.Dispose();
        _slots.Clear();
        _background?.Dispose();
        _sceneBitmap?.Dispose();
        _scene?.Dispose();
        _brush?.Dispose(); _shadow?.Dispose(); _placeholder?.Dispose();
        foreach (var sc in _shapes.Values) sc.Dispose();
        _shapes.Clear();
        foreach (var mt in _materials.Values) mt.Bitmap?.Dispose();
        _materials.Clear();
        _roundStroke?.Dispose(); _roundStroke = null;
        foreach (var f in _textFormats.Values) f.Dispose();
        _textFormats.Clear();
        _dwrite?.Dispose();
        _target?.Dispose();
        _dc?.Dispose();
        _d2dDevice?.Dispose();
        _d2dFactory?.Dispose();
        _swapChain?.Dispose();
        _engineFactory?.Dispose();
        _dxgiManager?.Dispose();
        _wic?.Dispose();
        _device?.Dispose();
    }

    private void ApplyPause()
    {
        _paused = _userPaused || _autoPaused;
        foreach (var s in _slots.Values) s.SetPaused(_paused);
        _dirty = true;
    }

    /// <summary>Gleicht die Slots mit dem Layout ab; unveränderte Inhalte laufen weiter.</summary>
    private void SyncSlots()
    {
        if (_dc == null) return;
        var ids = _layout.Items.Select(i => i.Id).ToHashSet();
        foreach (var id in _slots.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _slots[id].Dispose();
            _slots.Remove(id);
            _running.TryRemove(id, out _);
        }
        foreach (var item in _layout.Items)
        {
            if (_slots.TryGetValue(item.Id, out var slot) && slot.Item.SameContent(item))
                slot.Item = item;
            else
            {
                if (slot != null) { slot.Dispose(); _slots.Remove(item.Id); }
                _slots[item.Id] = new Slot(this, item);
                if (_controls.TryGetValue(item.Id, out var ctl)) _slots[item.Id].SetControl(ctl);
            }
            _slots[item.Id].Layout();
        }
        PruneSharedPlaylists();
        PruneShapes(_layout.Items);
        if (_backgroundPath != _layout.BackgroundImage)
        {
            _background?.Dispose();
            _background = null;
            _backgroundPath = _layout.BackgroundImage;
            if (!string.IsNullOrEmpty(_backgroundPath) && File.Exists(_backgroundPath))
                _background = LoadImage(_backgroundPath, _bounds.Size, true, out _);
        }
        UpdateCurrent();
    }

    private void UpdateCurrent()
    {
        var first = _layout.Items.LastOrDefault();   // oberstes Element
        var file = first != null && _slots.TryGetValue(first.Id, out var s) ? s.CurrentFile : null;
        if (file != CurrentFile)
        {
            CurrentFile = file;
            CurrentChanged?.Invoke();
        }
    }

    // ------------------------------------------------------------ Zeichnen

    private void Draw()
    {
        var dc = _dc!;
        bool scene = RenderScene();   // vor BeginDraw: Direct3D zeichnet in die Szenen-Textur
        PrepareShapes();              // vor BeginDraw: Schatten-Bilder der Formen (nur bei Änderungen)
        dc.BeginDraw();
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(ToColor(_layout.BackgroundColor));
        if (scene)
            dc.DrawBitmap(_sceneBitmap!, new Rect(0, 0, _bounds.Width, _bounds.Height), 1f,
                Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        else if (_background != null)
        {
            var size = _background.PixelSize;
            dc.DrawBitmap(_background, new Rect(0, 0, _bounds.Width, _bounds.Height), 1f,
                Vortice.Direct2D1.BitmapInterpolationMode.Linear,
                CoverSource(size.Width, size.Height, _bounds.Width, _bounds.Height));
        }

        foreach (var item in _layout.Items)
        {
            if (!_slots.TryGetValue(item.Id, out var slot)) continue;
            DrawItem(dc, item, slot);
        }

        dc.Transform = Matrix3x2.Identity;
        var hr = dc.EndDraw();
        hr.CheckError();
        _swapChain!.Present(0, PresentFlags.None).CheckError();
    }

    /// <summary>Rechnet das aktuelle Bild der Szene; false, wenn keine Szene gewählt ist oder sie nicht läuft.</summary>
    private bool RenderScene()
    {
        if (_layout.BackgroundScene == SceneKind.None || _sceneFailed)
        {
            if (_scene != null) { _sceneBitmap?.Dispose(); _sceneBitmap = null; _scene.Dispose(); _scene = null; }
            return false;
        }
        try
        {
            _scene ??= new SceneRenderer(_device!);
            var size = SceneRenderer.RenderSize(_bounds.Size);
            if (_scene.EnsureSize(size.Width, size.Height) || _sceneBitmap == null)
            {
                _sceneBitmap?.Dispose();
                using var surface = _scene.Texture!.QueryInterface<IDXGISurface>();
                _sceneBitmap = _dc!.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
                    new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Ignore), 96, 96, BitmapOptions.None));
            }
            float seed = (_bounds.X + _bounds.Y) * 0.0137f;   // weitere Monitore zeigen eine andere Ansicht
            var kind = Scenes.Resolve(_layout.BackgroundScene);
            if (_scene.Render(kind, _sceneClock, _sceneTime, seed, _animations.GetValueOrDefault(kind))) return true;
        }
        catch (Exception ex) { Log.Write("Szene: " + ex.Message); }
        _sceneFailed = true;   // nicht bei jedem Bild erneut versuchen; Farbe/Bild bleibt sichtbar
        return false;
    }

    private void DrawItem(ID2D1DeviceContext dc, PinItem item, Slot slot)
    {
        var g = Geometry(item);
        var itemTransform = Matrix3x2.CreateRotation((float)(item.Rotation * Math.PI / 180), new Vector2(g.Cx, g.Cy));
        dc.Transform = itemTransform;

        var style = item.FrameStyle;
        var outer = new System.Drawing.RectangleF(g.Cx - g.W / 2, g.Cy - g.H / 2, g.W, g.H);
        float radius = PinFrame.Radius(style, g.W, g.H);
        var brush = _brush!;
        var content = g.Content;
        float dw = g.W, dh = g.H;   // Maße für Befestigungen
        float badgeR = 0;           // Schildgröße (0 = nach dem Inhalt)

        if (item.Shape != PinShape.Rectangle)
        {
            DrawShapedBody(dc, item, slot, g, itemTransform);
            dw = content.Width; dh = content.Height;
            // Schilder innerhalb der Form, oben bzw. unten am Rand (nur rechnen, wenn eins gezeigt wird)
            bool badges = slot.Frozen || _cropEdit.Contains(item.Id)
                          || (slot.IsSingleVideo && (item.LoopA != null || item.LoopB != null));
            if (badges)
            {
                badgeR = Math.Clamp(Math.Min(content.Width, content.Height) * 0.028f, 6, 13);   // Größe nach der ganzen Form
                content = ShapeBadgeArea(item, g);
            }
        }
        else
        {
            DrawRectBody(dc, item, slot, g, outer, radius, style, brush);
            if (style == PinFrameStyle.Outline && MaterialBitmap(item) is { } ob)
                dc.DrawBitmap(ob, new Rect(outer.X, outer.Y, outer.Width, outer.Height), 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
            else if (style == PinFrameStyle.Outline)
            {
                float lw = PinFrame.OutlineWidth(g.W, g.H, item.WidthK);
                brush.Color = ToColor(item.FrameColor);
                dc.DrawRectangle(new Rect(outer.X + lw / 2, outer.Y + lw / 2, outer.Width - lw, outer.Height - lw), brush, lw);
            }
        }

        // Steuerung auf dem Desktop: Pause-Symbol bzw. Schild "▶ 0,5×" / "◀ 2×" oben rechts im Inhalt
        if (slot.Frozen) DrawModeBadge(dc, brush, content, slot.Mode, slot.Speed, badgeR);
        // Marker A/B oben links: bei aktiver Schleife oder während ein Marker mit dem Mausrad eingestellt wird
        char edit = _markerEdit.TryGetValue(item.Id, out var me) ? me : '\0';
        if (slot.IsSingleVideo && (item.LoopA != null || item.LoopB != null) && (slot.LoopActive || edit != '\0'))
            DrawLoopBadge(dc, brush, content, item, edit, badgeR);
        // Ausschnitt einstellen: Hinweis unten im Inhalt
        if (_cropEdit.Contains(item.Id))
            DrawHintBadge(dc, brush, content, "Ziehen = verschieben · Mausrad = zoomen · Mittelklick = fertig", badgeR);

        // Befestigung (unabhängig vom Rahmenstil)
        var accent = Color.FromArgb(item.AccentColor);
        var dec = item.Decoration;
        if (PinFrame.IsTape(dec))
        {
            brush.Color = new Color4(accent.R / 255f, accent.G / 255f, accent.B / 255f, 0.78f);
            foreach (var t in PinFrame.TapeStrips(dec, dw, dh))
            {
                var c = new Vector2(g.Cx + t.Cx, g.Cy + t.Cy);
                dc.Transform = Matrix3x2.CreateRotation(t.Angle * MathF.PI / 180, c) * itemTransform;
                dc.FillRectangle(new Rect(c.X - t.W / 2, c.Y - t.H / 2, t.W, t.H), brush);
            }
            dc.Transform = itemTransform;
        }
        else if (PinFrame.IsPin(dec))
        {
            foreach (var p in PinFrame.PinHeads(dec, style, dw, dh, item.WidthK))
                DrawPinHead(dc, brush, g.Cx + p.Cx, g.Cy + p.Cy, p.R, accent);
        }
        else if (dec == PinDecoration.Clip)
        {
            var (o, i, sw) = PinFrame.Clip(dw, dh);
            var oo = new System.Drawing.RectangleF(g.Cx + o.X, g.Cy + o.Y, o.Width, o.Height);
            var ii = new System.Drawing.RectangleF(g.Cx + i.X, g.Cy + i.Y, i.Width, i.Height);
            brush.Color = new Color4(0, 0, 0, 0.25f);   // Schatten
            dc.DrawRoundedRectangle(new RoundedRectangle(new System.Drawing.RectangleF(oo.X + sw * 0.6f, oo.Y + sw, oo.Width, oo.Height), oo.Width / 2, oo.Width / 2), brush, sw);
            brush.Color = new Color4(accent.R / 255f, accent.G / 255f, accent.B / 255f, 1f);
            dc.DrawRoundedRectangle(new RoundedRectangle(oo, oo.Width / 2, oo.Width / 2), brush, sw);
            dc.DrawRoundedRectangle(new RoundedRectangle(ii, ii.Width / 2, ii.Width / 2), brush, sw);
        }
    }

    /// <summary>
    /// Zwischengespeicherte Geometrie einer Form: Umriss und Rand-Ringe (Rand = Umriss verbreitert ∩ Umriss).
    /// Wird nur neu berechnet, wenn sich Form, Größe, Position oder Rahmenstil ändern.
    /// </summary>
    private sealed class ShapeCache : IDisposable
    {
        public string Key = "";
        public ID2D1PathGeometry? Outline;
        public readonly List<(ID2D1PathGeometry Geo, int Argb)> Rings = new();
        /// <summary>Fertig gerechneter Schatten (jedes Bild neu zu glätten wäre teuer) und seine Lage.</summary>
        public ID2D1Bitmap1? Shadow;
        public Rect ShadowRect;
        public void Dispose()
        {
            Shadow?.Dispose(); Shadow = null;
            Outline?.Dispose();
            foreach (var r in Rings) r.Geo.Dispose();
            Rings.Clear();
        }
    }

    private readonly Dictionary<Guid, ShapeCache> _shapes = new();

    private ShapeCache GetShape(PinItem item, ItemGeometry g)
    {
        var content = g.Content;
        string key = FormattableString.Invariant(
            $"{item.Shape}|{item.ShapePoints}|{item.ShapeInner}|{item.FrameStyle}|{item.FrameWidth}|{item.FrameColor}|{item.Material}|{item.Shadow}|{g.Cx:0.##}|{g.Cy:0.##}|{g.W:0.##}|{g.H:0.##}");
        if (_shapes.TryGetValue(item.Id, out var c) && c.Key == key) return c;
        c?.Dispose();
        c = new ShapeCache { Key = key };
        _shapes[item.Id] = c;

        var pts = PinShapes.Outline(item, g.W, g.H);
        c.Outline = _d2dFactory!.CreatePathGeometry();
        using (var sink = c.Outline.Open())
        {
            sink.BeginFigure(new Vector2(g.Cx + pts[0].X, g.Cy + pts[0].Y), FigureBegin.Filled);
            for (int i = 1; i < pts.Length; i++) sink.AddLine(new Vector2(g.Cx + pts[i].X, g.Cy + pts[i].Y));
            sink.EndFigure(FigureEnd.Closed);
            sink.Close();
        }

        // Rand innen am Umriss: Linie doppelt so breit, nur der Teil innerhalb des Umrisses
        var style = item.FrameStyle;
        if (style == PinFrameStyle.Passepartout)
        {
            float o = PinFrame.PassepartoutOuter(content.Width, content.Height, item.WidthK), m = PinShapes.MatWidth(content.Width, content.Height, item.WidthK);
            AddRing(c, 2 * (o + m) + 3, unchecked((int)0x2E000000));   // feine Schattenkante zum Bild
            AddRing(c, 2 * (o + m), PinColors.Mat);
            if (!FrameMaterial.Applies(item)) AddRing(c, 2 * o, item.FrameColor);   // sonst: Werkstoff-Bild
        }
        else if (!FrameMaterial.Applies(item))
        {
            float b = PinShapes.BorderWidth(style, content.Width, content.Height, item.WidthK);
            if (b > 0) AddRing(c, 2 * b, item.FrameColor);
        }
        if (item.Shadow)
        {
            try { RenderShadow(c, content); }
            catch (Exception ex) { Log.Write("Schatten: " + ex.Message); c.Shadow?.Dispose(); c.Shadow = null; }
        }
        return c;
    }

    /// <summary>
    /// Schatten der Form einmal in ein Bild rechnen (4 weiche Stufen wie beim Rechteck).
    /// Läuft vor BeginDraw des Bildschirms, mit eigenem Zeichenvorgang auf dem Schatten-Bild.
    /// </summary>
    private void RenderShadow(ShapeCache c, Rect content)
    {
        var dc = _dc!;
        float s = Math.Max(3f, Math.Min(content.Width, content.Height) * 0.018f);
        var bounds = c.Outline!.GetBounds();
        float pad = 2 * s + 2;
        float x0 = bounds.Left - pad, y0 = bounds.Top - pad;
        int w = (int)Math.Ceiling(bounds.Right - bounds.Left + 2 * pad + s), h = (int)Math.Ceiling(bounds.Bottom - bounds.Top + 2 * pad + s);
        c.Shadow = dc.CreateBitmap(new SizeI(Math.Max(1, w), Math.Max(1, h)), IntPtr.Zero, 0, new BitmapProperties1(
            new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96, 96, BitmapOptions.Target));
        c.ShadowRect = new Rect(x0, y0, w, h);
        dc.Target = c.Shadow;
        try
        {
            dc.BeginDraw();
            dc.Transform = Matrix3x2.CreateTranslation(-x0 + s * 0.5f, -y0 + s * 0.9f);
            dc.Clear(new Color4(0, 0, 0, 0));
            for (int i = 1; i <= 4; i++)
            {
                float grow = s * i / 3f;
                dc.FillGeometry(c.Outline, _shadow!);
                dc.DrawGeometry(c.Outline, _shadow!, 2 * grow, _roundStroke);
            }
            dc.Transform = Matrix3x2.Identity;
            dc.EndDraw().CheckError();
        }
        finally { dc.Target = _target; }
    }

    /// <summary>Formen vor dem Zeichnen vorbereiten (Geometrie, Rand, Schatten-Bild) – nur bei Änderungen.</summary>
    private void PrepareShapes()
    {
        foreach (var item in _layout.Items)
        {
            if (!_slots.ContainsKey(item.Id)) continue;
            var g = Geometry(item);
            if (item.Shape != PinShape.Rectangle) GetShape(item, g);
            PrepareMaterial(item, g);
        }
    }

    private void AddRing(ShapeCache c, float strokeWidth, int argb)
    {
        using var widened = _d2dFactory!.CreatePathGeometry();
        using (var sink = widened.Open())
        {
            c.Outline!.Widen(strokeWidth, _roundStroke, null, 0.25f, sink);
            sink.Close();
        }
        var ring = _d2dFactory.CreatePathGeometry();
        using (var sink = ring.Open())
        {
            widened.CombineWithGeometry(c.Outline, CombineMode.Intersect, null, 0.25f, sink);
            sink.Close();
        }
        c.Rings.Add((ring, argb));
    }

    /// <summary>Zwischenspeicher der Formen von Elementen, die es nicht mehr gibt, freigeben.</summary>
    private void PruneShapes(IEnumerable<PinItem> items)
    {
        var ids = items.Select(i => i.Id).ToHashSet();
        foreach (var id in _materials.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _materials[id].Bitmap?.Dispose();
            _materials.Remove(id);
        }
        foreach (var id in _shapes.Keys.Where(k => !ids.Contains(k)).ToList())
        {
            _shapes[id].Dispose();
            _shapes.Remove(id);
        }
    }

    /// <summary>
    /// Rahmen in Form (Kreis, Stern, Herz …): Schatten, Inhalt in den Umriss gefüllt (Bitmap-Pinsel statt
    /// Masken-Ebene – deutlich sparsamer) und darüber der zwischengespeicherte Rand.
    /// </summary>
    private void DrawShapedBody(ID2D1DeviceContext dc, PinItem item, Slot slot, ItemGeometry g, Matrix3x2 itemTransform)
    {
        var brush = _brush!;
        var content = g.Content;
        var shape = GetShape(item, g);
        var geo = shape.Outline!;

        if (shape.Shadow != null)
            dc.DrawBitmap(shape.Shadow, shape.ShadowRect, 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);

        var bmp = slot.Bitmap;
        if (bmp == null) dc.FillGeometry(geo, _placeholder!);
        else if (item.Fit == PinFit.Fill)
        {
            // Bildausschnitt (wie beim Rechteck zugeschnitten) per Pinsel-Transformation auf die Formfläche legen
            var ps = slot.ContentSize;
            var src = Crop(item, ps, content);
            var m = Matrix3x2.CreateTranslation(-src.Left, -src.Top)
                    * Matrix3x2.CreateScale(content.Width / src.Width, content.Height / src.Height)
                    * Matrix3x2.CreateTranslation(content.Left, content.Top);
            using var bb = dc.CreateBitmapBrush(bmp,
                new BitmapBrushProperties1(ExtendMode.Clamp, ExtendMode.Clamp, Vortice.Direct2D1.InterpolationMode.Linear),
                new BrushProperties(1f, m));
            dc.FillGeometry(geo, bb);
        }
        else
        {
            // Einpassen: Rand der Form bleibt dunkel – mit Masken-Ebene (selten genutzt)
            dc.FillGeometry(geo, _placeholder!);
            dc.PushLayer(new LayerParameters1
            {
                ContentBounds = content,
                GeometricMask = geo,
                MaskAntialiasMode = Vortice.Direct2D1.AntialiasMode.PerPrimitive,
                MaskTransform = Matrix3x2.Identity,
                Opacity = 1f,
            }, null!);
            var ps = slot.ContentSize;
            dc.DrawBitmap(bmp, FitRect(ps.Width, ps.Height, content), 1f,
                Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
            dc.PopLayer();
        }

        foreach (var (ring, argb) in shape.Rings)
        {
            brush.Color = ToColor(argb);
            dc.FillGeometry(ring, brush);
        }
        if (MaterialBitmap(item) is { } mb)
            dc.DrawBitmap(mb, new Rect(g.Cx - g.W / 2, g.Cy - g.H / 2, g.W, g.H), 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
    }

    /// <summary>
    /// Bereich für Schilder in einer Form: oben die erste Höhe, auf der Tempo- und Marker-Schild nebeneinander
    /// ganz in die Form passen (innerhalb des Randes), unten entsprechend. Ersatz: verkleinerte Mitte.
    /// </summary>
    private static Rect ShapeBadgeArea(PinItem item, ItemGeometry g)
    {
        var box = g.Content;
        float r = Math.Clamp(Math.Min(box.Width, box.Height) * 0.028f, 6, 13);
        float border = item.FrameStyle == PinFrameStyle.Passepartout
            ? PinFrame.PassepartoutOuter(box.Width, box.Height, item.WidthK) + PinShapes.MatWidth(box.Width, box.Height, item.WidthK)
            : PinShapes.BorderWidth(item.FrameStyle, box.Width, box.Height, item.WidthK);
        var pts = PinShapes.Outline(item, g.W, g.H);
        var a = PinShapes.BadgeArea(pts, 19 * r, 3.2f * r, border + r * 0.4f);
        if (!a.IsEmpty)
            return new Rect(g.Cx + a.X - r * 0.6f, g.Cy + a.Y - r * 0.2f, a.Width + r * 1.2f, a.Height + r * 0.4f);
        float k = PinShapes.BadgeScale(item);
        return new Rect(g.Cx - box.Width * k / 2, g.Cy - box.Height * k / 2, box.Width * k, box.Height * k);
    }

    // ---- Rahmenleisten mit Werkstoff (Gold, Holz …): einmal je Größe/Einstellung gerechnet, dann nur noch gezeichnet

    private readonly Dictionary<Guid, (string Key, ID2D1Bitmap1? Bitmap)> _materials = new();

    private ID2D1Bitmap1? MaterialBitmap(PinItem item) =>
        _materials.TryGetValue(item.Id, out var m) ? m.Bitmap : null;

    /// <summary>Werkstoff-Bild eines Elements bei Bedarf (neu) rechnen – vor BeginDraw.</summary>
    private void PrepareMaterial(PinItem item, ItemGeometry g)
    {
        if (!FrameMaterial.Applies(item))
        {
            if (_materials.Remove(item.Id, out var old)) old.Bitmap?.Dispose();
            return;
        }
        string key = FrameMaterial.Key(item, (int)MathF.Round(g.W), (int)MathF.Round(g.H));
        if (_materials.TryGetValue(item.Id, out var cur) && cur.Key == key) return;
        cur.Bitmap?.Dispose();
        ID2D1Bitmap1? bmp = null;
        try
        {
            using var src = FrameMaterial.Render(item, g.W, g.H, 1f);
            if (src != null)
            {
                var data = src.LockBits(new System.Drawing.Rectangle(0, 0, src.Width, src.Height),
                    System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                try
                {
                    bmp = _dc!.CreateBitmap(new SizeI(src.Width, src.Height), data.Scan0, (uint)data.Stride, new BitmapProperties1(
                        new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
                }
                finally { src.UnlockBits(data); }
            }
        }
        catch (Exception ex) { Log.Write("Rahmen-Werkstoff: " + ex.Message); }
        _materials[item.Id] = (key, bmp);
    }

    /// <summary>Rechteckiger Rahmen (bisherige Stile): Schatten, Rahmenfläche und Inhalt.</summary>
    private void DrawRectBody(ID2D1DeviceContext dc, PinItem item, Slot slot, ItemGeometry g,
        System.Drawing.RectangleF outer, float radius, PinFrameStyle style, ID2D1SolidColorBrush brush)
    {
        if (item.Shadow)
        {
            float s = Math.Max(3f, Math.Min(g.W, g.H) * 0.018f);
            for (int i = 1; i <= 4; i++)
            {
                float grow = s * i / 3f;
                var r = new RoundedRectangle(
                    new System.Drawing.RectangleF(outer.Left + s * 0.5f - grow, outer.Top + s * 0.9f - grow, outer.Width + 2 * grow, outer.Height + 2 * grow),
                    grow + radius, grow + radius);
                dc.FillRoundedRectangle(r, _shadow!);
            }
        }

        var matBmp = MaterialBitmap(item);
        if (style is not (PinFrameStyle.None or PinFrameStyle.Outline))
        {
            brush.Color = ToColor(item.FrameColor);
            if (matBmp != null)
            {
                // Leiste als Werkstoff-Bild; darunter nur die Innenfläche (sichtbar bei "Einpassen")
                if (style != PinFrameStyle.Passepartout) dc.FillRectangle(g.Content, brush);
                dc.DrawBitmap(matBmp, new Rect(outer.X, outer.Y, outer.Width, outer.Height), 1f,
                    Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
            }
            else if (radius > 0) dc.FillRoundedRectangle(new RoundedRectangle(outer, radius, radius), brush);
            else dc.FillRectangle(new Rect(outer.X, outer.Y, outer.Width, outer.Height), brush);

            if (style == PinFrameStyle.Passepartout)
            {
                // Karton innerhalb der Rahmenleiste, mit feiner Schattenkante zum Bild
                float o = PinFrame.PassepartoutOuter(g.W, g.H, item.WidthK);
                brush.Color = ToColor(PinColors.Mat);
                dc.FillRectangle(new Rect(outer.X + o, outer.Y + o, outer.Width - 2 * o, outer.Height - 2 * o), brush);
                brush.Color = new Color4(0, 0, 0, 0.18f);
                var c = g.Content;
                dc.DrawRectangle(new Rect(c.Left - 1, c.Top - 1, c.Width + 2, c.Height + 2), brush, 1.5f);
            }
            else if (style == PinFrameStyle.Film)
            {
                brush.Color = new Color4(0.93f, 0.93f, 0.9f, 0.9f);
                foreach (var hole in PinFrame.FilmHoles(g.W, g.H, item.WidthK))
                    dc.FillRoundedRectangle(new RoundedRectangle(
                        new System.Drawing.RectangleF(g.Cx + hole.X, g.Cy + hole.Y, hole.W, hole.H), hole.H * 0.18f, hole.H * 0.18f), brush);
            }
        }

        // Inhalt (bei abgerundetem Rahmen mit abgerundeten Ecken beschnitten)
        var content = g.Content;
        float inner = PinFrame.InnerRadius(style, g.W, g.H, item.WidthK);
        ID2D1RoundedRectangleGeometry? mask = null;
        if (inner > 0)
        {
            mask = _d2dFactory!.CreateRoundedRectangleGeometry(new RoundedRectangle(
                new System.Drawing.RectangleF(content.Left, content.Top, content.Width, content.Height), inner, inner));
            dc.PushLayer(new LayerParameters1
            {
                ContentBounds = new Rect(content.Left, content.Top, content.Width, content.Height),
                GeometricMask = mask,
                MaskAntialiasMode = Vortice.Direct2D1.AntialiasMode.PerPrimitive,
                MaskTransform = Matrix3x2.Identity,
                Opacity = 1f,
            }, null!);
        }

        var bmp = slot.Bitmap;
        if (bmp == null) dc.FillRectangle(content, _placeholder!);
        else
        {
            var ps = slot.ContentSize;
            if (item.Fit == PinFit.Fill)
                dc.DrawBitmap(bmp, content, 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear, Crop(item, ps, content));
            else
                dc.DrawBitmap(bmp, FitRect(ps.Width, ps.Height, content), 1f,
                    Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }

        if (mask != null)
        {
            dc.PopLayer();
            mask.Dispose();
        }
    }

    private static void DrawPinHead(ID2D1DeviceContext dc, ID2D1SolidColorBrush brush, float x, float y, float r, Color accent)
    {
        {
            brush.Color = new Color4(0, 0, 0, 0.28f);
            dc.FillEllipse(new Ellipse(new Vector2(x + r * 0.35f, y + r * 0.5f), r, r), brush);
            brush.Color = new Color4(accent.R / 255f, accent.G / 255f, accent.B / 255f, 1f);
            dc.FillEllipse(new Ellipse(new Vector2(x, y), r, r), brush);
            brush.Color = new Color4(0, 0, 0, 0.18f);
            dc.FillEllipse(new Ellipse(new Vector2(x + r * 0.15f, y + r * 0.2f), r * 0.75f, r * 0.75f), brush);
            brush.Color = new Color4(accent.R / 255f, accent.G / 255f, accent.B / 255f, 1f);
            dc.FillEllipse(new Ellipse(new Vector2(x - r * 0.1f, y - r * 0.1f), r * 0.72f, r * 0.72f), brush);
            brush.Color = new Color4(1, 1, 1, 0.55f);
            dc.FillEllipse(new Ellipse(new Vector2(x - r * 0.35f, y - r * 0.38f), r * 0.25f, r * 0.2f), brush);
        }
    }

    private void DrawModeBadge(ID2D1DeviceContext dc, ID2D1SolidColorBrush brush, Rect content, FrameMode mode, double speed, float rr = 0)
    {
        // klein und halbtransparent, damit es kaum auffällt
        const float backAlpha = 0.28f, foreAlpha = 0.62f;
        float r = rr > 0 ? rr : Math.Clamp(Math.Min(content.Width, content.Height) * 0.028f, 6, 13);   // halbe Schildhöhe
        float y = content.Top + r * 1.6f;
        if (mode == FrameMode.Paused)
        {
            float x = content.Right - r * 1.6f;
            brush.Color = new Color4(0, 0, 0, backAlpha);
            dc.FillEllipse(new Ellipse(new Vector2(x, y), r, r), brush);
            brush.Color = new Color4(1, 1, 1, foreAlpha);
            float bw = r * 0.26f, bh = r * 0.9f, gap = r * 0.18f;
            dc.FillRectangle(new Rect(x - gap - bw, y - bh / 2, bw, bh), brush);
            dc.FillRectangle(new Rect(x + gap, y - bh / 2, bw, bh), brush);
            return;
        }

        // Schild mit Pfeil und Tempo
        string text = FrameControl.SpeedLabel(speed);
        float fontSize = r * 1.05f;
        var format = TextFormat(fontSize);
        float textW;
        using (var layout = _dwrite!.CreateTextLayout(text, format, 1000, 1000)) textW = layout.Metrics.Width;
        float arrow = r * 0.9f, pad = r * 0.55f;
        float w = pad + arrow + r * 0.35f + textW + pad;
        float x0 = content.Right - r * 0.6f - w;
        brush.Color = new Color4(0, 0, 0, backAlpha);
        dc.FillRoundedRectangle(new RoundedRectangle(new System.Drawing.RectangleF(x0, y - r, w, 2 * r), r, r), brush);

        brush.Color = new Color4(1, 1, 1, foreAlpha);
        float ax = x0 + pad, ah = arrow;
        using (var tri = _d2dFactory!.CreatePathGeometry())
        {
            using (var sink = tri.Open())
            {
                if (mode == FrameMode.Forward)
                {
                    sink.BeginFigure(new Vector2(ax, y - ah / 2), FigureBegin.Filled);
                    sink.AddLine(new Vector2(ax + arrow * 0.85f, y));
                    sink.AddLine(new Vector2(ax, y + ah / 2));
                }
                else
                {
                    sink.BeginFigure(new Vector2(ax + arrow * 0.85f, y - ah / 2), FigureBegin.Filled);
                    sink.AddLine(new Vector2(ax, y));
                    sink.AddLine(new Vector2(ax + arrow * 0.85f, y + ah / 2));
                }
                sink.EndFigure(FigureEnd.Closed);
                sink.Close();
            }
            dc.FillGeometry(tri, brush);
        }
        dc.DrawText(text, format, new Rect(ax + arrow + r * 0.35f, y - r, textW + 4, 2 * r), brush);
    }

    /// <summary>
    /// Kleines Schild oben links mit den Markern: sonst nur "A  B", beim Einstellen mit Zeiten ("A 0:05,2  B 0:09,8");
    /// per Mausrad ist der eingestellte Wert hell und das Schild etwas kräftiger.
    /// </summary>
    private void DrawLoopBadge(ID2D1DeviceContext dc, ID2D1SolidColorBrush brush, Rect content, PinItem item, char edit, float rr = 0)
    {
        float r = rr > 0 ? rr : Math.Clamp(Math.Min(content.Width, content.Height) * 0.028f, 6, 13);
        float y = content.Top + r * 1.6f;
        var format = TextFormat(r * 1.05f);
        var parts = new List<(string Text, char Which, float W)>();
        foreach (var (which, v) in new[] { ('A', item.LoopA), ('B', item.LoopB) })
        {
            if (v is not double t) continue;
            // im Normalbetrieb nur "A B"; die Zeiten erst beim Einstellen (Mausrad oder Schieberegler)
            string text = edit == '\0' ? which.ToString() : which + " " + PinItem.TimeLabel(t);
            using var layout = _dwrite!.CreateTextLayout(text, format, 1000, 1000);
            parts.Add((text, which, layout.Metrics.Width));
        }
        if (parts.Count == 0) return;
        float pad = r * 0.6f, gap = r * 0.8f;
        float w = pad * 2 + parts.Sum(p => p.W) + gap * (parts.Count - 1);
        float x = content.Left + r * 0.6f;
        brush.Color = new Color4(0, 0, 0, edit != '\0' ? 0.5f : 0.28f);
        dc.FillRoundedRectangle(new RoundedRectangle(new System.Drawing.RectangleF(x, y - r, w, 2 * r), r, r), brush);
        x += pad;
        foreach (var p in parts)
        {
            // edit 'A'/'B': dieser Wert hell, der andere gedämpft; 'S' (Schieberegler offen, nichts gewählt): beide normal
            float a = edit is not ('A' or 'B') ? 0.62f : edit == p.Which ? 1f : 0.4f;
            brush.Color = edit == p.Which ? new Color4(1f, 0.85f, 0.3f, a) : new Color4(1, 1, 1, a);
            dc.DrawText(p.Text, format, new Rect(x, y - r, p.W + 4, 2 * r), brush);
            x += p.W + gap;
        }
    }

    /// <summary>Kleines Hinweis-Schild unten mittig im Inhalt (passt sich der Breite an).</summary>
    private void DrawHintBadge(ID2D1DeviceContext dc, ID2D1SolidColorBrush brush, Rect content, string text, float rr = 0)
    {
        float r = rr > 0 ? rr : Math.Clamp(Math.Min(content.Width, content.Height) * 0.028f, 6, 13);
        var format = TextFormat(r * 1.0f);
        float textW;
        using (var layout = _dwrite!.CreateTextLayout(text, format, 4000, 1000)) textW = layout.Metrics.Width;
        float pad = r * 0.7f, w = textW + 2 * pad;
        if (w > content.Width - 2 * r)
        {
            // zu schmal: kürzer
            text = "Ziehen · Rad · Mittelklick";
            using var layout = _dwrite!.CreateTextLayout(text, format, 4000, 1000);
            textW = layout.Metrics.Width; w = textW + 2 * pad;
        }
        float x = content.Left + (content.Width - w) / 2, y = content.Bottom - r * 1.6f;
        brush.Color = new Color4(0, 0, 0, 0.5f);
        dc.FillRoundedRectangle(new RoundedRectangle(new System.Drawing.RectangleF(x, y - r, w, 2 * r), r, r), brush);
        brush.Color = new Color4(1f, 0.85f, 0.3f, 1f);
        dc.DrawText(text, format, new Rect(x + pad, y - r, textW + 4, 2 * r), brush);
    }

    private readonly Dictionary<int, Vortice.DirectWrite.IDWriteTextFormat> _textFormats = new();

    private Vortice.DirectWrite.IDWriteTextFormat TextFormat(float size)
    {
        int key = (int)Math.Round(size);
        if (!_textFormats.TryGetValue(key, out var f))
        {
            f = _dwrite!.CreateTextFormat("Segoe UI", Vortice.DirectWrite.FontWeight.SemiBold, Vortice.DirectWrite.FontStyle.Normal, Math.Max(6, key));
            f.ParagraphAlignment = Vortice.DirectWrite.ParagraphAlignment.Center;
            f.TextAlignment = Vortice.DirectWrite.TextAlignment.Leading;
            _textFormats[key] = f;
        }
        return f;
    }

    private readonly record struct ItemGeometry(float Cx, float Cy, float W, float H, Rect Content);

    private ItemGeometry Geometry(PinItem item)
    {
        float w = (float)(Math.Clamp(item.W, 0.01, 1) * _bounds.Width);
        float h = (float)(Math.Clamp(item.H, 0.01, 1) * _bounds.Height);
        float cx = (float)(item.X * _bounds.Width), cy = (float)(item.Y * _bounds.Height);
        if (item.Shape != PinShape.Rectangle)
        {
            // Form: Inhalt füllt die Form, der Rand liegt innen auf dem Umriss
            var (bw, bh) = PinShapes.Box(item, w, h);
            return new ItemGeometry(cx, cy, w, h, new Rect(cx - bw / 2, cy - bh / 2, Math.Max(1, bw), Math.Max(1, bh)));
        }
        var i = PinFrame.Insets(item.FrameStyle, w, h, item.WidthK);
        var content = new Rect(cx - w / 2 + i.L, cy - h / 2 + i.T, Math.Max(1, w - i.L - i.R), Math.Max(1, h - i.T - i.B));
        return new ItemGeometry(cx, cy, w, h, content);
    }

    /// <summary>Quellausschnitt, damit ein Bild die Zielfläche ohne Balken füllt (zentriert zuschneiden).</summary>
    /// <summary>
    /// Quellausschnitt eines Elements bei "Füllen" (Zoom und Verschiebung) und für die Steuerung per Maus merken,
    /// wie viele Bildschirmpixel der Ausschnitt in jede Richtung überstehen kann.
    /// </summary>
    private Rect Crop(PinItem item, Size ps, Rect content)
    {
        var c = item.CoverCrop(ps.Width, ps.Height, content.Width, content.Height);
        float rx = (ps.Width - c.W) * content.Width / Math.Max(1e-3f, c.W);
        float ry = (ps.Height - c.H) * content.Height / Math.Max(1e-3f, c.H);
        _panRange[item.Id] = (rx, ry);
        return new Rect(c.X, c.Y, c.W, c.H);
    }

    // Überstand des Bildausschnitts je Element in Bildschirmpixeln – vom Render-Thread geschrieben, vom UI-Thread gelesen
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, (float X, float Y)> _panRange = new();

    /// <summary>Wie weit sich der Bildausschnitt verschieben lässt (Bildschirmpixel, ganzer Weg von Rand zu Rand).</summary>
    public (float X, float Y)? PanRange(Guid id) => _panRange.TryGetValue(id, out var r) ? r : null;

    /// <summary>Zoom und Lage des Bildausschnitts sofort setzen (beim Ziehen – ohne das ganze Layout neu abzugleichen).</summary>
    public void SetCrop(Guid id, double zoom, double panX, double panY) => Post(() =>
    {
        var it = _layout.Items.FirstOrDefault(i => i.Id == id);
        if (it == null) return;
        it.Zoom = zoom; it.PanX = panX; it.PanY = panY;
        if (_slots.TryGetValue(id, out var s)) { s.Item.Zoom = zoom; s.Item.PanX = panX; s.Item.PanY = panY; }
        _dirty = true;
    });

    // Rahmen, deren Ausschnitt gerade per Maus eingestellt wird (Hinweis-Schild) – nur Render-Thread
    private readonly HashSet<Guid> _cropEdit = new();

    public void SetCropEdit(Guid id, bool on) => Post(() =>
    {
        if (on) _cropEdit.Add(id); else _cropEdit.Remove(id);
        _dirty = true;
    });

    private static Rect CoverSource(float sw, float sh, float dw, float dh)
    {
        if (sw <= 0 || sh <= 0 || dw <= 0 || dh <= 0) return new Rect(0, 0, Math.Max(1, sw), Math.Max(1, sh));
        float sa = sw / sh, da = dw / dh;
        if (sa > da) { float w = sh * da; return new Rect((sw - w) / 2, 0, w, sh); }
        float h = sw / da; return new Rect(0, (sh - h) / 2, sw, h);
    }

    private static Rect FitRect(float sw, float sh, Rect area)
    {
        if (sw <= 0 || sh <= 0) return area;
        float s = Math.Min(area.Width / sw, area.Height / sh);
        float w = sw * s, h = sh * s;
        return new Rect(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
    }

    private static Color4 ToColor(int argb)
    {
        var c = Color.FromArgb(argb);
        return new Color4(c.R / 255f, c.G / 255f, c.B / 255f, 1f);
    }

    // ------------------------------------------------------------ Bilder (WIC)

    /// <summary>Lädt ein Bild direkt aus der Originaldatei, dreht es nach EXIF und verkleinert es
    /// auf höchstens die benötigte Größe (spart Grafikspeicher).</summary>
    private ID2D1Bitmap1? LoadImage(string path, Size maxSize, bool cover, out Size size)
    {
        size = Size.Empty;
        try
        {
            using var decoder = _wic!.CreateDecoderFromFileName(path, FileAccess.Read, DecodeOptions.CacheOnDemand);
            using var frame = decoder.GetFrame(0);
            IWICBitmapSource source = frame;
            var disposables = new List<IDisposable>();
            try
            {
                int orientation = ReadExifOrientation(frame);
                var transform = orientation switch
                {
                    3 => BitmapTransformOptions.Rotate180,
                    6 => BitmapTransformOptions.Rotate90,
                    8 => BitmapTransformOptions.Rotate270,
                    _ => BitmapTransformOptions.Rotate0,
                };
                if (transform != BitmapTransformOptions.Rotate0)
                {
                    var rot = _wic.CreateBitmapFlipRotator();
                    rot.Initialize(source, transform);
                    disposables.Add(rot);
                    source = rot;
                }

                var s = source.Size;
                double scale = cover
                    ? Math.Max((double)maxSize.Width / s.Width, (double)maxSize.Height / s.Height)
                    : Math.Min((double)maxSize.Width / s.Width, (double)maxSize.Height / s.Height);
                if (scale < 1)
                {
                    var scaler = _wic.CreateBitmapScaler();
                    scaler.Initialize(source, (uint)Math.Max(1, s.Width * scale), (uint)Math.Max(1, s.Height * scale),
                        Vortice.WIC.BitmapInterpolationMode.Fant);
                    disposables.Add(scaler);
                    source = scaler;
                }

                var conv = _wic.CreateFormatConverter();
                conv.Initialize(source, Vortice.WIC.PixelFormat.Format32bppPBGRA, BitmapDitherType.None, null, 0, BitmapPaletteType.Custom);
                disposables.Add(conv);
                var bmp = _dc!.CreateBitmapFromWicBitmap(conv, new BitmapProperties1(
                    new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Premultiplied), 96, 96, BitmapOptions.None));
                var px = bmp.PixelSize;
                size = new Size((int)px.Width, (int)px.Height);
                return bmp;
            }
            finally
            {
                foreach (var d in disposables) d.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Bild nicht lesbar: {path}: {ex.Message}");
            return null;
        }
    }

    private static int ReadExifOrientation(IWICBitmapFrameDecode frame)
    {
        try
        {
            using var reader = frame.MetadataQueryReader;
            foreach (var q in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
            {
                try
                {
                    var v = reader.GetMetadataByName(q).Value;
                    if (v != null) return Convert.ToInt32(v);
                }
                catch { }
            }
        }
        catch { }
        return 1;
    }

    // ------------------------------------------------------------ Gemeinsame Ordner-Listen

    // Elemente mit demselben Ordner (und derselben Reihenfolge) teilen sich eine Liste. Jedes nimmt
    // die nächste Datei, die gerade in keinem anderen dieser Elemente läuft – wie bei den Kacheln.
    private readonly Dictionary<string, Playlist> _shared = new();

    private Playlist SharedPlaylist(PinItem item)
    {
        if (!_shared.TryGetValue(item.FolderKey, out var pl))
            _shared[item.FolderKey] = pl = new Playlist(item.Source, item.Shuffle, includeImages: true);
        return pl;
    }

    private string? NextDistinct(Slot slot, Playlist pl)
    {
        string? first = pl.Next();
        if (first == null) return null;
        string? p = first;
        for (int i = 0; i < pl.Count; i++)
        {
            bool inUse = _slots.Values.Any(s => s != slot && s.Playlist == pl &&
                string.Equals(s.CurrentFile, p, StringComparison.OrdinalIgnoreCase));
            if (!inUse) return p;
            p = pl.Next();
            if (p == null) break;
        }
        return first;   // weniger Dateien als Elemente: Wiederholung unvermeidlich
    }

    private void PruneSharedPlaylists()
    {
        var used = _slots.Values.Where(s => s.Item.FolderDistinct && s.Item.IsFolder).Select(s => s.Item.FolderKey).ToHashSet();
        foreach (var key in _shared.Keys.Where(k => !used.Contains(k)).ToList()) _shared.Remove(key);
    }

    // ------------------------------------------------------------ Ein Element der Pinwand

    private sealed class Slot : IDisposable
    {
        private readonly PinboardRenderer _r;
        private readonly Playlist? _playlist;
        private IMFMediaEngine? _engine;
        private MediaEngineNotifyDelegate? _notify;   // Referenz halten, solange die Engine lebt
        private ID3D11Texture2D? _texture;
        private ID2D1Bitmap1? _videoBitmap;
        private ID2D1Bitmap1? _image;
        private Size _imageSize, _texSize;
        private volatile bool _ended, _error;
        private bool _isVideo, _hasFrame;
        private DateTime _imageUntil = DateTime.MaxValue;
        private int _failCount;

        public PinItem Item;
        public string? CurrentFile { get; private set; }
        public ID2D1Bitmap1? Bitmap => _isVideo ? (_hasFrame ? _videoBitmap : null) : _image;
        public Size ContentSize => _isVideo ? _texSize : _imageSize;
        /// <summary>Liste dieses Ordner-Elements; bei "verschiedene Dateien" mit anderen Elementen geteilt.</summary>
        public Playlist? Playlist => _playlist;

        public Slot(PinboardRenderer r, PinItem item)
        {
            _r = r;
            Item = item;
            if (item.IsFolder)
                _playlist = item.FolderDistinct
                    ? r.SharedPlaylist(item)
                    : new Playlist(item.Source, item.Shuffle, includeImages: true);
            if (r._resume.Remove(item.Id, out var st) && Belongs(st.File) && File.Exists(st.File))
            {
                Open(st.File);
                _resumeAt = st.Pos;
            }
            else Advance();
        }

        private double _resumeAt = -1;   // Position, sobald das Video geladen ist (-1 = keine)

        /// <summary>Gehört die Datei zur Quelle dieses Rahmens (nicht zu einem Rahmen gleicher Id auf einem anderen Desktop)?</summary>
        private bool Belongs(string file) => _playlist == null
            ? string.Equals(file, Item.Source, StringComparison.OrdinalIgnoreCase)
            : file.StartsWith(Item.Source.TrimEnd('\\', '/') + "\\", StringComparison.OrdinalIgnoreCase);

        public void ResumeAt(string file, double pos)
        {
            if (string.Equals(file, CurrentFile, StringComparison.OrdinalIgnoreCase)) _resumeAt = pos;
        }

        private void Resume()
        {
            if (_resumeAt < 0) return;
            double dur = _engine!.Duration;
            if (!double.IsFinite(dur) || dur <= 0) return;   // noch nicht geladen
            double t = Math.Clamp(_resumeAt, 0, Math.Max(0, dur - 0.1));
            _resumeAt = -1;
            try
            {
                if (Mode == FrameMode.Paused) SeekAndShow(t);
                else if (Stepping) _revPos = t;
                else { _engine.CurrentTime = t; _ended = false; }
            }
            catch (Exception ex) { Log.Write("Fortsetzen: " + ex.Message); }
        }

        /// <summary>Zielgröße des Inhalts in Pixeln (für Bild- und Texturgröße).</summary>
        private Size TargetSize()
        {
            var g = _r.Geometry(Item);
            return new Size(Math.Max(16, (int)g.Content.Width), Math.Max(16, (int)g.Content.Height));
        }

        /// <summary>Von Hand weiterschalten (Rahmen-Menü) – nur bei Ordnern.</summary>
        public void Next()
        {
            if (_playlist == null) return;
            _failCount = 0;
            Advance();
        }

        public void Advance()
        {
            string? path = _playlist == null ? Item.Source
                : Item.FolderDistinct ? _r.NextDistinct(this, _playlist)
                : _playlist.Next();
            if (path == null || !File.Exists(path)) { Clear(); CurrentFile = null; return; }
            Open(path);
        }

        private void Open(string path)
        {
            CurrentFile = path;
            _resumeAt = -1;
            _r._running[Item.Id] = (path, 0);
            _ended = _error = false;
            _r._positions.TryRemove(Item.Id, out _);
            if (Playlist.IsImage(path))
            {
                StopVideo();
                _isVideo = false;
                _image?.Dispose();
                _image = _r.LoadImage(path, TargetSize(), Item.Fit == PinFit.Fill, out _imageSize);
                _imageUntil = _playlist != null ? DateTime.UtcNow.AddSeconds(Math.Max(1, Item.ImageSeconds)) : DateTime.MaxValue;
                if (_image == null) _error = true;
                _r._dirty = true;
                return;
            }

            _image?.Dispose(); _image = null;
            _isVideo = true;
            _hasFrame = false;
            _lastPts = -1;
            _pauseOnNextFrame = false;
            try
            {
                EnsureEngine();
                var ex = _engine!.QueryInterface<IMFMediaEngineEx>();
                using var stream = MediaFactory.MFCreateFile(FileAccessMode.MfAccessModeRead,
                    FileOpenMode.MfOpenModeFailIfNotExist, FileFlags.None, path);   // liest die Originaldatei
                ex.SetSourceFromByteStream(stream, path);
                ex.Dispose();
                ApplyModeToEngine();   // Schleife, Tempo, Abspielen je nach Modus des Rahmens
            }
            catch (Exception e)
            {
                Log.Write($"Video nicht abspielbar: {path}: {e.Message}");
                _error = true;
            }
        }

        private void EnsureEngine()
        {
            if (_engine != null) return;
            using var attr = MediaFactory.MFCreateAttributes(2);
            attr.Set(new Guid("065702da-1094-486d-8617-ee7cc4ee4648"), _r._dxgiManager!);          // MF_MEDIA_ENGINE_DXGI_MANAGER
            attr.Set(new Guid("5066893c-8cf9-42bc-8b8a-472212e52726"), (uint)Format.B8G8R8A8_UNorm); // MF_MEDIA_ENGINE_VIDEO_OUTPUT_FORMAT
            _notify = OnEngineEvent;
            _engine = _r._engineFactory!.CreateInstance(MediaEngineCreateFlags.None, attr, _notify);
        }

        private void OnEngineEvent(MediaEngineEvent e, nuint p1, int p2)
        {            if (e == MediaEngineEvent.Ended) { _ended = true; _r._wake.Set(); }
            else if (e == MediaEngineEvent.Error) { _error = true; _r._wake.Set(); }
            else if (e is MediaEngineEvent.FirstFrameReady or MediaEngineEvent.LoadedMetadata) _r._wake.Set();
        }

        public void ApplyAudio()
        {
            if (_engine == null) return;
            try
            {
                _engine.Muted = _r._mute || !Item.Sound || Mode == FrameMode.Backward;
                _engine.Volume = Math.Clamp(_r._volume, 0, 1);
            }
            catch { }
        }

        public void SetPaused(bool paused)
        {
            if (_engine == null || !_isVideo) return;
            try
            {
                if (paused) _engine.Pause();
                else if (RunsContinuously && !_ended) _engine.Play();   // angehaltene/rückwärts-schrittweise bleiben stehen
                if (!paused && Stepping) _revLast = DateTime.UtcNow;
            }
            catch { }
        }

        /// <summary>Nach Größenänderung: Bild/Textur passend neu anlegen.</summary>
        public void Layout()
        {
            var t = TargetSize();
            if (!_isVideo && CurrentFile != null && _image != null)
            {
                // Bild nur neu laden, wenn es deutlich zu klein geworden ist
                if (t.Width > _imageSize.Width * 1.3 && t.Height > _imageSize.Height * 1.3)
                    Open(CurrentFile);
            }
            // Videos: EnsureTexture vergleicht die Zielgröße bei jedem Bild selbst und legt die
            // Textur nur neu an, wenn sie sich wirklich geändert hat (nicht bei jedem Verschieben).
        }

        /// <summary>true, wenn neu gezeichnet werden muss.</summary>
        public bool Tick(DateTime now)
        {
            if (_error)
            {
                _error = false;
                if (_playlist != null && ++_failCount <= Math.Max(_playlist.Count, 1)) { Advance(); return true; }
                return false;
            }
            // Angehalten: kein Nachladen der nächsten Datei
            if (_ended && _playlist != null && !Frozen) { _ended = false; Advance(); return true; }
            if (!_isVideo)
            {
                if (_playlist != null && !Frozen && now >= _imageUntil) { Advance(); return true; }
                return false;
            }
            if (_engine == null) return false;
            Resume();
            StepManual(now);
            if (!_engine.OnVideoStreamTick(out long pts)) return false;
            // ungültige oder schon gezeigte Bilder überspringen (kommen beim Spulen im Pausenzustand vor)
            if (pts < 0 || (_hasFrame && pts == _lastPts)) return false;
            _lastPts = pts;
            if (_pauseOnNextFrame)
            {
                // Spulen: kurz angespielt, damit die Engine das Bild an der neuen Stelle liefert – jetzt wieder anhalten
                _pauseOnNextFrame = false;
                try { _engine.Pause(); } catch { }            }
            _awaitFrameUntil = DateTime.MinValue;   // Bild nach dem Spulen ist da

            double t = pts / 1e7;
            try { _r._positions[Item.Id] = (t, _engine.Duration); } catch { }
            if (_resumeAt < 0 && CurrentFile != null) _r._running[Item.Id] = (CurrentFile, t);
            // Marker A–B: außerhalb des Abschnitts zurück an A (nicht angehalten, nicht schrittweise – das regelt StepManual)
            if (LoopRange(out double la, out double lb) && Mode != FrameMode.Paused && !Stepping && !_pauseOnNextFrame
                && now >= _loopSeekUntil && (t >= lb || t < la - 0.25))
            {
                try { _engine.CurrentTime = la; _ended = false; } catch { }
                _loopSeekUntil = now.AddSeconds(0.4);   // alte Bilder nach dem Sprung nicht erneut auswerten
            }

            if (!EnsureTexture()) return false;
            _engine.TransferVideoFrame(_texture!, null, new RawRect(0, 0, _texSize.Width, _texSize.Height), null);
            if (!_hasFrame) { _hasFrame = true; _failCount = 0; }
            return true;
        }

        private int _faults;

        public void Fault(Exception ex)
        {
            if (++_faults <= 3) Log.Write($"Pinwand-Element {CurrentFile}: {ex.Message}");
            _error = true;   // beim nächsten Durchlauf: Ordner → nächste Datei, sonst nichts mehr tun
            if (_playlist == null) { StopVideo(); _isVideo = false; }
        }

        // ---- Steuerung einzelner Rahmen auf dem Desktop: anhalten, spulen, Schleife vor/zurück ----

        public FrameMode Mode { get; private set; } = FrameMode.Normal;
        public double Speed { get; private set; } = 1;
        /// <summary>Nicht "Normal": Ordner lädt nichts nach, bis wieder normal abgespielt wird.</summary>
        public bool Frozen => Mode != FrameMode.Normal;

        private DateTime _awaitFrameUntil = DateTime.MinValue;
        private bool _pauseOnNextFrame;
        private double _scrubTarget;
        private long _lastPts = -1;
        // Schrittweise Wiedergabe: aktuelle Position und Zeitpunkte
        private double _revPos;
        private DateTime _revLast, _revNext;
        private DateTime _loopSeekUntil = DateTime.MinValue;

        /// <summary>Abschnitt A–B, nur bei einzeln gewählten Videos (nicht bei Ordnern).</summary>
        private bool LoopRange(out double a, out double b)
        {
            a = b = 0;
            return _playlist == null && _isVideo && Item.TryLoopRange(out a, out b);
        }
        public bool LoopActive => LoopRange(out _, out _);
        /// <summary>Einzeln gewähltes Video (kein Ordner, kein Bild): nur dafür gibt es Marker.</summary>
        public bool IsSingleVideo => _playlist == null && _isVideo;

        public void ShowAt(double seconds)
        {
            if (_engine == null || !_isVideo || Mode != FrameMode.Paused) return;
            try { SeekAndShow(seconds); } catch (Exception ex) { Log.Write("Marker anzeigen: " + ex.Message); }
        }

        /// <summary>Läuft die Engine in diesem Modus durchgehend (statt angehalten zu sein)?</summary>
        private bool RunsContinuously => Mode == FrameMode.Normal || (Mode == FrameMode.Forward && !Stepping);

        public void SetControl(FrameControl c)
        {
            var old = Mode;
            Mode = c.Mode;
            Speed = c.Speed <= 0 ? 1 : c.Speed;
            _pauseOnNextFrame = false;
            _awaitFrameUntil = DateTime.MinValue;

            if (!_isVideo)
            {
                // Bilder im Ordner: beim Fortsetzen wieder volle Anzeigedauer
                if (Mode == FrameMode.Normal && old != FrameMode.Normal && _playlist != null)
                    _imageUntil = DateTime.UtcNow.AddSeconds(Math.Max(1, Item.ImageSeconds));
                return;
            }
            if (Mode == FrameMode.Normal && _ended && _playlist != null) { _ended = false; Advance(); return; }
            ApplyModeToEngine();
        }

        /// <summary>Überträgt Modus und Tempo auf die Media Engine (auch nach dem Laden einer neuen Datei).</summary>
        private void ApplyModeToEngine()
        {
            if (_engine == null || !_isVideo) return;
            try
            {
                bool canPlay = !_r._paused;
                // Sehr langsames Tempo, das die Engine nicht kann: schrittweise statt auf 1× zurückzufallen
                _slowStep = Mode == FrameMode.Forward && Speed < 1 && !RateSupported(Speed);
                if (_slowStep) Log.Write($"Tempo {Speed} nicht unterstützt, spiele schrittweise");
                switch (Mode)
                {
                    case FrameMode.Normal:
                        _engine.Loop = _playlist == null;
                        if (Math.Abs(_engine.PlaybackRate - 1) > 0.001) SetRate(1);
                        if (canPlay && !_ended) _engine.Play();
                        break;
                    case FrameMode.Paused:
                        _engine.Pause();
                        break;
                    case FrameMode.Forward when !Stepping:
                        _engine.Loop = true;
                        SetRate(Speed);
                        if (_ended) { _engine.CurrentTime = 0; _ended = false; }
                        if (canPlay) _engine.Play();
                        break;
                    case FrameMode.Forward:
                    case FrameMode.Backward:
                        // Rückwärts und sehr schnell vorwärts: Die Engine meldet dafür zwar Unterstützung, zeigt
                        // bei H.264/HEVC aber nur Schlüsselbilder (oft eines pro Sekunde). Deshalb schrittweise Sprünge.
                        _engine.Loop = true;
                        if (Math.Abs(_engine.PlaybackRate - 1) > 0.001) SetRate(1);
                        _engine.Pause();
                        _revPos = _engine.CurrentTime;
                        _revLast = DateTime.UtcNow;
                        _revNext = DateTime.MinValue;
                        break;
                }
                ApplyAudio();
            }
            catch (Exception ex) { Log.Write("Wiedergabemodus: " + ex.Message); }
        }

        private bool _slowStep;

        private bool RateSupported(double rate)
        {
            try
            {
                using var ex = _engine!.QueryInterface<IMFMediaEngineEx>();
                return ex.IsPlaybackRateSupported(rate);
            }
            catch { return false; }
        }

        private bool TrySetRate(double rate)
        {
            try
            {
                using var ex = _engine!.QueryInterface<IMFMediaEngineEx>();
                if (!ex.IsPlaybackRateSupported(rate)) return false;
                _engine.DefaultPlaybackRate = rate;
                _engine.PlaybackRate = rate;
                return true;
            }
            catch { return false; }
        }

        /// <summary>Tempo vorwärts setzen; nicht unterstützte Werte auf das nächstmögliche begrenzen.</summary>
        private void SetRate(double rate)
        {
            if (TrySetRate(rate)) return;
            foreach (var r in new[] { 2.0, 1.5, 1.0 })
                if (r < rate && TrySetRate(r)) { Log.Write($"Tempo {rate} nicht unterstützt, verwende {r}"); return; }
            TrySetRate(1);
        }

        /// <summary>Im angehaltenen Video um <paramref name="seconds"/> vor/zurück springen.</summary>
        public void Scrub(double seconds)
        {
            if (_engine == null || !_isVideo || Mode != FrameMode.Paused) return;
            try
            {
                // Ausgangspunkt: Ziel des letzten Spulens (falls das Bild noch nicht da ist), sonst aktuelle Zeit
                double from = _pauseOnNextFrame ? _scrubTarget : _engine.CurrentTime;
                SeekAndShow(from + seconds);
            }
            catch (Exception ex) { Log.Write("Spulen: " + ex.Message); }
        }

        /// <summary>
        /// Springt an eine Stelle und zeigt das Bild dort. Im Pausenzustand liefert die Engine nach größeren
        /// Sprüngen (v. a. zurück) oft kein Bild; deshalb kurz anspielen und beim ersten neuen Bild anhalten (Tick).
        /// </summary>
        private void SeekAndShow(double t)
        {
            double dur = _engine!.Duration;
            if (double.IsFinite(dur) && dur > 0) t = Math.Clamp(t, 0, Math.Max(0, dur - 0.1));
            else t = Math.Max(0, t);
            _scrubTarget = t;
            _engine.CurrentTime = t;
            _ended = false;
            _pauseOnNextFrame = true;
            _engine.Play();
            _awaitFrameUntil = DateTime.UtcNow.AddSeconds(2);
        }

        /// <summary>Schrittweise Wiedergabe (rückwärts, schneller als 2× oder nicht unterstütztes Zeitlupentempo vorwärts) mit Schleife.</summary>
        private bool Stepping => Mode == FrameMode.Backward || (Mode == FrameMode.Forward && (Speed > 2 || _slowStep));

        private void StepManual(DateTime now)
        {
            if (!Stepping || _engine == null || _r._paused) return;
            double dt = Math.Min(0.5, (now - _revLast).TotalSeconds);
            _revLast = now;
            double dur = _engine.Duration;
            _revPos += (Mode == FrameMode.Forward ? 1 : -1) * Speed * dt;
            if (LoopRange(out double la, out double lb))
            {
                // nur zwischen den Markern: rückwärts von A nach B springen, vorwärts von B nach A
                double span = lb - la;
                if (_revPos < la || _revPos > lb) _revPos = la + (((_revPos - la) % span) + span) % span;
            }
            else if (double.IsFinite(dur) && dur > 0.2)
            {
                double len = dur - 0.1;
                while (_revPos < 0) _revPos += len;     // rückwärts: vom Anfang ans Ende
                while (_revPos > len) _revPos -= len;   // vorwärts: vom Ende an den Anfang
            }
            else _revPos = Math.Max(0, _revPos);

            // nächsten Sprung erst, wenn das vorige Bild da ist (oder die Wartezeit abgelaufen ist)
            if (now < _revNext || (_pauseOnNextFrame && now < _awaitFrameUntil)) return;
            SeekAndShow(_revPos);
            // Bildabstand: höchstens ~15 Sprünge/s; bei langsamem Tempo seltener, damit jeder Sprung ein neues Bild zeigt
            _revNext = now.AddSeconds(Math.Max(1 / 15.0, (1 / 30.0) / Speed));
        }
        public long? NextDue(DateTime now, long frameTicks)
        {
            if (_isVideo && Stepping) return frameTicks;
            if (Mode == FrameMode.Paused)
                return _isVideo && _awaitFrameUntil > now ? frameTicks : null;   // angehalten: nur nach dem Spulen
            if (_isVideo && _engine != null && !_ended) return frameTicks;
            if (!_isVideo && _playlist != null && !Frozen && _imageUntil != DateTime.MaxValue)
                return Math.Max(TimeSpan.TicksPerMillisecond, (_imageUntil - now).Ticks);
            return null;
        }

        /// <summary>Textur in Video-Seitenverhältnis, so groß wie auf dem Bildschirm nötig (max. Originalgröße).</summary>
        private bool EnsureTexture()
        {
            int vw, vh;
            try
            {
                if (!_engine!.HasVideo()) return false;
                _engine.GetNativeVideoSize(out vw, out vh);
            }
            catch { return false; }   // z. B. direkt nach dem Dateiwechsel noch keine Größe bekannt
            if (vw <= 0 || vh <= 0) return false;
            var t = TargetSize();
            double va = (double)vw / vh;
            // Fläche, die das Video im Element einnimmt (Füllen: deckend, Einpassen: innerhalb)
            double w = Item.Fit == PinFit.Fill ? Math.Max(t.Width, t.Height * va) : Math.Min(t.Width, t.Height * va);
            double scale = Math.Min(1.0, w / vw);
            var size = new Size(Math.Max(2, (int)(vw * scale)) & ~1, Math.Max(2, (int)(vh * scale)) & ~1);
            if (_texture != null && size == _texSize) return true;

            _videoBitmap?.Dispose(); _texture?.Dispose();
            _texture = _r._device!.CreateTexture2D(new Texture2DDescription
            {
                Width = (uint)size.Width,
                Height = (uint)size.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
            });
            using var surface = _texture.QueryInterface<IDXGISurface>();
            _videoBitmap = _r._dc!.CreateBitmapFromDxgiSurface(surface, new BitmapProperties1(
                new PixelFormat(Format.B8G8R8A8_UNorm, AlphaMode.Ignore), 96, 96, BitmapOptions.None));
            _texSize = size;
            return true;
        }

        private void StopVideo()
        {
            if (_engine == null) return;
            try { _engine.Pause(); } catch { }
            _hasFrame = false;
        }

        private void Clear()
        {
            StopVideo();
            _image?.Dispose(); _image = null;
            _isVideo = false;
            _imageUntil = DateTime.MaxValue;
        }

        public void Dispose()
        {
            _r._positions.TryRemove(Item.Id, out _);
            _image?.Dispose();
            _videoBitmap?.Dispose();
            _texture?.Dispose();
            if (_engine != null)
            {
                try { _engine.Shutdown(); } catch { }
                _engine.Dispose();
                _engine = null;
            }
        }
    }

    // ------------------------------------------------------------ Fenster hinter den Symbolen

    private sealed class HostWindow : NativeWindow
    {
        private Action? _onPaint;

        public bool Create(Rectangle bounds, Action onPaint)
        {
            _onPaint = onPaint;
            var host = DesktopHost.Find();
            if (host.Parent == IntPtr.Zero) return false;
            var pt = new POINT { X = bounds.X, Y = bounds.Y };
            MapWindowPoints(IntPtr.Zero, host.Parent, ref pt, 1);
            CreateHandle(new CreateParams
            {
                Caption = "WALLPAPERmanager",
                Parent = host.Parent,
                Style = WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
                ExStyle = host.Layered ? WS_EX_LAYERED : 0,
                X = pt.X, Y = pt.Y, Width = bounds.Width, Height = bounds.Height,
            });
            if (Handle == IntPtr.Zero) return false;
            if (host.Layered) SetLayeredWindowAttributes(Handle, 0, 255, LWA_ALPHA);
            SetWindowPos(Handle, host.InsertAfter, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND) { m.Result = (IntPtr)1; return; }
            if (m.Msg == WM_PAINT)
            {
                IntPtr ps = Marshal.AllocHGlobal(128);
                try { BeginPaint(Handle, ps); EndPaint(Handle, ps); }
                finally { Marshal.FreeHGlobal(ps); }
                _onPaint?.Invoke();
                return;
            }
            base.WndProc(ref m);
        }

        public void Destroy()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }
}
