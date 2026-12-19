using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>Was das Sammlungsfenster von der App braucht.</summary>
internal interface IProfileHost
{
    Settings Settings { get; }
    void ActivateProfile(Guid id);
    /// <summary>Neu anlegen oder ersetzen; Vorschau neu erzeugen; aktive Konfiguration sofort neu anwenden.</summary>
    void SaveProfile(WallpaperProfile p);
    void DeleteProfile(Guid id);
    /// <summary>Den gerade laufenden Hintergrund als neue Konfiguration (null, wenn nichts läuft).</summary>
    WallpaperProfile? CurrentAsProfile();
    /// <summary>Live-Vorschau für den Pinwand-Editor einer Konfiguration – nur wenn sie gerade aktiv ist, sonst null.</summary>
    Action<PinboardLayout>? LivePinboardPreview(Guid profileId);
    /// <summary>Desktop wieder auf den gespeicherten Stand der aktiven Konfiguration setzen (nach abgebrochener Live-Vorschau).</summary>
    void RestoreActiveProfile();
    /// <summary>Windows-Desktops, auf denen die Konfiguration läuft ("Desktop 1, Desktop 2"); leer bei nur einem Desktop.</summary>
    string DesktopsUsing(Guid profileId);
    event Action? ProfilesChanged;
}

/// <summary>
/// Wallpaper-Sammlung: gespeicherte Konfigurationen als Kacheln mit Vorschaubild.
/// Linksklick aktiviert, Rechtsklick öffnet die Einstellungen der Konfiguration.
/// </summary>
internal sealed class ProfilesForm : Form
{
    private readonly IProfileHost _host;
    private readonly FlowLayoutPanel _grid = new()
    {
        Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(16, 12, 8, 12), BackColor = Color.FromArgb(243, 243, 243),
    };
    private readonly Dictionary<Guid, Bitmap> _previews = new();

    public ProfilesForm(IProfileHost host)
    {
        _host = host;
        Text = "Wallpaper-Sammlung – WALLPAPERmanager";
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1060, 720);
        MinimumSize = new Size(620, 420);
        Font = new Font("Segoe UI", 9.5f);
        ShowIcon = false;

        var top = new Panel { Dock = DockStyle.Top, Height = 64, Padding = new Padding(18, 10, 18, 8), BackColor = Color.White };
        var title = new Label { Text = "Wallpaper-Sammlung", AutoSize = true, Font = new Font("Segoe UI Semibold", 16f), Location = new Point(16, 8) };
        var hint = new Label
        {
            Text = "Linksklick: auf dem aktuellen Desktop aktivieren   ·   Rechtsklick: Einstellungen der Konfiguration",
            AutoSize = true, ForeColor = Color.DimGray, Location = new Point(19, 40),
        };
        var saveCurrent = new Button { Text = "Aktuellen Hintergrund speichern", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Height = 32 };
        var add = new Button { Text = "Neue Konfiguration…", AutoSize = true, Anchor = AnchorStyles.Top | AnchorStyles.Right, Height = 32 };
        saveCurrent.Click += (_, _) => SaveCurrent();
        add.Click += (_, _) => EditProfile(new WallpaperProfile(), isNew: true);
        top.Controls.Add(title);
        top.Controls.Add(hint);
        top.Controls.Add(saveCurrent);
        top.Controls.Add(add);
        top.Resize += (_, _) =>
        {
            add.Location = new Point(top.ClientSize.Width - add.Width - 18, 16);
            saveCurrent.Location = new Point(add.Left - saveCurrent.Width - 8, 16);
        };

        Controls.Add(_grid);
        Controls.Add(top);

        _host.ProfilesChanged += Reload;
        FormClosed += (_, _) =>
        {
            _host.ProfilesChanged -= Reload;
            foreach (var b in _previews.Values) b.Dispose();
        };
        Reload();
    }

    private void Reload()
    {
        if (IsDisposed) return;
        _grid.SuspendLayout();
        foreach (Control c in _grid.Controls) c.Dispose();
        _grid.Controls.Clear();
        foreach (var b in _previews.Values) b.Dispose();
        _previews.Clear();

        var s = _host.Settings;
        foreach (var p in s.Profiles)
        {
            var bmp = ProfilePreview.Load(p);
            _previews[p.Id] = bmp;
            var tile = new ProfileTile(p, bmp, p.Id == s.ActiveProfileId, _host.DesktopsUsing(p.Id));
            tile.MouseClick += (_, e) =>
            {
                if (e.Button == MouseButtons.Left) _host.ActivateProfile(p.Id);
                else if (e.Button == MouseButtons.Right) EditProfile(p.Clone(), isNew: false);
            };
            _grid.Controls.Add(tile);
        }
        var addTile = new ProfileTile(null, null, false);
        addTile.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) EditProfile(new WallpaperProfile(), isNew: true); };
        _grid.Controls.Add(addTile);
        _grid.ResumeLayout();
    }

    private void SaveCurrent()
    {
        var p = _host.CurrentAsProfile();
        if (p == null)
        {
            MessageBox.Show(this, "Gerade läuft kein Hintergrund, der gespeichert werden könnte.", "Wallpaper-Sammlung",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        EditProfile(p, isNew: true);
    }

    private void EditProfile(WallpaperProfile p, bool isNew)
    {
        using var dlg = new ProfileEditForm(p, isNew, _host);
        var r = dlg.ShowDialog(this);
        if (r == DialogResult.OK) _host.SaveProfile(dlg.Result);
        else if (r == DialogResult.Abort && !isNew) _host.DeleteProfile(p.Id);   // "Löschen"
    }

    // ------------------------------------------------------------ Kachel

    private sealed class ProfileTile : Control
    {
        private readonly WallpaperProfile? _p;   // null = "Neue Konfiguration"
        private readonly Bitmap? _preview;
        private readonly bool _active;
        private readonly string _desktops;
        private bool _hover;

        public ProfileTile(WallpaperProfile? p, Bitmap? preview, bool active, string desktops = "")
        {
            _desktops = desktops;
            _p = p; _preview = preview; _active = active;
            Size = new Size(240, 186);
            Margin = new Padding(6);
            Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(243, 243, 243);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(BackColor);

            var card = new Rectangle(1, 1, Width - 3, Height - 3);
            using (var path = Rounded(card, 8))
            {
                using var fill = new SolidBrush(_hover ? Color.FromArgb(250, 250, 250) : Color.White);
                g.FillPath(fill, path);
                using var border = new Pen(_active ? Color.FromArgb(0, 103, 192) : Color.FromArgb(_hover ? 190 : 222, _hover ? 190 : 222, _hover ? 190 : 222), _active ? 2.5f : 1f);
                g.DrawPath(border, path);
            }

            var img = new Rectangle(8, 8, Width - 17, (Width - 17) * 9 / 16);
            if (_p == null)
            {
                using var dash = new Pen(Color.FromArgb(170, 170, 170), 1.5f) { DashStyle = DashStyle.Dash };
                g.DrawRectangle(dash, img);
                using var plus = new Font("Segoe Fluent Icons", 28f);
                TextRenderer.DrawText(g, "", plus, img, Color.FromArgb(120, 120, 120), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                using var f = new Font("Segoe UI", 10f);
                TextRenderer.DrawText(g, "Neue Konfiguration", f, new Rectangle(8, img.Bottom + 10, Width - 16, 22), Color.FromArgb(60, 60, 60),
                    TextFormatFlags.HorizontalCenter);
                return;
            }

            if (_preview != null)
            {
                using var clip = Rounded(img, 5);
                var st = g.Save();
                g.SetClip(clip);
                g.DrawImage(_preview, img);
                g.Restore(st);
            }
            if (_active)
            {
                var pill = new Rectangle(img.Right - 58, img.Top + 6, 52, 20);
                using var pp = Rounded(pill, 10);
                using var pb = new SolidBrush(Color.FromArgb(0, 103, 192));
                g.FillPath(pb, pp);
                using var pf = new Font("Segoe UI Semibold", 8.5f);
                TextRenderer.DrawText(g, "Aktiv", pf, pill, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            using var nameFont = new Font("Segoe UI Semibold", 10f);
            TextRenderer.DrawText(g, _p.DisplayName, nameFont, new Rectangle(10, img.Bottom + 6, Width - 20, 22), Color.FromArgb(30, 30, 30),
                TextFormatFlags.EndEllipsis | TextFormatFlags.Left);
            using var kindFont = new Font("Segoe UI", 8.5f);
            string kind = WallpaperProfile.KindLabel(_p.Kind) + (_p.Kind == ProfileKind.Folder ? (_p.FolderTiles ? " · Kacheln" : " · Vollbild") : "") + (_desktops.Length > 0 ? " · " + _desktops : "");
            TextRenderer.DrawText(g, kind, kindFont, new Rectangle(10, img.Bottom + 27, Width - 20, 18), Color.Gray, TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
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
