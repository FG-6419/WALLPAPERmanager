using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed class CostumeEditor : Form
{
    public Wardrobe Result { get; private set; }
    private static readonly string[] Motifs = { "Weihnachtsmann", "Weihnachtsmann", "Weihnachtsfrau", "Weihnachtsfrau", "Weihnachtsfrau", "Schlittenfahrerin", "Hexe", "Hexe auf dem Besen", "Bunny" };
    private readonly ComboBox figure = List();
    private readonly SantaFigures group;
    private readonly int defaultSize;
    private readonly int activeCount;
    private readonly bool sleighEnabled, broomEnabled;
    private readonly FlowLayoutPanel controls = new() { Dock = DockStyle.Right, Width = 342, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12) };
    private readonly PictureBox preview = new() { Dock = DockStyle.Fill };
    private readonly SantaArt.Textures textures = new();
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 40 };
    private readonly string[] names;
    private readonly ComboBox section = List("Figur und Größe", "Aussehen", "Kleidung und Schuhe", "Proportionen");
    private float time;
    private int Number => figure.SelectedIndex;
    private int Index => Result.Motif(Number, group, true);
    private FigureSlot Slot => Result.Slot(Number);
    private Costume Current => Result.Outfit(Number, Index);
    private bool Witch => Index is Wardrobe.Witch or Wardrobe.Broom;

    private static ComboBox List(params string[] values)
    {
        var box = new ComboBox { Width = 290, DropDownStyle = ComboBoxStyle.DropDownList };
        box.Items.AddRange(values);
        return box;
    }

    public CostumeEditor(Wardrobe initial, string text, SantaFigures defaults, int count, int size, bool sleigh, bool broom)
    {
        Result = initial;
        group = defaults;
        activeCount = count;
        defaultSize = Settings.SantaPercent(size);
        sleighEnabled = sleigh;
        broomEnabled = broom;
        for (int n = 0; n <= Wardrobe.BroomSlot; n++) figure.Items.Add(Title(n));
        figure.MaxDropDownItems = 12;
        figure.IntegralHeight = false;
        figure.DropDownHeight = 340;
        names = text.Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Text = "Figuren bearbeiten";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(820, 650);
        MinimumSize = new Size(680, 490);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 50, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(6) };
        var ok = new Button { Text = "Übernehmen", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Abbrechen", AutoSize = true, DialogResult = DialogResult.Cancel };
        var reset = new Button { Text = "Figur zurücksetzen", AutoSize = true };
        var copy = new Button { Text = "Kopieren auf …", AutoSize = true };
        copy.Click += (_, _) =>
        {
            using var dialog = new FigureCopyDialog(Result, Number, group, activeCount, Title);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            Result = dialog.Result;
            for (int i = 0; i < figure.Items.Count; i++)
                if (i != Number && !Equals(figure.Items[i], Title(i))) figure.Items[i] = Title(i);
            preview.Invalidate();
        };
        var pause = new Button { Text = "Pause", AutoSize = true };
        pause.Click += (_, _) => { clock.Enabled = !clock.Enabled; pause.Text = clock.Enabled ? "Pause" : "Abspielen"; };
        reset.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Alle eigenen Motiveinstellungen und die Größe für diesen Platz zurücksetzen?",
                "Figur zurücksetzen", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            UpdateSlot(new());
            Populate();
        };
        bottom.Controls.AddRange(new Control[] { ok, cancel, reset, pause, copy });
        AcceptButton = ok;
        CancelButton = cancel;
        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 50, Padding = new Padding(8) };
        top.Controls.Add(figure);
        section.Width = 190;
        section.SelectedIndex = 0;
        section.SelectedIndexChanged += (_, _) => Populate();
        top.Controls.Add(section);
        top.Controls.Add(new Label { AutoSize = true, Text = "Gilt auf allen Desktops", Padding = new Padding(8, 4, 0, 0) });
        Controls.AddRange(new Control[] { preview, controls, top, bottom });
        preview.Paint += PaintFigure;
        figure.SelectedIndexChanged += (_, _) =>
        {
            Populate();
        };
        figure.SelectedIndex = 0;
        clock.Tick += (_, _) => { time += .04f; preview.Invalidate(); };
        clock.Start();
    }

    private string Title(int number)
    {
        if (number == Wardrobe.BroomSlot) return Motifs[Wardrobe.Broom] + (broomEnabled ? "" : " (inaktiv)");
        if (number == Settings.MaxSantas) return Motifs[5] + (sleighEnabled ? "" : " (inaktiv)");
        return $"{number + 1:00}   {Motifs[Result.Motif(number, group, true)]}" + (number < activeCount && Wardrobe.Enabled(Result.Motif(number, group, true), group) ? "" : " (inaktiv)");
    }

    private void UpdateSlot(FigureSlot slot)
    {
        int n = Number;
        Result = Result.Update(n, slot);
        string title = Title(n);
        if (!Equals(figure.Items[n], title)) figure.Items[n] = title;
        preview.Invalidate();
    }

    private void Change(Costume value) => UpdateSlot(Slot.Dress(Index, value));

    private void Populate()
    {
        controls.AutoScrollPosition = Point.Empty;
        controls.SuspendLayout();
        while (controls.Controls.Count > 0) controls.Controls[0].Dispose();
        void LabelFor(string title) => controls.Controls.Add(new Label { Text = title, AutoSize = true });
        void Slider(string title, int value, int min, Func<int, Costume> update, int max = 200)
        {
            var label = new Label { AutoSize = true };
            var bar = new TrackBar { Width = 290, Minimum = min, Maximum = max, TickStyle = TickStyle.None,
                AutoSize = false, Height = 22, Value = Math.Clamp(value, min, max) };
            string Caption() => min < 0 ? $"{title}   {bar.Value:+0;-0;0} %" : $"{title}   {bar.Value} %";
            label.Text = Caption();
            bar.ValueChanged += (_, _) => { label.Text = Caption(); Change(update(bar.Value)); };
            controls.Controls.Add(label);
            controls.Controls.Add(bar);
        }
        void Choice(string title, ComboBox box, int value, Func<int, Costume> update)
        {
            LabelFor(title);
            box.SelectedIndex = Math.Clamp(value, 0, box.Items.Count - 1);
            box.SelectedIndexChanged += (_, _) => Change(update(box.SelectedIndex));
            controls.Controls.Add(box);
        }
        void ColorButton(Func<int> read, Func<int, Costume> update)
        {
            var pick = new Button { Width = 290, Height = 30, Text = "Eigene Farbe wählen …" };
            void RefreshColor()
            {
                pick.BackColor = Color.FromArgb(read());
                pick.ForeColor = pick.BackColor.GetBrightness() < .5f ? Color.White : Color.Black;
            }
            RefreshColor();
            pick.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = pick.BackColor, FullOpen = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                Change(update(dialog.Color.ToArgb()));
                RefreshColor();
            };
            controls.Controls.Add(pick);
        }
        void Palette(string title, int mode, Func<int, Costume> setMode, Func<int> read, Func<int, Costume> update)
        {
            var box = List("Original", "Eigene Farbe", "Gold · Metallic", "Silber · Metallic");
            Choice(title, box, mode, setMode);
            ColorButton(read, value => { box.SelectedIndex = 1; return update(value); });
        }
        var c = Current;
        if (section.SelectedIndex == 0)
        {
            if (Number < Settings.MaxSantas)
            {
                LabelFor("Motiv");
                int[] ids = { -1, 0, 2, Wardrobe.Witch, Wardrobe.Bunny };
                var motif = List(ids.Select(id => id == -1 ? $"Vorgabe · {Motifs[Wardrobe.DefaultMotif(Number, group)]}" : Motifs[id]).ToArray());
                motif.SelectedIndex = Math.Max(0, Array.IndexOf(ids, Wardrobe.TypeOf(Slot.Motif)));
                motif.SelectedIndexChanged += (_, _) =>
                {
                    if (motif.SelectedIndex < 0) return;
                    UpdateSlot(Slot with { Motif = ids[motif.SelectedIndex] });
                    Populate();
                };
                controls.Controls.Add(motif);
                if (!Wardrobe.Enabled(Index, group)) LabelFor("Dieser Typ ist unter „Figuren“ abgewählt.");
                var props = List("Ohne", "Lolli", "Blumenstrauß", "Geschenk", "Kranz", "Hasenkopf · Pink");
                if (Index < 2) props.Items.Add("Sack");
                Choice("Hand-Accessoire", props, c.Hand(Index), v => Current with { Accessory = v });
            }
            LabelFor("Größe auf dem Desktop");
            var size = List($"Vorgabe · {defaultSize} %");
            for (int n = 10; n <= Settings.MaxSantaPercent; n += 10) size.Items.Add($"{n} %");
            size.SelectedIndex = Math.Clamp(Slot.Percent / 10, 0, size.Items.Count - 1);
            size.SelectedIndexChanged += (_, _) => UpdateSlot(Slot with { Percent = size.SelectedIndex * 10 });
            controls.Controls.Add(size);
            if (Index is >= 2 and <= 4)
            {
                LabelFor("Name auf der Mütze");
                var name = new TextBox { Width = 290, MaxLength = 32, Text = Slot.Name ?? "",
                    PlaceholderText = "Leer lassen für die Namensliste" };
                name.TextChanged += (_, _) => UpdateSlot(Slot with { Name = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim() });
                controls.Controls.Add(name);
            }
            controls.Controls.Add(new Label { Width = 288, Height = 115, Padding = new Padding(0, 12, 0, 0),
                Text = "Die Vorschau zeigt die relative Größe. Zum Anpassen von Farben und Proportionen oben den Bereich wechseln. Dort wird die Figur vergrößert dargestellt." });
        }
        else if (section.SelectedIndex == 1)
        {
            var tones = List("Original", "Hell", "Mittel", "Braun", "Dunkel");
            if (Index >= 2) tones.Items.Add("Dunkelbraun");
            int natural = SantaArt.Textures.NaturalTone(Index, c.Skin);
            Choice("Hautton", tones, c.Skin, v => Current with
            {
                Skin = v, HairTone = Current.HairTone == 0 ? natural : Current.HairTone
            });
            var styles = Witch || Index is Wardrobe.Bunny or 0 or 1 or 3 ? List("Original", "Schmal", "Voluminös") :
                List("Original", "Kurz", "Voluminös", "Seitenzopf");
            Choice("Frisur", styles, c.HairStyle, v => Current with { HairStyle = v });
            var colors = List("Schwarz", "Braun", "Blond", "Kupfer", "Silbergrau", "Eigene Farbe");
            Choice(Index < 2 ? "Haar- und Bartfarbe" : "Haarfarbe", colors,
                (c.HairTone == 0 ? natural : c.HairTone) - 1, v => Current with { HairTone = v + 1 });
            ColorButton(() => Current.HairColor, value =>
            {
                colors.SelectedIndex = 5;
                return Current with { HairColor = value };
            });
            var hat = new CheckBox { Text = Index == Wardrobe.Bunny ? "Hasenohren anzeigen" : Witch ? "Hexenhut anzeigen" : "Mütze anzeigen", Checked = c.Hat, AutoSize = true };
            hat.CheckedChanged += (_, _) => Change(Current with { Hat = hat.Checked });
            controls.Controls.Add(hat);
            int mode = c.HatMode < 0 ? (Index >= 5 ? 0 : c.ClothMode) : c.HatMode;
            int color = c.HatMode < 0 ? c.ClothColor : c.HatColor;
            Palette(Index == Wardrobe.Bunny ? "Ohrenfarbe" : Witch ? "Hutfarbe" : "Mützenfarbe", mode, v => Current with { HatMode = v, HatColor = Current.HatMode < 0 ? color : Current.HatColor },
                () => Current.HatMode < 0 ? color : Current.HatColor, v => Current with { HatMode = 1, HatColor = v });
        }
        else if (section.SelectedIndex == 3)
        {
            if (Index != 5)
            {
                Slider("Beinlänge", c.Legs, 80, v => Current with { Legs = v });
                Slider("Beindicke", c.Thickness, 60, v => Current with { Thickness = v });
                if (Index == Wardrobe.Broom || c.Footwear(Index) != 2)
                    Slider("Stiefelschaft", c.Boot - 100, -100, v => Current with { Boot = v + 100 }, 100);
                if (Index >= 2) Slider("Absatzhöhe", c.Heel, 55, v => Current with { Heel = v });
            }
            Slider(Index < 2 ? "Brustbreite" : "Breite der Oberweite", c.Chest, 75, v => Current with { Chest = v });
            if (Index >= 2)
            {
                Slider("Volumen der Oberweite", c.ChestVolume, 50, v => Current with { ChestVolume = v });
                // In gespeicherten Outfits entspricht 100 der neutralen Höhe.
                Slider("Höhe der Oberweite", c.ChestHeight - 100, -100, v => Current with { ChestHeight = v + 100 }, 100);
            }
        }
        else
        {
            if (Number < Settings.MaxSantas)
            {
                var shoes = List("Kurzer Stiefel", "Langer Stiefel");
                if (Index >= 2) shoes.Items.Add("High Heel");
                Choice("Schuhtyp", shoes, c.Footwear(Index), v => Current with { Shoe = v });
            }
            if (Index >= 2 && Index != Wardrobe.Bunny)
                Choice("Kleidung", List(Witch ? "Hexenkleid" : "Festkleid", "Dessous · Corsage und Shorts"), c.Corset ? 1 : 0,
                    v => Current with { Corset = v == 1 });
            Palette("Kleidungsfarbe", c.ClothMode, v => Current with
            {
                ClothMode = v,
                HatMode = Current.HatMode < 0 ? (Index >= 5 ? 0 : Current.ClothMode) : Current.HatMode,
                HatColor = Current.HatMode < 0 ? Current.ClothColor : Current.HatColor
            }, () => Current.ClothColor, v => Current with { ClothColor = v, HatMode = Current.HatMode < 0 ? (Index >= 5 ? 0 : Current.ClothMode) : Current.HatMode,
                    HatColor = Current.HatMode < 0 ? Current.ClothColor : Current.HatColor });
            Choice("Stoff", List("Original", "Matt", "Glänzend"), c.Fabric, v => Current with { Fabric = v });
            if (Index != 5) Palette("Schuhfarbe", c.BootMode, v => Current with { BootMode = v },
                () => Current.BootColor, v => Current with { BootColor = v });
        }
        if (section.SelectedIndex == 2 && (Index is >= 2 and <= 4 || Witch || Index == Wardrobe.Bunny))
        {
            var socks = List("Original", "Einfarbig", "Ohne Strümpfe");
            Choice("Strümpfe", socks, c.Stockings, v => Current with { Stockings = v });
            var color = new Button { Text = "Farbe wählen …", Width = 290, Height = 32 };
            void Swatch()
            {
                color.BackColor = Color.FromArgb(Current.Tint);
                color.ForeColor = color.BackColor.GetBrightness() < .5f ? Color.White : Color.Black;
            }
            Swatch();
            color.Click += (_, _) =>
            {
                using var dialog = new ColorDialog { Color = color.BackColor, FullOpen = true };
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                socks.SelectedIndex = 1;
                Change(Current with { Tint = dialog.Color.ToArgb() });
                Swatch();
            };
            controls.Controls.Add(color);
        }
        controls.ResumeLayout(true);
        preview.Invalidate();
    }

    private void PaintFigure(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        int w = preview.Width, h = preview.Height;
        if (w < 1 || h < 1) return;
        using var bg = new LinearGradientBrush(preview.ClientRectangle, Color.FromArgb(62, 86, 108), Color.FromArgb(18, 30, 48), 90f);
        g.FillRectangle(bg, preview.ClientRectangle);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int style = Math.Max(0, Index - 2);
        var pose = new SantaArt.Pose { Phase = time * 5, Time = time, Walk = 1, Style = style, Gift = Index == 1,
            Name = Result.Name(Number, group, names), Outfit = Current, Textures = textures };
        if (Index == Wardrobe.Broom)
        {
            float k = Math.Min(w / SantaArt.BroomSize.Width, h / SantaArt.BroomSize.Height)
                * (section.SelectedIndex == 0 ? Result.Size(Number, defaultSize) / (float)Settings.MaxSantaPercent : 1f);
            g.TranslateTransform(w / 2f, h / 2f + MathF.Sin(time * 1.25f) * 14);
            g.RotateTransform(MathF.Cos(time * 1.25f) * 5);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-SantaArt.BroomSize.Width / 2, -SantaArt.BroomSize.Height / 2);
            SantaArt.DrawBroom(g, pose);
            return;
        }
        bool driver = Index == 5;
        float scale = Math.Min(w / (driver ? 392f : 110f), h / (driver ? 150f : 170f));
        if (section.SelectedIndex == 0)
            scale *= Result.Size(Number, defaultSize) / (float)Settings.MaxSantaPercent;
        g.TranslateTransform(w / 2f, h / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(driver ? -196 : -55, driver ? -75 : -39);
        if (driver) SantaArt.DrawSleigh(g, pose);
        else if (Index < 2) SantaArt.DrawWalker(g, pose);
        else SantaArt.DrawWoman(g, pose);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { clock.Dispose(); textures.Dispose(); }
        base.Dispose(disposing);
    }
}
