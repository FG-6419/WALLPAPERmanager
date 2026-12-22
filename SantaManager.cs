using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Timer = System.Windows.Forms.Timer;

namespace WALLPAPERmanager;

/// <summary>
/// Kleine Figuren, die zufällig über den Desktop wandern, und ein Schlitten, der ab und zu vorbeifliegt.
/// Läuft im UI-Thread, unabhängig vom gewählten Hintergrund. Steht still, solange der Desktop nicht zu sehen ist.
/// </summary>
internal sealed class SantaManager : IDisposable
{
    private readonly Dictionary<(int, Costume, int), SantaArt.Textures> _textures = new();
    private readonly List<Figure> _figures = new();
    private readonly Timer _timer = new() { Interval = 15 };
    private double _renderMs;
    private bool _reduceRedraws;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private bool _paused;
    private IntPtr _owner;
    private long _retryAfter;
    private string _key = "";   // wofür die Figuren gerade angelegt sind

    public SantaManager() { _timer.Tick += (_, _) => Tick(); }

    public bool Active => _figures.Count > 0;

    private static int Walkers(Settings s) => s.SantaEnabled && Wardrobe.Mask(s.SantaFigures) != 0
        ? Math.Clamp(s.SantaCount, 1, Settings.MaxSantas) : 0;

    private static int Expected(Settings s) => s.DesktopInactive ? 0 :
        Walkers(s) + (s.SantaEnabled && s.SantaSleigh ? 1 : 0) + (s.FlyingWitch ? 1 : 0) + (s.FlyingPirate ? 1 : 0) + (s.Specials ?? new()).Count();

    public void DesktopChanged()
    {
        Clear();
        _retryAfter = 0;
    }

    // Der Explorer kann beim Autostart erst nach der App bereit sein oder
    // seinen Desktop-Host austauschen, ohne dass der Bildschirm wechselt.
    public void EnsureReady(Settings s)
    {
        int expected = Expected(s);
        if (expected == 0)
        {
            if (Active) Clear();
            return;
        }
        if (Environment.TickCount64 < _retryAfter) return;
        if (_figures.Count == expected && _figures.All(f => f.Alive) &&
            Native.IsWindow(_owner) &&
            Native.FindWindowEx(_owner, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            return;
        Apply(s);
    }

    /// <summary>Figuren passend zu den Einstellungen und Bildschirmen anlegen; ohne Änderung passiert nichts.</summary>
    private Rectangle? previewArea;
    public void StartPreview(Settings s, Rectangle area)
    {
        previewArea = area;
        Apply(s);
    }

    public FigureGame? Game { get; set; }
    public void DrawPreview(Graphics output, float dt)
    {
        Game?.BeginFrame(dt);
        foreach (var f in _figures) f.Output = output;
        try { Advance(dt); }
        finally { foreach (var f in _figures) f.Output = null; }
    }

    public void Apply(Settings s)
    {
        int expected = Expected(s);
        if (expected == 0) { Clear(); return; }
        var owner = previewArea.HasValue ? new IntPtr(1) : DesktopOwner();
        if (owner == IntPtr.Zero) { Clear(); Log.Write("Figuren: Desktop nicht gefunden"); return; }
        var areas = previewArea is Rectangle bounds ? new[]{bounds} : (s.AllMonitors ? Screen.AllScreens : new[] { Screen.PrimaryScreen! }).Select(x => x.WorkingArea).ToArray();
        var costumes = s.Costumes ?? new();
        var options = s.Specials ?? new();
        string key = $"{options}|{System.Text.Json.JsonSerializer.Serialize(costumes)}|{owner}|{s.SantaEnabled}|{s.FlyingPirate}|{s.FlyingWitch}|{s.SantaCount}|{s.SantaSleigh}|{s.SantaSize}|{s.SantaFigures}|{s.SantaNames}|{string.Join(";", areas)}";
        if (key == _key && _figures.Count == expected && _figures.All(f => f.Alive)) return;
        Clear();
        _owner = owner;
        _key = key;
        int count = Walkers(s);
        var names = (s.SantaNames ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var playlist = new PlaylistState(options);
        // Nur identische Motive mit gleichem Outfit teilen sich die vorbereiteten Bilder.
        for (int number = 0; number <= SpecialScenes.LastSlot; number++)
        {
            if (number < Settings.MaxSantas && number >= count) continue;
            if (number == Settings.MaxSantas && !(s.SantaEnabled && s.SantaSleigh)) continue;
            if (number == Wardrobe.BroomSlot && !s.FlyingWitch) continue;
            if (number == Wardrobe.CannonSlot && !s.FlyingPirate) continue;
            if (number > Wardrobe.CannonSlot && !options.Active(number)) continue;
            int motif = costumes.Motif(number, s.SantaFigures);
            var outfit = costumes.Outfit(number, motif);
            int size = costumes.Size(number, s.SantaSize);
            float speed = costumes.Slot(number).SpeedFactor(number < Settings.MaxSantas ? 100 : options.Speed);
            var keyPair = (motif, outfit, outfit.AutoBlend || costumes.Slot(number).ChangeSeconds > 0 ? number : -1);
            if (!_textures.TryGetValue(keyPair, out var images)) _textures[keyPair] = images = new();
            if (number >= Settings.MaxSantas)
                Add(number, new Flight(areas, size, motif, playlist) { Name = costumes.Name(number, s.SantaFigures, names), Outfit = outfit, Textures = images, SpeedFactor = speed });
            else
                Add(number, new Walker(areas, size, motif < 2 ? -1 : motif - 2, motif == 1,
                    costumes.Name(number, s.SantaFigures, names), delay: Game != null || number == 0 ? 0 : 0.5f + number * Math.Min(3f, 18f / count))
                    { Outfit = outfit, Textures = images, SpeedFactor = speed, Motion = costumes.Slot(number).Motion ?? FigureMotion.Default });
        }
        _retryAfter = _figures.Count == expected ? 0 : Environment.TickCount64 + 5000;
        if (!previewArea.HasValue) UpdateTimer();

        void Add(int number, Figure f)
        {
            f.Game = Game;
            f.Motif = costumes.Motif(number, s.SantaFigures);
            f.Preview = previewArea.HasValue;
            if (f.Preview || f.Create(owner))
            {
                int id = f.Motif;
                f.ConfigureOutfits(id,costumes.Slot(number).ChangeSeconds,costumes);
                _figures.Add(f);
                if (f is Flight flight) playlist.Members.Add(flight);
            }
            else { Log.Write("Figur-Fenster konnte nicht angelegt werden"); f.Dispose(); }
        }
    }

    public void SetPaused(bool paused, bool covered = false)
    {
        // Auch beim Start hinter einem maximierten Fenster ein erstes Bild
        // bereitstellen, ohne dafür die Animation im Hintergrund laufen zu lassen.
        if (covered && _figures.FirstOrDefault() is Walker { FirstFrame: true } first)
        {
            try { first.Step(0); }
            catch (Exception ex) { DrawingFailed(ex); }
        }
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
        Advance(dt);
    }

    private void Advance(float dt)
    {
        double now = _clock.Elapsed.TotalSeconds;
        try
        {
            foreach (var f in _figures)
            {
                f.ReduceRedraws = _reduceRedraws;
                f.UpdateOutfit(dt);
                f.Step(dt);
            }
            for (int i = 0; i < _figures.Count; i++)
                if (_figures[i] is Walker a && a.CanGreet)
                    for (int j = i + 1; j < _figures.Count; j++)
                        if (_figures[j] is Walker b && a.TryGreet(b)) break;
            // Bei teuren Posen zuerst Zeichenvorgänge sparen, die Fenster weiter flüssig bewegen.
            double cost = Math.Min(30, (_clock.Elapsed.TotalSeconds - now) * 1000);
            _renderMs += (cost - _renderMs) * .08;
            if (_renderMs > 11) _reduceRedraws = true;
            else if (_renderMs < 4) _reduceRedraws = false;
        }
        catch (Exception ex) when (!previewArea.HasValue) { DrawingFailed(ex); }
    }

    private void DrawingFailed(Exception ex)
    {
        Log.Write("Figuren: Zeichenfehler, neuer Versuch in 10 Sekunden: " + ex);
        Clear();
        _retryAfter = Environment.TickCount64 + 10000;
    }

    private void Clear()
    {
        _timer.Stop();
        foreach (var f in _figures) f.Dispose();
        _figures.Clear();
        foreach (var images in _textures.Values) images.Dispose();
        _textures.Clear();
        _owner = IntPtr.Zero;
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
        public bool ReduceRedraws { get; set; }
        public float SpeedFactor { get; init; } = 1;
        public bool Preview;
        public Graphics? Output;
        public Costume Outfit { get; set; } = new();
        private Costume[] looks = Array.Empty<Costume>();
        private float untilChange;
        private int interval, look;

        public void ConfigureOutfits(int id, int seconds, Wardrobe wardrobe)
        {
            if (seconds <= 0) return;
            untilChange = interval = Math.Clamp(seconds,1,3600);
            var variants = new List<Costume>{Outfit};
            if (wardrobe.Templates != null)
                foreach (var template in wardrobe.Templates.Values)
                    if (template.Motif == id && template.Outfits?.TryGetValue(id,out var item) == true)
                        variants.Add(Outfit with { OutfitStyle=item.OutfitStyle, ClothMode=item.ClothMode,
                            ClothColor=item.ClothColor, Fabric=item.Fabric, Corset=item.Corset, TwoPiece=item.TwoPiece,
                            Bikini=item.Bikini, BootMode=item.BootMode, BootColor=item.BootColor, BootMetallic=item.BootMetallic,
                            Stockings=item.Stockings, Tint=item.Tint, Shoe=item.Shoe });
            if (variants.Distinct().Count()==1)
            {
                if (id >= Wardrobe.Nurse)
                    for (int i=0;i<3;i++) variants.Add(Outfit with { OutfitStyle=i, TwoPiece=false, Bikini=false,
                        ClothMode=0, Transparency=0, OutfitBlend=null, BlendTenths=null, AutoBlend=false });
                else
                    foreach (var color in new[]{Color.DarkRed,Color.MidnightBlue,Color.DarkGreen,Color.Indigo})
                        variants.Add(Outfit with { ClothMode=1, ClothColor=color.ToArgb() });
            }
            looks = variants.Distinct().ToArray();
        }

        public void UpdateOutfit(float dt)
        {
            if (looks.Length < 2 || (untilChange -= dt) > 0) return;
            untilChange = interval;
            look = (look + Rnd.Next(1,looks.Length)) % looks.Length;
            Outfit = looks[look];
        }
        public required SantaArt.Textures Textures { get; init; }
        protected float K = 1;         // Größe × DPI
        protected float MovingTime;
        protected float Time = Random.Shared.NextSingle() * 20;
        private readonly float _size;
        protected readonly SizeF _units;
        private Size _px;
        private IntPtr _dc, _dib, _oldDib;
        private Bitmap? _bmp;
        private Graphics? _g;
        private bool _shown, _skip = Random.Shared.Next(2) == 0;   // versetzt, damit nicht alle im selben Takt zeichnen
        private Point _drawnAt;
        private float _drawnX, _drawnY;

        protected Figure(Rectangle[] areas, int size, SizeF units)
        {
            Areas = areas;
            _size = Settings.SantaPercent(size) / 100f;
            _units = units;
            Area = areas[0];
        }

        public bool Alive => Handle != IntPtr.Zero && Native.IsWindow(Handle);

        public bool Create(IntPtr owner)
        {
            CreateHandle(new CreateParams
            {
                Caption = "WALLPAPERmanager Figur",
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
            if (Preview) { K = _size; return; }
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
        /// <param name="everyFrame">false: Bei hoher Last die Pose nur jedes zweite Mal neu zeichnen, dazwischen nur das Fenster verschieben (halbe Last).</param>
        public FigureGame? Game;
        public int Motif;

        private protected SantaArt.Pose HitPose(SantaArt.Pose pose, float amount)
        {
            if (amount <= 0 || pose.Outfit is not { } style || !SantaArt.Textures.CanBlend(Motif,style)) return pose;
            int start = style.FineBlend(Motif);
            pose.Outfit = style.WithBlend(Motif,start+(int)MathF.Round((1000-start)*amount)) with { AutoBlend=true };
            return pose;
        }

        protected void Present(float x, float y, float facing, float angle, bool everyFrame, Action<Graphics,float> draw)
        {
            if (Output is { } g)
            {
                if (Game != null)
                {
                    Game.DrawTarget(this, Motif, SantaArt.Textures.CanBlend(Motif,Outfit), g, x, y, _units, K, facing, angle, draw);
                    return;
                }
                var state = g.Save();
                g.TranslateTransform(x+_units.Width*K/2,y+_units.Height*K/2);
                g.ScaleTransform(K*MathF.CopySign(Math.Max(.12f,Math.Abs(facing)),facing),K);
                g.RotateTransform(angle);
                g.TranslateTransform(-_units.Width/2,-_units.Height/2);
                draw(g,0);
                g.Restore(state);
                return;
            }
            if (_g == null || !Alive) return;
            _skip = !_skip;
            if (ReduceRedraws && !everyFrame && _skip && _shown)
            {
                Native.SetWindowPos(Handle, IntPtr.Zero, _drawnAt.X + (int)MathF.Round(x - _drawnX), _drawnAt.Y + (int)MathF.Round(y - _drawnY), 0, 0,
                    Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                return;
            }
            int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
            _drawnAt = new Point(ix, iy); _drawnX = x; _drawnY = y;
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
            draw(_g,0);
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
            if (!_shown || !Alive) return;
            // Nur vom Explorer versteckte Fenster wieder einblenden. Bei
            // planmäßigen Pausen außerhalb des Bildschirms ist _shown false.
            uint flags = Native.IsWindowVisible(Handle) ? Below : Below | Native.SWP_SHOWWINDOW;
            Native.SetWindowPos(Handle, HWND_BOTTOM, 0, 0, 0, 0, flags);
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
        private enum Mode { Away, Walk, Rest, Greeting }
        private Mode _mode = Mode.Away;
        private readonly bool _woman, _gift;
        private readonly int _style;       // welche Weihnachtsfrau
        private readonly string? _name;
        public FigureMotion Motion { get; init; } = FigureMotion.Default;
        private RectangleF _limits;
        private Gesture _show;
        private float _cooldown, _look;
        public bool CanGreet => Motion.Greet && _mode == Mode.Walk && !_leaving && _cooldown <= 0;

        public bool TryGreet(Walker other)
        {
            if (!CanGreet || !other.CanGreet || Area != other.Area) return false;
            var position = other._pos;
            var target = other._target;
            float dx = position.X - _pos.X, scale = (K + other.K) / 2;
            if (Math.Abs(dx) < 40*scale || Math.Abs(dx) > 102*scale ||
                Math.Abs(_pos.Y-position.Y) > 46*scale ||
                (_target.X-_pos.X)*dx <= 0 || (target.X-position.X)*dx >= 0) return false;
            var action = Rnd.Next(3) switch { 0 => Gesture.Dance, 1 => Gesture.Kiss, _ => Gesture.Wave };
            BeginGreeting(Math.Sign(dx), action);
            other.BeginGreeting(-Math.Sign(dx), action == Gesture.Kiss ? Gesture.Wave : action);
            return true;
        }

        private void BeginGreeting(int direction, Gesture action)
        {
            _mode = Mode.Greeting;
            _look = direction;
            _rest = 0;
            _restLen = 2.8f;
            _show = action;
            _cooldown = 18;
        }
        private float _wait, _rest, _restLen;
        public bool FirstFrame { get; private set; }
        private bool _leaving;
        private int _stops;
        private PointF _pos, _target;   // Füße
        private float _facing = 1, _phase, _walk, _speed = 45;

        public Walker(Rectangle[] areas, int size, int womanStyle, bool gift, string? name, float delay) : base(areas, size, SantaArt.WalkerSize)
        {
            _woman = womanStyle >= 0;
            _style = Math.Max(0, womanStyle);
            _name = name;
            _gift = gift;
            _wait = delay;
            FirstFrame = delay == 0;
        }

        private float HalfW => SantaArt.WalkerSize.Width * K / 2;

        private float RandomY(float near = float.NaN)
        {
            if (float.IsNaN(near)) return _limits.Top + Rnd.NextSingle() * _limits.Height;
            return Math.Clamp(near + (Rnd.NextSingle() - .5f) * _limits.Height * .5f, _limits.Top, _limits.Bottom);
        }

        private void NextTarget()
        {
            // nicht zu nah: mindestens ein Fünftel der Bildschirmbreite laufen
            float x = _pos.X;
            for (int i = 0; i < 12 && MathF.Abs(x - _pos.X) < Math.Max(1, _limits.Width * .2f); i++)
                x = _limits.Left + Rnd.NextSingle() * _limits.Width;
            _target = new PointF(x, RandomY(_pos.Y));
        }

        public override void Step(float dt)
        {
            Time += dt;
            _cooldown -= dt;
            switch (_mode)
            {
                case Mode.Away:
                    if ((_wait -= dt) > 0) return;
                    PickArea();
                    _limits = Motion.Limits(Area, K);
                    bool left = Motion.Zone == WalkZone.Left || (Motion.Zone != WalkZone.Right && Rnd.Next(2) == 0);
                    float inset = FirstFrame ? Math.Min(HalfW, Area.Width / 2f) : -HalfW;
                    FirstFrame = false;
                    _pos = new PointF(left ? Area.Left + inset : Area.Right - inset, RandomY());
                    _facing = left ? 1 : -1;
                    _speed = 49 * SpeedFactor * Motion.Pace;
                    _stops = Rnd.Next(3, 8);
                    _leaving = false;
                    NextTarget();
                    _mode = Mode.Walk;
                    break;

                case Mode.Walk:
                    float dx = _target.X - _pos.X, dy = _target.Y - _pos.Y, dist = MathF.Sqrt(dx * dx + dy * dy);
                    MovingTime += dt;
                    float step = _speed * K * dt;
                    if (dist <= step)
                    {
                        _pos = _target;
                        if (_leaving) { Hide(); _mode = Mode.Away; _wait = 3 + Rnd.NextSingle() * 12; return; }
                        if (Motion.RestSeconds == 0 && _stops > 1)
                        {
                            _stops--;
                            NextTarget();
                            break;
                        }
                        _mode = Mode.Rest;
                        _rest = 0;
                        _restLen = Motion.RestSeconds < 0 ? 1.5f + Rnd.NextSingle() * 3.5f : Math.Min(60, Motion.RestSeconds);
                        _show = Motion.Action == Gesture.Random ? (Gesture)Rnd.Next(1,7) : Motion.Action;
                        break;
                    }
                    _pos.X += dx / dist * step;
                    _pos.Y += dy / dist * step;
                    _facing = Toward(_facing, dx >= 0 ? 1 : -1, dt * 6);
                    _phase = (_phase + dt * _speed * 0.14f / Motion.Reach) % MathF.Tau;
                    break;

                case Mode.Greeting:
                    _facing = Toward(_facing, _look, dt * 7);
                    if ((_rest += dt) >= _restLen) _mode = Mode.Walk;
                    break;

                case Mode.Rest:
                    if ((_rest += dt) < _restLen) break;
                    _mode = Mode.Walk;
                    if (--_stops > 0) NextTarget();
                    else
                    {
                        _leaving = true;
                        bool toLeft = Motion.Zone == WalkZone.Left ||
                            (Motion.Zone != WalkZone.Right && _pos.X - Area.Left < Area.Width / 2f);
                        _target = new PointF(toLeft ? Area.Left - HalfW : Area.Right + HalfW, RandomY(_pos.Y));
                    }
                    break;
            }
            _walk = Toward(_walk, _mode == Mode.Walk ? 1 : 0, dt * 5);
            bool resting = _mode is Mode.Rest or Mode.Greeting;
            var action = resting ? _show : Gesture.Still;
            float progress = resting && _restLen > 0 ? _rest / _restLen : 0;
            if (_restLen > 4 && resting)
            {
                float cycles = MathF.Ceiling(_restLen / 4);
                progress = progress * cycles % 1;
            }
            var pose = new SantaArt.Pose
            {
                Outfit = Outfit.AtTime(_style + 2, MovingTime), Textures = Textures, Phase = _phase, Walk = _walk, Time = Time, Gift = _gift,
                Style = _style, Name = _name, Mirror = _facing < 0,
            };
            // Zeichenfläche wird um die Mitte gespiegelt; die Füße stehen genau dort
            Present(_pos.X - HalfW, _pos.Y - SantaArt.WalkerFeet.Y * K, _facing, 0,
                everyFrame: resting || MathF.Abs(_facing) < 1, (g,amount) =>
                {
                    g.TranslateTransform(0, SantaArt.Headroom);
                    Motion.Draw(g, HitPose(pose,amount), _woman, action, progress);
                });
        }
    }

    // ------------------------------------------------------------ Schlitten

    /// <summary>Fliegt in einer weichen Welle durch die oberen zwei Drittel und macht dann eine Pause.</summary>
    private sealed class PlaylistState(SpecialScenes options)
    {
        public readonly SpecialScenes Options = options;
        public readonly List<Flight> Members = new();
        private Flight? current;
        public bool Ready(Flight flight)
        {
            if (!Options.Solo) return true;
            current ??= Members[Random.Shared.Next(Members.Count)];
            return current == flight;
        }
        public void Finished(Flight flight, float delay)
        {
            if (!Options.Solo) return;
            current = null;
            foreach (var member in Members) member.Delay(delay);
        }
    }

    private sealed class Flight : Figure
    {
        public string? Name { get; init; }
        private float _phaseWheel;
        private bool _flying, _waves, _cuePending;
        private float _wait, _x, _y0, _amp, _freq, _t, _dir = 1, _speed, _phase, _wave;

        private readonly bool _broom;
        private readonly int _motif;

        private readonly PlaylistState playlist;
        public void Delay(float seconds) => _wait = seconds;

        public Flight(Rectangle[] areas, int size, int motif, PlaylistState queue)
            : base(areas, size, motif == Wardrobe.Pirate ? SantaArt.CannonSize : motif == Wardrobe.Broom ? SantaArt.BroomSize : motif == Wardrobe.DriverIndex ? SantaArt.SleighSize : SantaArt.SpecialSize)
        {
            playlist = queue;
            _motif = motif;
            _broom = motif == Wardrobe.Broom;
            _wait = queue.Options.Solo ? 1 : 1 + queue.Members.Count * 2.5f;
        }

        public override void Step(float dt)
        {
            Time += dt * SpeedFactor;
            var options = playlist.Options;
            if (!_flying)
            {
                if (!playlist.Ready(this) || (_wait -= dt) > 0) return;
                PickArea();
                _flying = true;
                _cuePending = options.Sound && options.Volume > 0;
                _dir = Rnd.Next(2) == 0 ? 1 : -1;
                _speed = (_broom ? 155 + Rnd.NextSingle() * 65 : 110 + Rnd.NextSingle() * 60) * K * SpeedFactor;
                float h0 = _units.Height * K;
                _amp = (15 + Rnd.NextSingle() * 30) * K;
                _freq = (0.5f + Rnd.NextSingle() * 0.4f) * SpeedFactor;
                _y0 = Area.Top + _amp + Rnd.NextSingle() * Math.Max(1, Area.Height * 0.66f - h0 - _amp);
                _x = _dir > 0 ? Area.Left - _units.Width * K : Area.Right;
                _t = Rnd.NextSingle() * 6;
                _waves = Rnd.Next(3) > 0;
            }
            MovingTime += dt;
            _t += dt;
            _x += _dir * _speed * dt;
            _phaseWheel = (_phaseWheel + _speed * dt / (K * 19.5f)) % MathF.Tau;
            _phase = (_phase + dt * SpeedFactor * 8.5f) % MathF.Tau;
            float w = _units.Width * K;
            if (_dir > 0 ? _x > Area.Right : _x < Area.Left - w)
            {
                Hide();
                _flying = false;
                _wait = Math.Clamp(options.Pause, 1, 180) * (.6f + Rnd.NextSingle() * .8f);
                playlist.Finished(this, _wait);
                return;
            }
            float mid = (_x + w / 2 - Area.Left) / Area.Width;
            if (_cuePending && (_dir > 0 ? mid >= 0 : mid <= 1))
            {
                _cuePending = false;
                if (!Preview) SceneCue.Play(_motif, options.Volume);
            }
            _wave = Toward(_wave, _waves && mid is > 0.35f and < 0.65f ? 1 : 0, dt * 3);
            float y = _y0 + MathF.Sin(_t * _freq * 2) * _amp;
            // Neigung folgt der Flugbahn (Steigung in Blickrichtung)
            float slope = MathF.Cos(_t * _freq * 2) * _amp * _freq * 2 / _speed;
            float angle = Math.Clamp(MathF.Atan(slope) * 180 / MathF.PI * 0.6f, -7, 7);
            if (_motif is Wardrobe.Waitress or Wardrobe.Police)
            {
                y = Area.Bottom - (SantaArt.SpecialSize.Height - 6) * K;
                angle = 0;
            }
            if (_motif == Wardrobe.Cyber)
                y = Math.Min(y, Area.Top + Math.Max(0, Area.Height*.65f - 156*K));
            if (_motif == Wardrobe.Cat)
            {
                y = Area.Top;
                angle = 0;
            }
            var pose = new SantaArt.Pose { Name = Name, Mirror = _dir < 0, Outfit = Outfit.AtTime(_motif, MovingTime), Textures = Textures, Phase = _motif == Wardrobe.Police ? _phaseWheel : _phase, Walk = 1, Wave = _wave, Time = Time };
            Present(_x, y, _dir, angle, everyFrame: true, (g,amount) =>
            {
                var current = HitPose(pose,amount);
                if (_motif == Wardrobe.Pirate) SantaArt.DrawCannon(g, current);
                else if (_broom) SantaArt.DrawBroom(g, current);
                else if (_motif == Wardrobe.DriverIndex) SantaArt.DrawSleigh(g, current);
                else SantaArt.DrawSpecial(g, current, _motif);
            });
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
