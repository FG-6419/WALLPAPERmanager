using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>Farbfelder zur Schnellauswahl plus "…" für eine eigene Farbe.</summary>
internal sealed class SwatchPicker : FlowLayoutPanel
{
    private readonly ToolTip _tip;
    private int _selected;
    public event Action<int>? ColorPicked;

    public SwatchPicker((string Name, int Argb)[] presets, ToolTip tip)
    {
        _tip = tip;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        WrapContents = true;
        MaximumSize = new Size(200, 0);
        Margin = new Padding(3, 2, 3, 2);
        foreach (var (name, argb) in presets) Controls.Add(MakeSwatch(name, argb));

        var custom = new Button
        {
            Text = "…", Size = new Size(26, 26), Margin = new Padding(2), FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold), Cursor = Cursors.Hand,
        };
        custom.FlatAppearance.BorderColor = Color.FromArgb(160, 160, 160);
        _tip.SetToolTip(custom, "Eigene Farbe wählen…");
        custom.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = Color.FromArgb(_selected), FullOpen = true };
            if (dlg.ShowDialog(FindForm()) == DialogResult.OK) Pick(dlg.Color.ToArgb() | unchecked((int)0xFF000000));
        };
        Controls.Add(custom);
    }

    public int Selected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;   // nichts neu zeichnen, wenn sich nichts ändert (verhindert Flimmern)
            int old = _selected;
            _selected = value;
            foreach (Control c in Controls)
                if (c.Tag is int argb && (argb == old || argb == value)) c.Invalidate();
        }
    }

    private void Pick(int argb)
    {
        Selected = argb;
        ColorPicked?.Invoke(argb);
    }

    private Control MakeSwatch(string name, int argb)
    {
        var b = new Panel { Size = new Size(26, 26), Margin = new Padding(2), Cursor = Cursors.Hand, Tag = argb };
        _tip.SetToolTip(b, name);
        b.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            bool sel = (int)b.Tag! == _selected;
            var r = new Rectangle(3, 3, b.Width - 7, b.Height - 7);
            using (var fill = new SolidBrush(Color.FromArgb(argb))) g.FillEllipse(fill, r);
            using (var border = new Pen(Color.FromArgb(120, 0, 0, 0))) g.DrawEllipse(border, r);
            if (sel)
            {
                using var ring = new Pen(Color.FromArgb(0, 120, 215), 2.2f);
                g.DrawEllipse(ring, 1, 1, b.Width - 3, b.Height - 3);
            }
        };
        b.Click += (_, _) => Pick(argb);
        b.EnabledChanged += (_, _) => b.Invalidate();
        return b;
    }
}

/// <summary>Flache, moderne Darstellung der Symbolleiste: abgerundete Hover-/Klickflächen, keine Ränder.</summary>
internal sealed class ModernToolStripRenderer : ToolStripProfessionalRenderer
{
    public ModernToolStripRenderer() { RoundedEdges = false; }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) { base.OnRenderToolStripBackground(e); return; }
        using var b = new SolidBrush(Color.FromArgb(249, 249, 249));
        e.Graphics.FillRectangle(b, e.AffectedBounds);
        using var line = new Pen(Color.FromArgb(229, 229, 229));
        e.Graphics.DrawLine(line, 0, e.AffectedBounds.Bottom - 1, e.AffectedBounds.Right, e.AffectedBounds.Bottom - 1);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) base.OnRenderToolStripBorder(e);
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e) => Hover(e);
    protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e) => Hover(e);

    private static void Hover(ToolStripItemRenderEventArgs e)
    {
        var item = e.Item;
        bool pressed = item.Pressed || (item is ToolStripButton { Checked: true });
        if (!item.Selected && !pressed) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(2, 2, item.Width - 5, item.Height - 5);
        using var path = new GraphicsPath();
        int d = 8;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var b = new SolidBrush(pressed ? Color.FromArgb(214, 228, 245) : Color.FromArgb(232, 232, 232));
        g.FillPath(b, path);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown) { base.OnRenderSeparator(e); return; }
        int x = e.Item.Width / 2;
        using var p = new Pen(Color.FromArgb(215, 215, 215));
        e.Graphics.DrawLine(p, x, 8, x, e.Item.Height - 8);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (!e.Item.Enabled) e.TextColor = Color.FromArgb(185, 185, 185);
        base.OnRenderItemText(e);
    }
}
