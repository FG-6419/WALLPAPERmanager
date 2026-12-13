using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Zeitleiste eines Videos mit zwei ziehbaren Griffen für Marker A und B.
/// Ziehen an einem Griff verschiebt den Marker; ein Klick irgendwo auf die Leiste holt den näheren Griff dorthin.
/// Mausrad und Pfeiltasten verschieben den zuletzt benutzten Griff fein (0,1 s, mit Umschalt 1 s).
/// </summary>
internal sealed class MarkerTrack : Control
{
    public double Duration { get; set; } = 1;
    public double? A { get; set; }
    public double? B { get; set; }
    public bool LoopOn { get; set; }

    /// <summary>Zuletzt gezogener/benutzter Griff: 'A' oder 'B'.</summary>
    public char Active { get; private set; } = 'A';
    private char _drag = '\0';

    /// <summary>Marker geändert ('A'/'B'). Läuft auch während des Ziehens.</summary>
    public event Action<char>? ValueChanged;
    /// <summary>Ziehen begonnen ('A'/'B') bzw. beendet ('\0').</summary>
    public event Action<char>? DragChanged;

    private const int EdgePad = 16;
    private static readonly Color MarkerColor = Color.FromArgb(232, 160, 0);

    public MarkerTrack()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 64;
        Cursor = Cursors.SizeWE;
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
    }

    /// <summary>Näherer Griff zur Stelle x (bei gleichem Abstand der zuletzt benutzte).</summary>
    private char Nearest(int x)
    {
        double da = A is double a ? Math.Abs(X(a) - x) : double.MaxValue;
        double db = B is double b ? Math.Abs(X(b) - x) : double.MaxValue;
        return Math.Abs(da - db) < 0.5 ? Active : da < db ? 'A' : 'B';
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        if (e.Button != MouseButtons.Left) return;
        _drag = Active = Nearest(e.X);
        DragChanged?.Invoke(_drag);
        // nicht genau auf dem Griff geklickt: Griff springt an die Klickstelle
        double cur = (_drag == 'A' ? A : B) ?? 0;
        if (Math.Abs(X(cur) - e.X) > 3) Set(_drag, T(e.X));
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_drag != '\0') Set(_drag, T(e.X));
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

    /// <summary>Zuletzt benutzten Griff fein verschieben.</summary>
    public void Step(double seconds)
    {
        double cur = (Active == 'A' ? A : B) ?? 0;
        Set(Active, cur + seconds);
    }

    /// <summary>Griff festlegen, den Mausrad und Pfeiltasten bewegen.</summary>
    public void Activate(char w) { Active = w; Invalidate(); }

    private void Set(char w, double t)
    {
        t = Math.Round(Math.Clamp(t, 0, Math.Max(0, Duration - 0.1)), 2);
        if (w == 'A') A = t; else B = t;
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
    /// <param name="changed">Marker geändert: A, B, Schleife an, gerade benutzter Griff ('A'/'B').</param>
    public MarkerSliderForm(string title, double duration, double? a, double? b, bool loopOn,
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
        _track = new MarkerTrack { Left = 8, Top = 10, Width = 544, Duration = duration,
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
            Text = "Griffe ziehen oder Leiste anklicken\nMausrad/Pfeiltasten: fein (Umschalt = 1 s)",
        };
        var btnClear = new Button { Text = "Löschen", Left = 318, Top = 144, Width = 70, Height = 28 };
        btnClear.Click += (_, _) =>
        {
            // Griffe zurück an Anfang/Ende, Video ohne Marker
            _chkLoop.Checked = false;
            _hasMarkers = false;
            _track.A = 0; _track.B = end;
            _track.Activate('A');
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
        // Bild am bewegten Marker im Rahmen zeigen
        _pendingShow = w == 'A' ? _track.A : _track.B;
        // erster Griff bewegt, ohne dass es Marker gab → jetzt gesetzt, Schleife an
        if (!_hasMarkers) { _hasMarkers = true; _chkLoop.Checked = true; }
        UpdateLabels();
        NotifyChanged();
    }

    private void NotifyChanged()
    {
        char edit = _dragging is 'A' or 'B' ? _dragging : _track.Active;
        _changed(A, B, LoopOn, edit);
    }

    private void UpdateLabels()
    {
        _lblPos.Text = $"Länge {PinItem.TimeLabel(_track.Duration)}";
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
