using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Zeitleiste eines Videos: Positionsregler (oben) und zwei ziehbare Griffe für Marker A und B (unten).
/// Klick/Ziehen auf der Leiste setzt die Position, Ziehen an einem Griff verschiebt den Marker.
/// Mausrad und Pfeiltasten verschieben das zuletzt benutzte Element fein (0,1 s, mit Umschalt 1 s).
/// </summary>
internal sealed class MarkerTrack : Control
{
    public double Duration { get; set; } = 1;
    public double Position { get; set; }
    public double? A { get; set; }
    public double? B { get; set; }
    public bool LoopOn { get; set; }

    /// <summary>Zuletzt gezogenes/benutztes Element: 'P' Position, 'A', 'B'.</summary>
    public char Active { get; private set; } = 'P';
    private char _drag = '\0';

    /// <summary>Wert geändert: 'P' Position, 'A'/'B' Marker. Läuft auch während des Ziehens.</summary>
    public event Action<char>? ValueChanged;
    /// <summary>Ziehen begonnen ('A'/'B'/'P') bzw. beendet ('\0').</summary>
    public event Action<char>? DragChanged;

    private const int EdgePad = 16;
    private static readonly Color Accent = Color.FromArgb(0, 120, 212);
    private static readonly Color MarkerColor = Color.FromArgb(232, 160, 0);

    public MarkerTrack()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 64;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    private float TrackY => 22;
    private float X(double t) => EdgePad + (float)(Math.Clamp(t / Math.Max(0.001, Duration), 0, 1) * (Width - 2 * EdgePad));
    private double T(int x) => Math.Clamp((x - EdgePad) / (double)Math.Max(1, Width - 2 * EdgePad), 0, 1) * Duration;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        float y = TrackY, x0 = EdgePad, x1 = Width - EdgePad;

        using (var p = new Pen(Color.FromArgb(200, 200, 200), 6) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawLine(p, x0, y, x1, y);

        // Bereich A–B
        if (A is double a && B is double b)
        {
            float xa = X(Math.Min(a, b)), xb = X(Math.Max(a, b));
            using var p = new Pen(LoopOn ? MarkerColor : Color.FromArgb(150, MarkerColor), 6);
            g.DrawLine(p, xa, y, Math.Max(xa + 1, xb), y);
        }

        // Griffe A/B unter der Leiste: Dreieck mit Buchstabe
        using var font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        foreach (var (w, v) in new[] { ('A', A), ('B', B) })
        {
            if (v is not double t) continue;
            float x = X(t);
            bool hot = Active == w;
            using var br = new SolidBrush(hot ? MarkerColor : Color.FromArgb(190, 130, 0));
            using (var pen = new Pen(br.Color, 2)) g.DrawLine(pen, x, y - 8, x, y + 8);
            var tri = new[] { new PointF(x, y + 7), new PointF(x - 8, y + 19), new PointF(x + 8, y + 19) };
            g.FillPolygon(br, tri);
            var r = new RectangleF(x - 12, y + 19, 24, 18);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(w.ToString(), font, br, r, sf);
            if (hot && Focused)
                using (var pen = new Pen(Color.FromArgb(120, MarkerColor), 1) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, x - 11, y + 20, 22, 16);
        }

        // Positionsregler
        float xp = X(Position);
        using (var br = new SolidBrush(Color.White)) g.FillEllipse(br, xp - 8, y - 8, 16, 16);
        using (var pen = new Pen(Accent, Active == 'P' ? 3 : 2)) g.DrawEllipse(pen, xp - 8, y - 8, 16, 16);
    }

    private char HitTest(Point pt)
    {
        // Griffe liegen unter der Leiste; der nähere gewinnt
        if (pt.Y > TrackY + 4)
        {
            char best = '\0'; float bestD = 14;
            foreach (var (w, v) in new[] { ('A', A), ('B', B) })
                if (v is double t && Math.Abs(X(t) - pt.X) < bestD) { best = w; bestD = Math.Abs(X(t) - pt.X); }
            if (best != '\0') return best;
        }
        return 'P';
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button != MouseButtons.Left) return;
        _drag = Active = HitTest(e.Location);
        DragChanged?.Invoke(_drag);
        if (_drag == 'P') Set('P', T(e.X));
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag != '\0') Set(_drag, T(e.X));
        else Cursor = HitTest(e.Location) == 'P' ? Cursors.Hand : Cursors.SizeWE;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_drag == '\0') return;
        _drag = '\0';
        DragChanged?.Invoke('\0');
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); Focus(); }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        Step(Math.Sign(e.Delta) * (ModifierKeys.HasFlag(Keys.Shift) ? 1.0 : 0.1));
        if (e is HandledMouseEventArgs h) h.Handled = true;
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Left or Keys.Right || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double step = e.Shift ? 1.0 : 0.1;
        if (e.KeyCode == Keys.Left) { Step(-step); e.Handled = true; }
        else if (e.KeyCode == Keys.Right) { Step(step); e.Handled = true; }
    }

    /// <summary>Aktives Element fein verschieben.</summary>
    public void Step(double seconds)
    {
        double cur = Active switch { 'A' => A ?? Position, 'B' => B ?? Position, _ => Position };
        Set(Active, cur + seconds);
    }

    /// <summary>Aktives Element festlegen (z. B. nach "A hier setzen").</summary>
    public void Activate(char w) { Active = w; Invalidate(); }

    private void Set(char w, double t)
    {
        t = Math.Round(Math.Clamp(t, 0, Math.Max(0, Duration - 0.1)), 2);
        switch (w)
        {
            case 'A': A = t; break;
            case 'B': B = t; break;
            default: Position = t; break;
        }
        Invalidate();
        ValueChanged?.Invoke(w);
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}

/// <summary>
/// Kleines Fenster zum Einstellen der Marker eines Pinwand-Videos. Der Rahmen auf dem Desktop ist dabei
/// angehalten und zeigt jeweils das Bild an der Stelle, die gerade gezogen wird.
/// </summary>
internal sealed class MarkerSliderForm : Form
{
    private readonly MarkerTrack _track;
    private readonly Label _lblPos, _lblA, _lblB;
    private readonly CheckBox _chkLoop;
    private readonly Action<double> _showAt;
    private readonly Action<double?, double?, bool, char> _changed;
    private readonly System.Windows.Forms.Timer _showTimer;
    private double? _pendingShow;
    private char _dragging = '\0';
    // Gab es noch keine Marker, stehen die Griffe zunächst am Anfang und Ende. Erst wenn einer bewegt wird,
    // gelten sie als gesetzt (und die Schleife geht an); unberührt bleibt das Video ohne Marker.
    private bool _hasMarkers;

    public double? A => _hasMarkers ? _track.A : null;
    public double? B => _hasMarkers ? _track.B : null;
    public bool LoopOn => _hasMarkers && _track.LoopOn;

    /// <param name="showAt">Bild an dieser Stelle im Rahmen zeigen (gedrosselt).</param>
    /// <param name="changed">Marker geändert: A, B, Schleife an, gerade gezogener Griff ('A'/'B' oder 'S').</param>
    public MarkerSliderForm(string title, double duration, double position, double? a, double? b, bool loopOn,
                            Action<double> showAt, Action<double?, double?, bool, char> changed)
    {
        _showAt = showAt;
        _changed = changed;
        Text = "Marker einstellen – " + title;
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Font = new Font("Segoe UI", 9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 178);
        KeyPreview = true;

        _hasMarkers = a != null || b != null;
        double end = Math.Max(0, Math.Round(duration - 0.1, 2));
        _track = new MarkerTrack { Left = 8, Top = 10, Width = 544, Duration = duration, Position = position,
                                   A = a ?? 0, B = b ?? end, LoopOn = loopOn };
        _track.ValueChanged += OnTrackChanged;
        _track.DragChanged += d => { _dragging = d; NotifyChanged(); };

        _lblPos = new Label { Left = 16, Top = 78, Width = 170, Height = 20 };
        _lblA = new Label { Left = 196, Top = 78, Width = 110, Height = 20, ForeColor = Color.FromArgb(160, 100, 0) };
        _lblB = new Label { Left = 316, Top = 78, Width = 110, Height = 20, ForeColor = Color.FromArgb(160, 100, 0) };

        _chkLoop = new CheckBox { Text = "Nur zwischen A und B abspielen", Left = 16, Top = 106, Width = 260, Checked = loopOn };
        _chkLoop.CheckedChanged += (_, _) =>
        {
            if (_chkLoop.Checked) _hasMarkers = true;   // Schleife einschalten = Griffe gelten als gesetzt
            _track.LoopOn = _chkLoop.Checked;
            _track.Invalidate();
            UpdateLabels();
            NotifyChanged();
        };

        var hint = new Label
        {
            Left = 16, Top = 146, Width = 300, Height = 30, ForeColor = SystemColors.GrayText,
            Text = "Leiste: Position · Griffe A/B ziehen\nMausrad/Pfeiltasten: fein (Umschalt = 1 s)",
        };
        var btnClear = new Button { Text = "Löschen", Left = 318, Top = 144, Width = 70, Height = 28 };
        btnClear.Click += (_, _) =>
        {
            // Griffe zurück an Anfang/Ende, Video ohne Marker
            _chkLoop.Checked = false;
            _hasMarkers = false;
            _track.A = 0; _track.B = end;
            _track.Activate('P');
            UpdateLabels();
            NotifyChanged();
        };
        var btnCancel = new Button { Text = "Abbrechen", Left = 394, Top = 144, Width = 76, Height = 28, DialogResult = DialogResult.Cancel };
        var btnOk = new Button { Text = "Fertig", Left = 476, Top = 144, Width = 76, Height = 28, DialogResult = DialogResult.OK };
        btnOk.Click += (_, _) => Close();
        btnCancel.Click += (_, _) => Close();
        AcceptButton = btnOk;
        CancelButton = btnCancel;

        Controls.AddRange(new Control[] { _track, _lblPos, _lblA, _lblB, _chkLoop, hint, btnClear, btnCancel, btnOk });

        _showTimer = new System.Windows.Forms.Timer { Interval = 50 };
        _showTimer.Tick += (_, _) =>
        {
            if (_pendingShow is double t) { _pendingShow = null; _showAt(t); }
        };
        _showTimer.Start();
        UpdateLabels();
        Shown += (_, _) => _track.Focus();
    }

    private void OnTrackChanged(char w)
    {
        // Bild an der gezogenen Stelle zeigen: Position oder Marker
        _pendingShow = w switch { 'A' => _track.A, 'B' => _track.B, _ => _track.Position };
        if (w != 'P')
        {
            _track.Position = _pendingShow ?? _track.Position;
            // erster Griff bewegt, ohne dass es Marker gab → jetzt gesetzt, Schleife an
            if (!_hasMarkers) { _hasMarkers = true; _chkLoop.Checked = true; }
        }
        UpdateLabels();
        if (w != 'P') NotifyChanged();
    }

    private void NotifyChanged()
    {
        char edit = _dragging is 'A' or 'B' ? _dragging : _track.Active is 'A' or 'B' ? _track.Active : 'S';
        _changed(A, B, LoopOn, edit);
    }

    private void UpdateLabels()
    {
        _lblPos.Text = $"Position {PinItem.TimeLabel(_track.Position)} / {PinItem.TimeLabel(_track.Duration)}";
        _lblA.Text = "A " + (_hasMarkers && _track.A is double a ? PinItem.TimeLabel(a) : "–");
        _lblB.Text = "B " + (_hasMarkers && _track.B is double b ? PinItem.TimeLabel(b) : "–");
        _chkLoop.Enabled = _track.A is double x && _track.B is double y && Math.Abs(y - x) >= 0.2;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _showTimer.Dispose();
        base.OnFormClosed(e);
    }
}
