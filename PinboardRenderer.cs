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
    private ID2D1SolidColorBrush? _brush, _shadow, _placeholder;
    private ID2D1Bitmap1? _background;
    private string? _backgroundPath;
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

    public void Update(PinboardLayout layout)
    {
        var copy = layout.Clone();
        Post(() => { _layout = copy; SyncSlots(); _dirty = true; });
    }

    public void SetUserPaused(bool paused) => Post(() => { _userPaused = paused; ApplyPause(); });
    public void SetAutoPaused(bool paused) => Post(() => { if (_autoPaused != paused) { _autoPaused = paused; ApplyPause(); } });
    public void ApplySettings(Settings s)
    {
        bool mute = s.Mute; double vol = s.Volume;
        Post(() => { _mute = mute; _volume = vol; foreach (var sl in _slots.Values) sl.ApplyAudio(); });
    }
    public void Next() => Post(() => { foreach (var sl in _slots.Values) if (!sl.Frozen) sl.Advance(); _dirty = true; });

    // ---- Steuerung einzelner Rahmen per Maus (Aufruf vom UI-Thread) ----

    private readonly HashSet<Guid> _frozen = new();   // nur Render-Thread

    /// <summary>Rahmen anhalten bzw. fortsetzen.</summary>
    public void SetFrozen(Guid id, bool frozen) => Post(() =>
    {
        if (frozen) _frozen.Add(id); else _frozen.Remove(id);
        if (_slots.TryGetValue(id, out var s)) s.SetFrozen(frozen);
        _dirty = true;
    });

    /// <summary>Angehaltenen Rahmen vor-/zurückspulen.</summary>
    public void Scrub(Guid id, double seconds) => Post(() =>
    {
        if (_slots.TryGetValue(id, out var s)) s.Scrub(seconds);
    });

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

        _dxgiManager = MediaFactory.MFCreateDXGIDeviceManager();
        _dxgiManager.ResetDevice(_device).CheckError();
        _engineFactory = new IMFMediaEngineClassFactory();
        _wic = new IWICImagingFactory();
    }

    private void Cleanup()
    {
        foreach (var s in _slots.Values) s.Dispose();
        _slots.Clear();
        _background?.Dispose();
        _brush?.Dispose(); _shadow?.Dispose(); _placeholder?.Dispose();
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
        }
        foreach (var item in _layout.Items)
        {
            if (_slots.TryGetValue(item.Id, out var slot) && slot.Item.SameContent(item))
                slot.Item = item;
            else
            {
                if (slot != null) { slot.Dispose(); _slots.Remove(item.Id); }
                _slots[item.Id] = new Slot(this, item);
                if (_frozen.Contains(item.Id)) _slots[item.Id].SetFrozen(true);
            }
            _slots[item.Id].Layout();
        }
        PruneSharedPlaylists();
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
        dc.BeginDraw();
        dc.Transform = Matrix3x2.Identity;
        dc.Clear(ToColor(_layout.BackgroundColor));
        if (_background != null)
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

    private void DrawItem(ID2D1DeviceContext dc, PinItem item, Slot slot)
    {
        var g = Geometry(item);
        var itemTransform = Matrix3x2.CreateRotation((float)(item.Rotation * Math.PI / 180), new Vector2(g.Cx, g.Cy));
        dc.Transform = itemTransform;

        var style = item.FrameStyle;
        var outer = new System.Drawing.RectangleF(g.Cx - g.W / 2, g.Cy - g.H / 2, g.W, g.H);
        float radius = PinFrame.Radius(style, g.W, g.H);
        var brush = _brush!;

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

        if (style != PinFrameStyle.None)
        {
            brush.Color = ToColor(item.FrameColor);
            if (radius > 0) dc.FillRoundedRectangle(new RoundedRectangle(outer, radius, radius), brush);
            else dc.FillRectangle(new Rect(outer.X, outer.Y, outer.Width, outer.Height), brush);
        }

        // Inhalt (bei abgerundetem Rahmen mit abgerundeten Ecken beschnitten)
        var content = g.Content;
        float inner = PinFrame.InnerRadius(style, g.W, g.H);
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
                dc.DrawBitmap(bmp, content, 1f, Vortice.Direct2D1.BitmapInterpolationMode.Linear,
                    CoverSource(ps.Width, ps.Height, content.Width, content.Height));
            else
                dc.DrawBitmap(bmp, FitRect(ps.Width, ps.Height, content), 1f,
                    Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }

        if (mask != null)
        {
            dc.PopLayer();
            mask.Dispose();
        }

        // Angehalten: kleines Pause-Symbol oben rechts im Inhalt
        if (slot.Frozen)
        {
            float r = Math.Clamp(Math.Min(content.Width, content.Height) * 0.07f, 10, 34);
            float x = content.Right - r * 1.5f, y = content.Top + r * 1.5f;
            brush.Color = new Color4(0, 0, 0, 0.55f);
            dc.FillEllipse(new Ellipse(new Vector2(x, y), r, r), brush);
            brush.Color = new Color4(1, 1, 1, 0.95f);
            float bw = r * 0.26f, bh = r * 0.9f, gap = r * 0.18f;
            dc.FillRectangle(new Rect(x - gap - bw, y - bh / 2, bw, bh), brush);
            dc.FillRectangle(new Rect(x + gap, y - bh / 2, bw, bh), brush);
        }

        // Verzierungen
        var accent = Color.FromArgb(item.AccentColor);
        if (style == PinFrameStyle.Tape)
        {
            brush.Color = new Color4(accent.R / 255f, accent.G / 255f, accent.B / 255f, 0.78f);
            foreach (var t in PinFrame.TapeStrips(g.W, g.H))
            {
                var c = new Vector2(g.Cx + t.Cx, g.Cy + t.Cy);
                dc.Transform = Matrix3x2.CreateRotation(t.Angle * MathF.PI / 180, c) * itemTransform;
                dc.FillRectangle(new Rect(c.X - t.W / 2, c.Y - t.H / 2, t.W, t.H), brush);
            }
            dc.Transform = itemTransform;
        }
        else if (style == PinFrameStyle.Pin)
        {
            var p = PinFrame.PinHead(g.W, g.H);
            float x = g.Cx + p.Cx, y = g.Cy + p.Cy, r = p.R;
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

    private readonly record struct ItemGeometry(float Cx, float Cy, float W, float H, Rect Content);

    private ItemGeometry Geometry(PinItem item)
    {
        float w = (float)(Math.Clamp(item.W, 0.01, 1) * _bounds.Width);
        float h = (float)(Math.Clamp(item.H, 0.01, 1) * _bounds.Height);
        float cx = (float)(item.X * _bounds.Width), cy = (float)(item.Y * _bounds.Height);
        var i = PinFrame.Insets(item.FrameStyle, w, h);
        var content = new Rect(cx - w / 2 + i.L, cy - h / 2 + i.T, Math.Max(1, w - i.L - i.R), Math.Max(1, h - i.T - i.B));
        return new ItemGeometry(cx, cy, w, h, content);
    }

    /// <summary>Quellausschnitt, damit ein Bild die Zielfläche ohne Balken füllt (zentriert zuschneiden).</summary>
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
            Advance();
        }

        /// <summary>Zielgröße des Inhalts in Pixeln (für Bild- und Texturgröße).</summary>
        private Size TargetSize()
        {
            var g = _r.Geometry(Item);
            return new Size(Math.Max(16, (int)g.Content.Width), Math.Max(16, (int)g.Content.Height));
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
            _ended = _error = false;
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
                _engine.Loop = _playlist == null;
                ApplyAudio();
                if (!_r._paused && !Frozen) _engine.Play();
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
        {
            if (e == MediaEngineEvent.Ended) { _ended = true; _r._wake.Set(); }
            else if (e == MediaEngineEvent.Error) { _error = true; _r._wake.Set(); }
            else if (e is MediaEngineEvent.FirstFrameReady or MediaEngineEvent.LoadedMetadata) _r._wake.Set();
        }

        public void ApplyAudio()
        {
            if (_engine == null) return;
            try
            {
                _engine.Muted = _r._mute || !Item.Sound;
                _engine.Volume = Math.Clamp(_r._volume, 0, 1);
            }
            catch { }
        }

        public void SetPaused(bool paused)
        {
            if (_engine == null || !_isVideo) return;
            if (Frozen && !paused) return;   // angehaltene Rahmen bleiben stehen
            try { if (paused) _engine.Pause(); else if (!_ended) _engine.Play(); } catch { }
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

        // ---- Anhalten und Spulen per Maus auf dem Desktop ----

        /// <summary>Angehalten: Video steht, Ordner lädt nichts nach, bis wieder fortgesetzt wird.</summary>
        public bool Frozen { get; private set; }
        private DateTime _awaitFrameUntil = DateTime.MinValue;
        private bool _pauseOnNextFrame;
        private double _scrubTarget;
        private long _lastPts = -1;

        public void SetFrozen(bool frozen)
        {
            if (Frozen == frozen) return;
            Frozen = frozen;
            if (frozen)
            {
                if (_engine != null && _isVideo) { try { _engine.Pause(); } catch { } }
            }
            else
            {
                _pauseOnNextFrame = false;
                // weiter: Bilder im Ordner bekommen wieder ihre volle Anzeigedauer
                if (!_isVideo && _playlist != null) _imageUntil = DateTime.UtcNow.AddSeconds(Math.Max(1, Item.ImageSeconds));
                if (_ended && _playlist != null) { _ended = false; Advance(); }
                else if (_engine != null && _isVideo && !_r._paused) { try { _engine.Play(); } catch { } }
            }
        }

        /// <summary>Im angehaltenen Video um <paramref name="seconds"/> vor/zurück springen.</summary>
        public void Scrub(double seconds)
        {
            if (_engine == null || !_isVideo || !Frozen) return;
            try
            {
                double dur = _engine.Duration;
                // Ausgangspunkt: Ziel des letzten Spulens (falls das Bild noch nicht da ist), sonst aktuelle Zeit
                double from = _pauseOnNextFrame ? _scrubTarget : _engine.CurrentTime;
                double t = from + seconds;
                if (double.IsFinite(dur) && dur > 0) t = Math.Clamp(t, 0, Math.Max(0, dur - 0.1));
                else t = Math.Max(0, t);
                _scrubTarget = t;
                _engine.CurrentTime = t;
                _ended = false;
                // Im Pausenzustand liefert die Engine nach größeren Sprüngen (v. a. zurück) oft kein Bild.
                // Deshalb kurz anspielen und beim ersten neuen Bild wieder anhalten (siehe Tick).
                _pauseOnNextFrame = true;
                _engine.Play();
                _awaitFrameUntil = DateTime.UtcNow.AddSeconds(2);
            }
            catch (Exception ex) { Log.Write("Spulen: " + ex.Message); }
        }

        public long? NextDue(DateTime now, long frameTicks)
        {
            if (Frozen)
                return _isVideo && _awaitFrameUntil > now ? frameTicks : null;   // angehalten: nur nach dem Spulen
            if (_isVideo && _engine != null && !_ended) return frameTicks;
            if (!_isVideo && _playlist != null && _imageUntil != DateTime.MaxValue)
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
