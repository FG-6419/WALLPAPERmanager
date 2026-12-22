using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed partial class CostumeEditor : Form
{
    public Wardrobe Result { get; private set; }
    private static readonly string[] Motifs = { "Weihnachtsmann", "Weihnachtsmann", "Weihnachtsfrau", "Weihnachtsfrau", "Weihnachtsfrau", "Schlittenfahrerin", "Hexe", "Hexe auf dem Besen", "Bunny", "Krankenschwester", "Catwoman", "Stewardess", "Waitress", "Piratin", "Policewoman", "Cybergirl" };
    private readonly ComboBox figure = List();
    private readonly SantaFigures group;
    private readonly int defaultSize;
    private readonly int activeCount;
    private readonly SpecialScenes specials;
    private readonly bool sleighEnabled, broomEnabled, cannonEnabled;
    private readonly FlowLayoutPanel controls = new() { Dock = DockStyle.Right, Width = 342, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(12) };
    private readonly PictureBox preview = new() { Dock = DockStyle.Fill };
    private readonly SantaArt.Textures textures = new();
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 15 };
    private readonly string[] names;
    private readonly ComboBox section = List("Figur und Größe", "Aussehen", "Kleidung und Schuhe", "Proportionen", "Bewegung und Verhalten", "Vorlagenbibliothek");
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

    public CostumeEditor(Wardrobe initial, string text, SantaFigures defaults, int count, int size, bool sleigh, bool broom, bool cannon, SpecialScenes scenes)
    {
        Result = initial;
        group = defaults;
        activeCount = count;
        defaultSize = Settings.SantaPercent(size);
        sleighEnabled = sleigh;
        broomEnabled = broom;
        cannonEnabled = cannon;
        specials = scenes;
        for (int n = 0; n <= SpecialScenes.LastSlot; n++) figure.Items.Add(Title(n));
        figure.MaxDropDownItems = 12;
        figure.IntegralHeight = false;
        figure.DropDownHeight = 340;
        names = text.Split(new[] { ',', ';' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        Text = "Figuren bearbeiten";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize = new Size(Math.Min(1170, area.Width - 40), Math.Min(790, area.Height - 55));
        MinimumSize = new Size(900, 600);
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
            RefreshGallery();
            for (int i = 0; i < figure.Items.Count; i++)
                if (i != Number && !Equals(figure.Items[i], Title(i))) figure.Items[i] = Title(i);
            preview.Invalidate();
        };
        var pause = new Button { Text = "Pause", AutoSize = true };
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        pause.Click += (_, _) => { elapsed.Restart(); clock.Enabled = !clock.Enabled; pause.Text = clock.Enabled ? "Pause" : "Abspielen"; };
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
        section.SelectedIndexChanged += (_, _) => { Populate(); preview.Invalidate(); };

        top.Controls.Add(new Label { AutoSize = true, Text = "Alle Desktops", Padding = new Padding(8, 4, 0, 0) });
        Controls.AddRange(new Control[] { preview, top, Gallery(), controls, bottom });
        preview.Paint += PaintFigure;
        figure.SelectedIndexChanged += (_, _) =>
        {
            if (Number >= Settings.MaxSantas && section.SelectedIndex == 4) section.SelectedIndex = 0;
            Highlight();
            Populate();
        };
        figure.SelectedIndex = 0;
        clock.Tick += (_, _) =>
        {
            time += Math.Min(.1f, (float)elapsed.Elapsed.TotalSeconds);
            elapsed.Restart();
            preview.Invalidate();
        };
        clock.Start();
    }

    private string Title(int number)
    {
        if (number > Wardrobe.CannonSlot) return SpecialScenes.Items[number - Wardrobe.CannonSlot - 1].Title + (specials.Active(number) ? "" : " (inaktiv)");
        if (number == Wardrobe.CannonSlot) return "Piratin auf Kanonenkugel" + (cannonEnabled ? "" : " (inaktiv)");
        if (number == Wardrobe.BroomSlot) return Motifs[Wardrobe.Broom] + (broomEnabled ? "" : " (inaktiv)");
        if (number == Settings.MaxSantas) return Motifs[5] + (sleighEnabled ? "" : " (inaktiv)");
        return $"{number + 1:00}   {Motifs[Result.Motif(number, group, true)]}" + (number < activeCount && Wardrobe.Enabled(Result.Motif(number, group, true), group) ? "" : " (inaktiv)");
    }

    private void UpdateSlot(FigureSlot slot)
    {
        int n = Number;
        Result = Result.Update(n, slot);
        dirty.Add(n);
        // Beim Ziehen eines Reglers zuerst die große Vorschau aktualisieren.
        galleryClock.Stop();
        galleryClock.Start();
        string title = Title(n);
        if (!Equals(figure.Items[n], title)) figure.Items[n] = title;
        preview.Invalidate();
    }

    private void Change(Costume value) => UpdateSlot(Slot.Dress(Index, value));

    private float actionStart;

    private void Movement()
    {
        FigureMotion CurrentMotion() => Slot.Motion ?? FigureMotion.Default;
        void Set(FigureMotion m) => UpdateSlot(Slot with { Motion = m });
        void Select(string title, string[] options, int index, Action<int> change)
        {
            var box = List(options);
            box.SelectedIndex = Math.Clamp(index,0,options.Length-1);
            box.SelectedIndexChanged += (_,_) => change(box.SelectedIndex);
            controls.Controls.Add(new Label { Text = title, AutoSize = true });
            controls.Controls.Add(box);
        }
        void Range(int min, int max, int value, Func<int,string> caption, Action<int> change)
        {
            var bar = new TrackBar { Width = 290, Minimum = min, Maximum = max, TickStyle = TickStyle.None,
                AutoSize = false, Height = 22, Value = Math.Clamp(value,min,max) };
            var label = new Label { Text = caption(bar.Value), AutoSize = true };
            bar.ValueChanged += (_,_) => { label.Text = caption(bar.Value); change(bar.Value); };
            controls.Controls.AddRange(new Control[]{ label, bar });
        }
        var m = CurrentMotion();
        Range(10,300,Slot.SpeedPercent == 0 ? 100 : Slot.SpeedPercent, v => $"Laufgeschwindigkeit   {v} %",
            v => UpdateSlot(Slot with { SpeedPercent = v }));
        Range(50,160,m.Stride,v => $"Schrittlänge   {v} %",v => Set(CurrentMotion() with { Stride = v }));
        Select("Gangart", new[] { "Normal", "Schlendern", "Marschieren", "Hüpfen" }, (int)m.Gait,
            v => Set(CurrentMotion() with { Gait = (Gait)v }));
        Select("Laufbereich", new[] { "Ganzer Desktop", "Unteres Drittel", "Mittleres Drittel", "Oberes Drittel",
            "Linke Hälfte", "Rechte Hälfte", "Am unteren Rand" }, (int)m.Zone, v => Set(CurrentMotion() with { Zone = (WalkZone)v }));
        Range(-1,60,m.RestSeconds,v => v switch { -1 => "Standzeit   Zufällig (1,5–5 s)", 0 => "Standzeit   Ohne Pause",
            _ => $"Standzeit   {v} s" },v => Set(CurrentMotion() with { RestSeconds = v }));
        Select("Aktion beim Stehenbleiben", new[] { "Zufällig", "Stillstehen", "Winken", "Drehen", "Springen", "Tanzen", "Luftküsse" },
            (int)m.Action, v => { actionStart = time; Set(CurrentMotion() with { Action = (Gesture)v }); });
        var greet = new CheckBox { Text = "Bei Begegnungen grüßen", Checked = m.Greet, AutoSize = true };
        greet.CheckedChanged += (_,_) => Set(CurrentMotion() with { Greet = greet.Checked });
        controls.Controls.Add(greet);
        controls.Controls.Add(new Label { Width = 284, Height = 60,
            Text = "Die Vorschau wechselt zwischen Aktion und Gangart. Für Begegnungen müssen beide Figuren das Grüßen erlauben." });
        actionStart = time;
    }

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
            string Caption() => max == 1000 ? $"{title}   {bar.Value / 10f:0.0} %" : min < 0 ? $"{title}   {bar.Value:+0;-0;0} %" : $"{title}   {bar.Value} %";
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
        for (int i = 0; i <= section.SelectedIndex; i++) Header(i);
        if (section.SelectedIndex == 0)
        {
            if (Number < Settings.MaxSantas)
            {
                LabelFor("Motiv");
                int[] ids = { -1, 0, 2, Wardrobe.Witch, Wardrobe.Bunny, Wardrobe.Nurse, Wardrobe.Cat, Wardrobe.Stewardess, Wardrobe.Waitress, Wardrobe.Pirate, Wardrobe.Police, Wardrobe.Cyber };
                var motif = List(ids.Select(id => id == -1 ? $"Vorgabe · {Motifs[Wardrobe.DefaultMotif(Number, group)]}" : Motifs[id]).ToArray());
                motif.SelectedIndex = Math.Max(0, Array.IndexOf(ids, Wardrobe.TypeOf(Slot.Motif)));
                motif.SelectedIndexChanged += (_, _) =>
                {
                    if (motif.SelectedIndex < 0) return;
                    UpdateSlot(Slot with { Motif = ids[motif.SelectedIndex] });
                    Populate();
                };
                controls.Controls.Add(motif);
            }
            if (Number < Settings.MaxSantas || Number > Wardrobe.CannonSlot)
            {
                if (Index == Wardrobe.Nurse)
                {
                    var variant = List("Rosa · Klassisch", "Blond · Blaues Make-up", "Klinik · Brille und Stethoskop");
                    Choice("Unterfigur", variant, c.Clinic ? 2 : c.BlueNurse ? 1 : 0,
                        v => Current with { BlueNurse = v == 1, Clinic = v == 2 });
                }
                else if (Index == Wardrobe.Stewardess)
                {
                    Choice("Unterfigur", List("Marineblau · Blond", "Bordeaux · Brünett"), c.Burgundy ? 1 : 0,
                        v => Current with { Burgundy = v == 1 });
                }
                if (Number < Settings.MaxSantas && !Wardrobe.Enabled(Index, group)) LabelFor("Dieser Typ ist unter „Figuren“ abgewählt.");
            }
            if (Number < Settings.MaxSantas || Number >= Wardrobe.CannonSlot)
            {
                string[] items = { "Ohne", "Lolli", "Blumenstrauß", "Geschenk", "Kranz", "Hasenkopf · Pink", "Sack",
                    "Tablett · Bier", "Tablett · Burger und Pommes", "Tablett · Kaffee und Kuchen",
                    "Spritze", "Stethoskop", "Irrigator", "Entersäbel", "Schlagstock", "Handschellen",
                    "Energieklinge", "Holo-Projektor", "Cyberhelm" };
                var allowed = Enumerable.Range(0, items.Length).Where(i => Costume.SupportsItem(Index, i)).ToArray();
                Choice("Hand-Accessoire", List(allowed.Select(i => items[i]).ToArray()),
                    Array.IndexOf(allowed, c.Hand(Index)), v => Current with { Accessory = allowed[v] });
            }
            LabelFor("Größe auf dem Desktop");
            var size = List($"Vorgabe · {defaultSize} %");
            for (int n = 10; n <= Settings.MaxSantaPercent; n += 10) size.Items.Add($"{n} %");
            size.SelectedIndex = Math.Clamp(Slot.Percent / 10, 0, size.Items.Count - 1);
            size.SelectedIndexChanged += (_, _) => UpdateSlot(Slot with { Percent = size.SelectedIndex * 10 });
            controls.Controls.Add(size);
            if (Number >= Settings.MaxSantas)
            {
                LabelFor("Geschwindigkeit");
                var speed = List($"Vorgabe · {specials.Speed} %");
                for (int n = 10; n <= 300; n += 10) speed.Items.Add($"{n} %");
                int original = Slot.SpeedPercent;
                if (original % 10 != 0) speed.Items.Add($"{original} %");
                speed.SelectedIndex = original % 10 != 0 ? 31 : Math.Clamp(original / 10, 0, 30);
                speed.SelectedIndexChanged += (_, _) => UpdateSlot(Slot with { SpeedPercent = speed.SelectedIndex == 31 ? original : speed.SelectedIndex * 10 });
                controls.Controls.Add(speed);
            }
            if (Index is >= 2 and <= 4)
            {
                LabelFor("Name auf der Mütze");
                var name = new TextBox { Width = 290, MaxLength = 32, Text = Slot.Name ?? "",
                    PlaceholderText = "Leer lassen für die Namensliste" };
                name.TextChanged += (_, _) => UpdateSlot(Slot with { Name = string.IsNullOrWhiteSpace(name.Text) ? null : name.Text.Trim() });
                controls.Controls.Add(name);
            }
            LabelFor("Die Größe gilt auf dem Desktop.");
        }
        else if (section.SelectedIndex == 1)
        {
            var tones = List("Original", "Hell", "Mittel", "Braun", "Dunkel");
            if (Index >= 2) tones.Items.Add("Dunkelbraun");
            int natural = SantaArt.Textures.OutfitTone(Index, c);
            Choice("Hautton", tones, c.Skin, v => Current with
            {
                Skin = v, HairTone = Current.HairTone == 0 ? natural : Current.HairTone
            });
            var styles = Witch || Index >= Wardrobe.Bunny || Index is 0 or 1 or 3 ? List("Original", "Schmal", "Voluminös") :
                List("Original", "Kurz", "Voluminös", "Seitenzopf");
            Choice("Frisur", styles, c.HairStyle, v => Current with { HairStyle = v });
            var colors = List("Schwarz", "Braun", "Blond", "Kupfer", "Silbergrau", "Eigene Farbe", "Türkis", "Rosa");
            Choice(Index < 2 ? "Haar- und Bartfarbe" : "Haarfarbe", colors,
                (c.HairTone == 0 ? natural : c.HairTone) - 1, v => Current with { HairTone = v + 1 });
            ColorButton(() => Current.HairColor, value =>
            {
                colors.SelectedIndex = 5;
                return Current with { HairColor = value };
            });
            if (Index != Wardrobe.Cyber)
            {
            var hat = new CheckBox { Text = Index == Wardrobe.Pirate ? "Dreispitz anzeigen" : Index == Wardrobe.Waitress ? "Haarreif anzeigen" : Index == Wardrobe.Nurse ? "Haube anzeigen" : Index == Wardrobe.Cat ? "Katzenohren anzeigen" : Index == Wardrobe.Bunny ? "Hasenohren anzeigen" : Witch ? "Hexenhut anzeigen" : "Mütze anzeigen", Checked = c.Hat, AutoSize = true };
            hat.CheckedChanged += (_, _) => Change(Current with { Hat = hat.Checked });
            controls.Controls.Add(hat);
            int mode = c.HatMode < 0 ? (Index >= 5 ? 0 : c.ClothMode) : c.HatMode;
            int color = c.HatMode < 0 ? c.ClothColor : c.HatColor;
            Palette(Index == Wardrobe.Pirate ? "Dreispitzfarbe" : Index == Wardrobe.Waitress ? "Haarreiffarbe" : Index == Wardrobe.Nurse ? "Haubenfarbe" : Index is Wardrobe.Bunny or Wardrobe.Cat ? "Ohrenfarbe" : Witch ? "Hutfarbe" : "Mützenfarbe", mode, v => Current with { HatMode = v, HatColor = Current.HatMode < 0 ? color : Current.HatColor },
                () => Current.HatMode < 0 ? color : Current.HatColor, v => Current with { HatMode = 1, HatColor = v });
            }
        }
        else if (section.SelectedIndex == 3)
        {
            if (Index != 5)
            {
                Slider("Beinversatz X", c.LegOffset, -Costume.MaxLegOffset, v => Current with { LegOffset = v }, Costume.MaxLegOffset);
                if (Index != Wardrobe.Broom)
                    Slider("Beinabstand", c.LegSpacing, -20, v => Current with { LegSpacing = v }, 20);
                Slider("Beinlänge", c.Legs, 80, v => Current with { Legs = v });
                Slider("Beindicke", c.Thickness, 60, v => Current with { Thickness = v });
                if (Index == Wardrobe.Broom || Index < 2)
                    Slider("Stiefelschaft", c.Boot - 100, -100, v => Current with { Boot = v + 100 }, 100);
                if (Index == Wardrobe.Broom) Slider("Absatzhöhe", c.Heel, 55, v => Current with { Heel = v }, 300);
            }
            Slider("Taille", c.Waist, 60, v => Current with { Waist = v });
            Slider("Hüftbreite", c.Hips, 60, v => Current with { Hips = v });
            Slider("Schulterbreite", c.Shoulders, 60, v => Current with { Shoulders = v });
            Slider("Armlänge", c.Arms, 60, v => Current with { Arms = v });
            if (Index < 2) Slider("Brustbreite", c.Chest, 75, v => Current with { Chest = v });
            else
            {
                Slider("Breite der Oberweite", c.Chest - 100, -100, v => Current with { Chest = v + 100 }, 300);
                Slider("Volumen der Oberweite", c.ChestVolume - 100, -100, v => Current with { ChestVolume = v + 100 }, 300);
                Slider("Höhe der Oberweite", c.ChestHeight - 100, -100, v => Current with { ChestHeight = v + 100 }, 300);
            }
        }
        else if (section.SelectedIndex == 5) Library();
        else if (section.SelectedIndex == 4) Movement();
        else if (section.SelectedIndex == 2)
        {
            if (Number < Settings.MaxSantas || Number >= Wardrobe.CannonSlot)
            {
                if (Index < 2)
                    Choice("Schuhtyp", List("Kurzer Stiefel", "Langer Stiefel"), c.Footwear(Index), v => Current with { Shoe = v });
                else
                {
                    bool skating = Index == Wardrobe.Waitress && Number > Wardrobe.CannonSlot;
                    var shoes = skating ? List("Rollschuhe mit Schaft", "Rollschuhe") : List("Stiefel", "High Heels");
                    Choice("Schuhtyp", shoes, c.Boots(Index) ? 0 : 1, v => Current with
                    {
                        Shoe = v == 0 ? 1 : 2, HeelType = Current.HeelKind(Index),
                        BootLength = Current.ShaftLength(Index)
                    });
                    if (!skating) Choice("Absatztyp", List("Normal", "Stiletto", "Plateau"), c.HeelKind(Index),
                        v => Current with { HeelType = v });
                    Slider(skating ? "Schaftlänge" : "Stiefellänge", c.ShaftLength(Index), 0,
                        v => Current with { BootLength = v, HeelType = Current.HeelKind(Index) }, 100);
                    var shaft = controls.Controls[controls.Controls.Count - 1];
                    var caption = controls.Controls[controls.Controls.Count - 2];
                    void UpdateShaft() => shaft.Enabled = caption.Enabled = shoes.SelectedIndex == 0;
                    shoes.SelectedIndexChanged += (_, _) => UpdateShaft();
                    UpdateShaft();
                    if (!skating) Slider("Absatzhöhe", c.Heel, 55, v => Current with { Heel = v }, 300);
                }
            }
            ComboBox? outfit = null;
            bool supportsBikini = Wardrobe.SupportsBikini(Index);
            var interval = new NumericUpDown { Minimum=0, Maximum=3600, Width=130, Value=Math.Clamp(Slot.ChangeSeconds,0,3600) };
            LabelFor("Outfitwechsel in Sekunden (0 = aus)");
            interval.ValueChanged += (_,_) => UpdateSlot(Slot with { ChangeSeconds = (int)interval.Value });
            controls.Controls.Add(interval);
            if (Index == Wardrobe.Cyber)
                Choice("Rüstung", List("Onyx", "Perlmutt", "Neonviolett"), Math.Clamp(c.OutfitStyle,0,2),
                    v => Current with { OutfitStyle = v, TwoPiece=false, Bikini=false });
            else if (Index >= 2)
            {
                outfit = Index == Wardrobe.Police
                    ? List("Langarmhemd", "Poloshirt", "Einsatzweste", "Mit Dekolleté", "Dessous I · Corsage", "Knotenbluse mit Faltenrock", "Dessous II · Zweiteiler")
                    : Index >= Wardrobe.Nurse
                    ? List("Voll bekleidet", "Mit Dekolleté", "Dessous I · Corsage", "Dessous II · Zweiteiler")
                    : Index == Wardrobe.Bunny ? List("Dessous I · Body", "Dessous II · Zweiteiler")
                    : List(Witch ? "Hexenkleid" : "Festkleid", "Dessous I · Corsage", "Dessous II · Zweiteiler");
                int twoPiece = outfit.Items.Count - 1;
                if (supportsBikini) outfit.Items.Add("Bikini");
                int selected = supportsBikini && c.Bikini ? twoPiece + 1 : c.TwoPiece ? twoPiece :
                    Index >= Wardrobe.Nurse ? c.OutfitStyle : Index != Wardrobe.Bunny && c.Corset ? 1 : 0;
                Choice("Kleidung", outfit, selected, v => Current with
                {
                    Bikini = v > twoPiece, TwoPiece = v == twoPiece,
                    OutfitStyle = Index >= Wardrobe.Nurse ? Math.Min(twoPiece - 1, v) : Current.OutfitStyle,
                    Corset = Index < Wardrobe.Bunny ? v != 0 : Current.Corset,
                    OutfitBlend = supportsBikini ? Current.BlendPercent() : null
                });
            }
            Palette("Kleidungsfarbe", c.ClothMode, v => Current with
            {
                ClothMode = v,
                HatMode = Current.HatMode < 0 ? (Index >= 5 ? 0 : Current.ClothMode) : Current.HatMode,
                HatColor = Current.HatMode < 0 ? Current.ClothColor : Current.HatColor
            }, () => Current.ClothColor, v => Current with { ClothColor = v, HatMode = Current.HatMode < 0 ? (Index >= 5 ? 0 : Current.ClothMode) : Current.HatMode,
                    HatColor = Current.HatMode < 0 ? Current.ClothColor : Current.HatColor });
            Choice("Stoff", List("Original", "Matt", "Glänzend", "Leder", "Latex", "Samt", "Spitze", "Satin", "Metallic"), c.Fabric, v => Current with { Fabric = v });
            var auto = new CheckBox { Text = "Automatisch bei Bewegung überblenden", AutoSize = true, Checked = c.AutoBlend };
            if (Index >= 2 && Index != Wardrobe.Cyber) controls.Controls.Add(auto);
            auto.CheckedChanged += (_, _) =>
            {
                var next = Current with { AutoBlend = auto.Checked };
                Change(auto.Checked && next.FineBlend(Index) == 0 ? next.WithBlend(Index, 1000) : next);
                Populate();
            };
            if (Index >= 2 && Index != Wardrobe.Cyber && c.AutoBlend && SantaArt.Textures.CanBlend(Index, c))
                Slider("Überblendgeschwindigkeit", c.BlendSpeed, 10, v => Current with { BlendSpeed = v }, 300);
            if (Index != Wardrobe.Cyber) Slider(c.AutoBlend ? "Maximale Transparenz" : "Transparenz der Kleidung", c.FineBlend(Index), 0,
                v => Current.WithBlend(Index, v), 1000);
            if (outfit != null)
            {
                var hint = new Label { Width = 285, Height = 25 };
                var slider = controls.Controls[controls.Controls.Count - 1];
                void UpdateHint()
                {
                    if (supportsBikini)
                    {
                        auto.Enabled = slider.Enabled = !Current.Bikini;
                        hint.Text = Current.Bikini ? "Bikini ist bereits ausgewählt." :
                            Current.TwoPiece ? "100 % zeigt den Bikini." : "50 % Dessous II · 100 % Bikini";
                        return;
                    }
                    bool blend = SantaArt.Textures.CanBlend(Index, Current);
                    auto.Enabled = slider.Enabled = blend;
                    hint.Text = blend ? "100 % zeigt Dessous II." : "Dessous II ist bereits ausgewählt.";
                }
                outfit.SelectedIndexChanged += (_, _) => UpdateHint();
                UpdateHint();
                controls.Controls.Add(hint);
            }
            if (Index != 5)
            {
                var metallic = new CheckBox { Text = "Metallic für Schuhe", AutoSize = true, Checked = c.MetallicShoes() };
                var shoes = List("Original", "Eigene Farbe", "Gold", "Silber");
                Choice("Schuhfarbe", shoes, c.BootMode, v => Current with { BootMode = v, BootMetallic = metallic.Checked });
                ColorButton(() => Current.BootColor, color =>
                {
                    shoes.SelectedIndex = 1;
                    return Current with { BootColor = color };
                });
                metallic.CheckedChanged += (_, _) => Change(Current with { BootMetallic = metallic.Checked });
                controls.Controls.Add(metallic);
            }
        }
        if (section.SelectedIndex == 2 && (Index is >= 2 and <= 4 || Witch || Index >= Wardrobe.Bunny))
        {
            var socks = List("Original", "Einfarbig", "Ohne Strümpfe", "Netzstrümpfe", "Strümpfe mit Strapsen", "Strumpfhose");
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
                if (socks.SelectedIndex < 3) socks.SelectedIndex = 1;
                Change(Current with { Tint = dialog.Color.ToArgb() });
                Swatch();
            };
            controls.Controls.Add(color);
        }
        for (int i = section.SelectedIndex + 1; i < section.Items.Count; i++) Header(i);
        controls.ResumeLayout(true);
        preview.Invalidate();
    }

    private void PaintFigure(object? sender, PaintEventArgs e)
    {
        DrawFigure(e.Graphics, preview.Width, preview.Height, Number, textures, time);
    }

    private void DrawFigure(Graphics g, int w, int h, int number, SantaArt.Textures cache, float phase)
    {
        int id = Result.Motif(number, group, true);
        if (w < 1 || h < 1) return;
        using var bg = new LinearGradientBrush(new Rectangle(0,0,w,h), Color.FromArgb(62, 86, 108), Color.FromArgb(18, 30, 48), 90f);
        g.FillRectangle(bg, new Rectangle(0,0,w,h));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int style = Math.Max(0, id - 2);
        float motion = phase * Result.Slot(number).SpeedFactor(number < Settings.MaxSantas ? 100 : specials.Speed);
        var pose = new SantaArt.Pose { Phase = motion * 5, Time = motion, Walk = 1, Style = style, Gift = id == 1,
            Name = Result.Name(number, group, names), Outfit = Result.Outfit(number, id).AtTime(id, phase), Textures = cache };
        if (number > Wardrobe.CannonSlot)
        {
            float k = Math.Min(w / SantaArt.SpecialSize.Width, h / SantaArt.SpecialSize.Height);
            g.TranslateTransform(w / 2f, h / 2f);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-SantaArt.SpecialSize.Width / 2, -SantaArt.SpecialSize.Height / 2);
            SantaArt.DrawSpecial(g, pose, id);
            return;
        }
        if (number == Wardrobe.CannonSlot || id == Wardrobe.Broom)
        {
            bool cannon = number == Wardrobe.CannonSlot;
            var bounds = cannon ? SantaArt.CannonSize : SantaArt.BroomSize;
            float k = Math.Min(w / bounds.Width, h / bounds.Height);
            g.TranslateTransform(w / 2f, h / 2f + MathF.Sin(motion * 1.25f) * 9 * k);
            g.RotateTransform(MathF.Cos(motion * 1.25f) * 5);
            g.ScaleTransform(k, k);
            g.TranslateTransform(-bounds.Width / 2, -bounds.Height / 2);
            if (cannon) SantaArt.DrawCannon(g, pose);
            else SantaArt.DrawBroom(g, pose);
            return;
        }
        bool driver = id == 5;
        float scale = Math.Min(w / (driver ? 392f : 110f), h / (driver ? 150f : (135f + Math.Max(0, pose.Extension))));
        g.TranslateTransform(w / 2f, h / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(driver ? -196 : -55, driver ? -75 : -58 + pose.Extension / 2);
        if (driver) { SantaArt.DrawSleigh(g, pose); return; }
        var behavior = Result.Slot(number).Motion ?? FigureMotion.Default;
        pose.Phase = motion * 6.86f * behavior.Pace / behavior.Reach;
        float cycle = Math.Max(0, phase-actionStart);
        bool show = cache == textures && section.SelectedIndex == 4 && behavior.RestSeconds != 0 && cycle % 6 < 3;
        var action = show ? behavior.Action : Gesture.Still;
        if (action == Gesture.Random) action = (Gesture)(1 + ((int)(cycle/6)+1)%6);
        if (show) pose.Walk = 0;
        behavior.Draw(g,pose,id >= 2,action,cycle % 3 / 3);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { clock.Dispose(); textures.Dispose(); galleryClock.Dispose(); section.Dispose(); foreach (var tile in tiles) tile.Image?.Dispose(); }
        base.Dispose(disposing);
    }
}
