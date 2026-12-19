using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Timer = System.Windows.Forms.Timer;

namespace WALLPAPERmanager;

/// <summary>
/// Kleine Weihnachtsmänner, die zufällig über den Desktop wandern, und ein Schlitten, der ab und zu vorbeifliegt.
/// Läuft im UI-Thread, unabhängig vom gewählten Hintergrund. Steht still, solange der Desktop nicht zu sehen ist.
/// </summary>
internal sealed class SantaManager : IDisposable
{
    private readonly List<Figure> _figures = new();
    private readonly Timer _timer = new() { Interval = 30 };   // rund 32 Bilder/s; ab 32 ms rundet Windows auf 47 ms auf
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private bool _paused;
    private string _key = "";   // wofür die Figuren gerade angelegt sind

    public SantaManager() { _timer.Tick += (_, _) => Tick(); }

    public bool Active => _figures.Count > 0;

    /// <summary>Figuren passend zu den Einstellungen und Bildschirmen anlegen; ohne Änderung passiert nichts.</summary>
    public void Apply(Settings s)
    {
        if (!s.SantaEnabled) { Clear(); return; }
        var owner = DesktopOwner();
        if (owner == IntPtr.Zero) { Clear(); Log.Write("Weihnachtsmänner: Desktop nicht gefunden"); return; }
        var areas = (s.AllMonitors ? Screen.AllScreens : new[] { Screen.PrimaryScreen! }).Select(x => x.WorkingArea).ToArray();
        string key = $"{owner}|{s.SantaCount}|{s.SantaSleigh}|{s.SantaSize}|{s.SantaFigures}|{string.Join(";", areas)}";
        if (key == _key && _figures.All(f => f.Alive)) return;
        Clear();
        _key = key;
        int count = Math.Clamp(s.SantaCount, 1, Settings.MaxSantas);
        for (int i = 0; i < count; i++)
        {
            // gemischt: abwechselnd; von jeder Art abwechselnd mit und ohne Geschenk
            bool woman = s.SantaFigures == SantaFigures.Women || s.SantaFigures == SantaFigures.Mixed && i % 2 == 1;
            bool gift = (s.SantaFigures == SantaFigures.Mixed ? i / 2 : i) % 2 == 1;
            Add(new Walker(areas, s.SantaSize, woman, gift, delay: 0.5f + i * 3f));
        }
        if (s.SantaSleigh) Add(new Sleigh(areas, s.SantaSize, delay: 4));
        UpdateTimer();

        void Add(Figure f)
        {
            if (f.Create(owner)) _figures.Add(f);
            else { Log.Write("Weihnachtsmann-Fenster konnte nicht angelegt werden"); f.Dispose(); }
        }
    }

    public void SetPaused(bool paused)
    {
        if (_paused == paused) return;
        _paused = paused;
        UpdateTimer();
    }

    /// <summary>Regelmäßig aufrufen: hinter allen normalen Fenstern bleiben.</summary>
    public void KeepBelow()
    {
        foreach (var f in _figures) f.KeepBelow();
    }

    private void UpdateTimer()
    {
        bool run = Active && !_paused;
        if (run == _timer.Enabled) return;
        _last = _clock.Elapsed.TotalSeconds;
        _timer.Enabled = run;
    }

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Min(0.1, now - _last);   // nach Aussetzern nicht springen
        _last = now;
        try { foreach (var f in _figures) f.Step(dt); }
        catch (Exception ex) { Log.Write("Weihnachtsmänner angehalten: " + ex); Clear(); }
    }

    private void Clear()
    {
        _timer.Stop();
        foreach (var f in _figures) f.Dispose();
        _figures.Clear();
        _key = "";
    }

    public void Dispose()
    {
        Clear();
        _timer.Dispose();
    }

    /// <summary>
    /// Oberstes Fenster des Desktops als Besitzer: die Figuren liegen dadurch immer über Hintergrund und Symbolen und
    /// bleiben auch bei "Desktop anzeigen" (Win + D) sichtbar.
    /// </summary>
    private static IntPtr DesktopOwner()
    {
        IntPtr progman = Native.FindWindow("Progman", null), host = IntPtr.Zero;
        if (progman != IntPtr.Zero && Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return progman;
        Native.EnumWindows((top, _) =>
        {
            if (Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) == IntPtr.Zero) return true;
            host = top;
            return false;
        }, IntPtr.Zero);
        return host != IntPtr.Zero ? host : progman;
    }

    // ------------------------------------------------------------ Figur = Fenster mit weicher Transparenz

    private abstract class Figure : NativeWindow, IDisposable
    {
        protected static readonly Random Rnd = Random.Shared;
        protected readonly Rectangle[] Areas;
        protected Rectangle Area;      // Bildschirm, auf dem die Figur gerade unterwegs ist
        protected float K = 1;         // Größe × DPI
        protected float Time = Random.Shared.NextSingle() * 20;
        private readonly float _size;
        private readonly SizeF _units;
        private Size _px;
        private IntPtr _dc, _dib, _oldDib;
        private Bitmap? _bmp;
        private Graphics? _g;
        private bool _shown;

        protected Figure(Rectangle[] areas, int size, SizeF units)
        {
            Areas = areas;
            _size = size switch { 0 => 0.65f, 2 => 1.4f, _ => 1f };
            _units = units;
            Area = areas[0];
        }

        public bool Alive => Handle != IntPtr.Zero && Native.IsWindow(Handle);

        public bool Create(IntPtr owner)
        {
            CreateHandle(new CreateParams
            {
                Caption = "WALLPAPERmanager Weihnachtsmann",
                Parent = owner,   // bei WS_POPUP: Besitzer
                Style = unchecked((int)0x80000000) /*WS_POPUP*/,
                // durchklickbar, ohne Taskleisten-Eintrag, nie aktiv
                ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
                Width = 1, Height = 1,
            });
            return Handle != IntPtr.Zero;
        }

        public abstract void Step(float dt);

        /// <summary>Zufälligen Bildschirm wählen und die Größe an dessen Skalierung anpassen.</summary>
        protected void PickArea()
        {
            Area = Areas[Rnd.Next(Areas.Length)];
            float dpi = 96;
            try
            {
                var mon = Native.MonitorFromPoint(new Native.POINT { X = Area.X + Area.Width / 2, Y = Area.Y + Area.Height / 2 }, Native.MONITOR_DEFAULTTONEAREST);
                if (GetDpiForMonitor(mon, 0, out uint dx, out _) == 0) dpi = dx;
            }
            catch (DllNotFoundException) { }
            K = _size * dpi / 96f;
            var px = new Size((int)MathF.Ceiling(_units.Width * K) + 2, (int)MathF.Ceiling(_units.Height * K) + 2);
            if (px != _px) CreateSurface(px);
        }

        private void CreateSurface(Size px)
        {
            FreeSurface();
            var bi = new BITMAPINFOHEADER { Size = 40, Width = px.Width, Height = -px.Height, Planes = 1, BitCount = 32 };
            _dib = CreateDIBSection(IntPtr.Zero, ref bi, 0, out var bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero) throw new InvalidOperationException("Zeichenfläche nicht verfügbar");
            _dc = CreateCompatibleDC(IntPtr.Zero);
            _oldDib = SelectObject(_dc, _dib);
            _bmp = new Bitmap(px.Width, px.Height, px.Width * 4, PixelFormat.Format32bppPArgb, bits);
            _g = Graphics.FromImage(_bmp);
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            _g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _px = px;
        }

        private void FreeSurface()
        {
            _g?.Dispose(); _g = null;
            _bmp?.Dispose(); _bmp = null;
            if (_dc != IntPtr.Zero) { SelectObject(_dc, _oldDib); DeleteDC(_dc); _dc = IntPtr.Zero; }
            if (_dib != IntPtr.Zero) { DeleteObject(_dib); _dib = IntPtr.Zero; }
            _px = default;
        }

        protected void Hide()
        {
            if (!_shown) return;
            _shown = false;
            ShowWindow(Handle, 0);
        }

        /// <summary>
        /// Figur mit der linken oberen Ecke an x/y zeigen. <paramref name="facing"/> 1 = rechts, -1 = links, dazwischen beim
        /// Umdrehen schmal. Am Bildschirmrand wird ausgeblendet, damit sie nicht auf dem Nachbarbildschirm abreißt.
        /// </summary>
        protected void Present(float x, float y, float facing, float angle, Action<Graphics> draw)
        {
            if (_g == null || !Alive) return;
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            float w = _units.Width * K;
            float outside = MathF.Max(0, MathF.Max(Area.Left - x, x + w - Area.Right)) / w;
            byte alpha = (byte)(255 * Math.Clamp(1.15f - outside * 1.15f, 0, 1));
            _g.ResetTransform();
            _g.Clear(Color.Transparent);
            _g.TranslateTransform(x - ix + w / 2, y - iy + _units.Height * K / 2);   // Bruchteile mitzeichnen: ruhiger Lauf
            if (MathF.Abs(facing) < 0.12f) facing = facing < 0 ? -0.12f : 0.12f;
            _g.ScaleTransform(K * facing, K);
            _g.RotateTransform(angle);
            _g.TranslateTransform(-_units.Width / 2, -_units.Height / 2);
            draw(_g);
            _g.Flush(FlushIntention.Sync);

            var pos = new Native.POINT { X = ix, Y = iy };
            var size = new Native.POINT { X = _px.Width, Y = _px.Height };
            var src = new Native.POINT();
            uint blend = (uint)alpha << 16 | 1u << 24;   // BLENDFUNCTION: SrcOver, Deckkraft, AC_SRC_ALPHA
            UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, _dc, ref src, 0, ref blend, 2 /*ULW_ALPHA*/);
            if (_shown) return;
            _shown = true;
            Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, Below | Native.SWP_SHOWWINDOW);
        }

        private static readonly IntPtr HWND_BOTTOM = 1;
        private const uint Below = Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x0200 /*SWP_NOOWNERZORDER*/;

        public void KeepBelow()
        {
            if (_shown && Alive) Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, Below);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero) DestroyHandle();
            FreeSurface();
        }
    }

    // ------------------------------------------------------------ zu Fuß

    /// <summary>Kommt vom Rand, wandert zu zufälligen Punkten, bleibt stehen, winkt und geht nach einer Weile wieder.</summary>
    private sealed class Walker : Figure
    {
        private enum Mode { Away, Walk, Rest }
        private Mode _mode = Mode.Away;
        private readonly bool _woman, _gift;
        private float _wait, _rest, _restLen;
        private bool _waves, _leaving;
        private int _stops;
        private PointF _pos, _target;   // Füße
        private float _facing = 1, _phase, _walk, _wave, _speed = 45;

        public Walker(Rectangle[] areas, int size, bool woman, bool gift, float delay) : base(areas, size, SantaArt.WalkerSize)
        {
            _woman = woman;
            _gift = gift;
            _wait = delay;
        }

        private float HalfW => SantaArt.WalkerSize.Width * K / 2;

        private float RandomY(float near = float.NaN)
        {
            float top = Math.Min(Area.Bottom - 10, Area.Top + SantaArt.WalkerSize.Height * K + 10), bottom = Area.Bottom - 8 * K;
            if (float.IsNaN(near)) return top + Rnd.NextSingle() * (bottom - top);
            return Math.Clamp(near + (Rnd.NextSingle() - 0.5f) * Area.Height * 0.35f, top, bottom);
        }

        private void NextTarget()
        {
            // nicht zu nah: mindestens ein Fünftel der Bildschirmbreite laufen
            float x = _pos.X;
            for (int i = 0; i < 12 && MathF.Abs(x - _pos.X) < Area.Width * 0.2f; i++)
                x = Area.Left + HalfW + Rnd.NextSingle() * Math.Max(1, Area.Width - 2 * HalfW);
            _target = new PointF(x, RandomY(_pos.Y));
        }

        public override void Step(float dt)
        {
            Time += dt;
            switch (_mode)
            {
                case Mode.Away:
                    if ((_wait -= dt) > 0) return;
                    PickArea();
                    bool left = Rnd.Next(2) == 0;
                    _pos = new PointF(left ? Area.Left - HalfW : Area.Right + HalfW, RandomY());
                    _facing = left ? 1 : -1;
                    _speed = 38 + Rnd.NextSingle() * 22;
                    _stops = Rnd.Next(3, 8);
                    _leaving = false;
                    NextTarget();
                    _mode = Mode.Walk;
                    break;

                case Mode.Walk:
                    float dx = _target.X - _pos.X, dy = _target.Y - _pos.Y, dist = MathF.Sqrt(dx * dx + dy * dy);
                    float step = _speed * K * dt;
                    if (dist <= step)
                    {
                        _pos = _target;
                        if (_leaving) { Hide(); _mode = Mode.Away; _wait = 3 + Rnd.NextSingle() * 12; return; }
                        _mode = Mode.Rest;
                        _rest = 0;
                        _restLen = 1.5f + Rnd.NextSingle() * 3.5f;
                        _waves = Rnd.Next(3) > 0;
                        break;
                    }
                    _pos.X += dx / dist * step;
                    _pos.Y += dy / dist * step;
                    _facing = Toward(_facing, dx >= 0 ? 1 : -1, dt * 6);
                    _phase = (_phase + dt * _speed * 0.14f) % MathF.Tau;
                    break;

                case Mode.Rest:
                    if ((_rest += dt) < _restLen) break;
                    _mode = Mode.Walk;
                    if (--_stops > 0) NextTarget();
                    else
                    {
                        _leaving = true;
                        bool toLeft = _pos.X - Area.Left < Area.Width / 2f;
                        _target = new PointF(toLeft ? Area.Left - HalfW : Area.Right + HalfW, RandomY(_pos.Y));
                    }
                    break;
            }
            _walk = Toward(_walk, _mode == Mode.Walk ? 1 : 0, dt * 5);
            bool waving = _mode == Mode.Rest && _waves && _rest > 0.3f && _rest < _restLen - 0.4f;
            _wave = Toward(_wave, waving ? 1 : 0, dt * 4);

            var pose = new SantaArt.Pose { Phase = _phase, Walk = _walk, Wave = _wave, Time = Time, Gift = _gift };
            // Zeichenfläche wird um die Mitte gespiegelt; die Füße stehen genau dort
            Present(_pos.X - HalfW, _pos.Y - SantaArt.WalkerFeet.Y * K, _facing, 0, g => { if (_woman) SantaArt.DrawWoman(g, pose); else SantaArt.DrawWalker(g, pose); });
        }
    }

    // ------------------------------------------------------------ Schlitten

    /// <summary>Fliegt in einer weichen Welle durch die oberen zwei Drittel und macht dann eine Pause.</summary>
    private sealed class Sleigh : Figure
    {
        private bool _flying, _waves;
        private float _wait, _x, _y0, _amp, _freq, _t, _dir = 1, _speed, _phase, _wave;

        public Sleigh(Rectangle[] areas, int size, float delay) : base(areas, size, SantaArt.SleighSize) { _wait = delay; }

        public override void Step(float dt)
        {
            Time += dt;
            if (!_flying)
            {
                if ((_wait -= dt) > 0) return;
                PickArea();
                _flying = true;
                _dir = Rnd.Next(2) == 0 ? 1 : -1;
                _speed = (110 + Rnd.NextSingle() * 60) * K;
                float h0 = SantaArt.SleighSize.Height * K;
                _amp = (15 + Rnd.NextSingle() * 30) * K;
                _freq = 0.5f + Rnd.NextSingle() * 0.4f;
                _y0 = Area.Top + _amp + Rnd.NextSingle() * Math.Max(1, Area.Height * 0.66f - h0 - _amp);
                _x = _dir > 0 ? Area.Left - SantaArt.SleighSize.Width * K : Area.Right;
                _t = Rnd.NextSingle() * 6;
                _waves = Rnd.Next(3) > 0;
            }
            _t += dt;
            _x += _dir * _speed * dt;
            _phase = (_phase + dt * 8.5f) % MathF.Tau;
            float w = SantaArt.SleighSize.Width * K;
            if (_dir > 0 ? _x > Area.Right : _x < Area.Left - w)
            {
                Hide();
                _flying = false;
                _wait = 10 + Rnd.NextSingle() * 30;
                return;
            }
            float mid = (_x + w / 2 - Area.Left) / Area.Width;
            _wave = Toward(_wave, _waves && mid is > 0.35f and < 0.65f ? 1 : 0, dt * 3);
            float y = _y0 + MathF.Sin(_t * _freq * 2) * _amp;
            // Neigung folgt der Flugbahn (Steigung in Blickrichtung)
            float slope = MathF.Cos(_t * _freq * 2) * _amp * _freq * 2 / _speed;
            float angle = Math.Clamp(MathF.Atan(slope) * 180 / MathF.PI * 0.6f, -7, 7);
            var pose = new SantaArt.Pose { Phase = _phase, Walk = 1, Wave = _wave, Time = Time };
            Present(_x, y, _dir, angle, g => SantaArt.DrawSleigh(g, pose));
        }
    }

    private static float Toward(float v, float target, float step) =>
        MathF.Abs(target - v) <= step ? target : v + MathF.Sign(target - v) * step;

    // ------------------------------------------------------------ Win32

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dcDst, ref Native.POINT pos, ref Native.POINT size,
        IntPtr dcSrc, ref Native.POINT src, uint key, ref uint blend, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
}
