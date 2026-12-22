namespace WALLPAPERmanager;

internal sealed class FigureCopyDialog : Form
{
    private readonly CheckedListBox targets = new() { Dock = DockStyle.Fill, CheckOnClick = true, IntegralHeight = false };
    private readonly CheckBox behavior = Option("Bewegung und Verhalten", false);
    private readonly CheckBox speed = Option("Geschwindigkeit");
    private readonly CheckBox size = Option("Größe");
    private readonly CheckBox appearance = Option("Aussehen");
    private readonly CheckBox clothing = Option("Kleidung, Schuhe und Accessoires");
    private readonly CheckBox proportions = Option("Proportionen");
    private readonly CheckBox motif = Option("Laufmotiv ersetzen", false);
    private readonly Button apply = new() { AutoSize = true, Enabled = false };

    public Wardrobe Result { get; private set; }

    private static CheckBox Option(string text, bool selected = true) =>
        new() { Text = text, AutoSize = true, Checked = selected, Margin = new Padding(3, 5, 3, 5) };

    private sealed record Target(int Number, string Caption)
    {
        public override string ToString() => Caption;
    }

    public FigureCopyDialog(Wardrobe initial, int source, SantaFigures group, int count, Func<int, string> title)
    {
        Result = initial;
        Text = "Einstellungen kopieren";
        Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(690, 510);
        MinimumSize = new Size(660, 440);
        Padding = new Padding(12);
        var heading = new Label { Text = $"Kopieren von   {title(source)}", Dock = DockStyle.Top, Height = 35 };
        var choices = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 260, Padding = new Padding(12, 0, 0, 0),
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        var shortcuts = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 42 };
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 45,
            FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(0, 8, 0, 0) };
        var cancel = new Button { AutoSize = true, Text = "Abbrechen", DialogResult = DialogResult.Cancel };
        footer.Controls.AddRange(new Control[] { apply, cancel });
        AcceptButton = apply;
        CancelButton = cancel;
        Controls.AddRange(new Control[] { targets, shortcuts, choices, heading, footer });

        int from = initial.Motif(source, group, true);
        for (int n = 0; n <= SpecialScenes.LastSlot; n++)
            if (n != source) targets.Items.Add(new Target(n, title(n)));
        void Shortcut(string caption, Func<int, bool> match)
        {
            var button = new Button { Text = caption, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
            button.Click += (_, _) =>
            {
                targets.BeginUpdate();
                try
                {
                    for (int i = 0; i < targets.Items.Count; i++)
                        targets.SetItemChecked(i, match(((Target)targets.Items[i]).Number));
                }
                finally { targets.EndUpdate(); }
            };
            shortcuts.Controls.Add(button);
        }
        Shortcut("Aktive Läufer", n => n < count);
        Shortcut("Alle Läufer", n => n < Settings.MaxSantas);
        Shortcut("Gleiches Motiv", n => Wardrobe.TypeOf(initial.Motif(n, group, true)) == Wardrobe.TypeOf(from));
        Shortcut("Keine", _ => false);

        choices.Controls.Add(new Label { Text = "Was übernehmen?", AutoSize = true, Height = 30 });
        behavior.Enabled = source < Settings.MaxSantas;
        choices.Controls.AddRange(new Control[] { size, speed, behavior, appearance, clothing, proportions, motif });
        motif.Visible = source < Settings.MaxSantas;
        choices.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(216, 0), Padding = new Padding(0, 10, 0, 0),
            Text = "Eigene Namen bleiben erhalten. Nur passende Einstellungen werden übertragen. Sonderszenen behalten ihr Motiv.\n\nDie Kopien lassen sich danach einzeln bearbeiten." });

        void RefreshSelection(int changed = -1, bool check = false)
        {
            int total = 0;
            bool walker = false;
            for (int i = 0; i < targets.Items.Count; i++)
            {
                if (!(i == changed ? check : targets.GetItemChecked(i))) continue;
                total++;
                walker |= ((Target)targets.Items[i]).Number < Settings.MaxSantas;
            }
            behavior.Enabled = walker && source < Settings.MaxSantas;
            motif.Enabled = walker && source < Settings.MaxSantas;
            apply.Enabled = total > 0 && (size.Checked || speed.Checked || behavior.Enabled && behavior.Checked || appearance.Checked || clothing.Checked ||
                proportions.Checked || motif.Enabled && motif.Checked);
            apply.Text = total == 0 ? "Kopieren" : $"Auf {total} kopieren";
        }
        targets.ItemCheck += (_, e) => RefreshSelection(e.Index, e.NewValue == CheckState.Checked);
        foreach (var box in choices.Controls.OfType<CheckBox>())
            box.CheckedChanged += (_, _) => RefreshSelection();
        RefreshSelection();

        apply.Click += (_, _) =>
        {
            var original = initial.Outfit(source, from);
            foreach (Target target in targets.CheckedItems)
            {
                int n = target.Number;
                var slot = initial.Slot(n);
                bool replace = motif.Checked && source < Settings.MaxSantas && n < Settings.MaxSantas;
                int to = replace ? from : initial.Motif(n, group, true);
                if (replace) slot = slot with { Motif = from };
                if (behavior.Checked && n < Settings.MaxSantas) slot = slot with { Motion = initial.Slot(source).Motion };
                if (speed.Checked) slot = slot with { SpeedPercent = initial.Slot(source).SpeedPercent };
                if (clothing.Checked) slot = slot with { ChangeSeconds = initial.Slot(source).ChangeSeconds };
                if (size.Checked) slot = slot with { Percent = initial.Slot(source).Percent };
                if (appearance.Checked || clothing.Checked || proportions.Checked)
                    slot = slot.Dress(to, Transfer(original, from, initial.Outfit(n, to), to));
                Result = Result.Update(n, slot);
            }
            DialogResult = DialogResult.OK;
        };
    }

    private Costume Transfer(Costume src, int from, Costume dst, int to)
    {
        bool legs = from != Wardrobe.DriverIndex && to != Wardrobe.DriverIndex;
        bool women = from >= 2 && to >= 2;
        // Ältere Outfits leiten die Mützenfarbe von der Kleidung ab. Bei einer
        // Teilkopie den sichtbaren Wert festhalten, bevor die Kleidung wechselt.
        if (appearance.Checked != clothing.Checked)
        {
            static Costume SeparateHat(Costume c, int index) => c.HatMode >= 0 ? c : c with
            {
                HatMode = index >= Wardrobe.DriverIndex ? 0 : c.ClothMode, HatColor = c.ClothColor
            };
            if (appearance.Checked) src = SeparateHat(src, from);
            else dst = SeparateHat(dst, to);
        }
        if (appearance.Checked)
        {
            if (from == Wardrobe.Nurse && to == Wardrobe.Nurse) dst = dst with { BlueNurse = src.BlueNurse, Clinic = src.Clinic };
            if (from == Wardrobe.Stewardess && to == from) dst = dst with { Burgundy = src.Burgundy };
            dst = dst with
            {
                Hat = src.Hat, HatColor = src.HatColor, HatMode = src.HatMode,
                HairColor = src.HairColor,
                HairStyle = src.HairStyle == 3 && to is not (2 or 4 or 5) ? dst.HairStyle : src.HairStyle,
                HairTone = src.HairTone == 0 && from != to ? SantaArt.Textures.OutfitTone(from, src) : src.HairTone,
                Skin = src.Skin == 5 && to < 2 ? 4 : src.Skin
            };
        }
        if (clothing.Checked)
        {
            dst = dst with { Fabric = src.Fabric, Transparency = src.Transparency, BlendTenths = src.BlendTenths, AutoBlend = src.AutoBlend, BlendSpeed = src.BlendSpeed, ClothMode = src.ClothMode, ClothColor = src.ClothColor };
            if (from is not (5 or 7) && to is not (5 or 7))
                dst = dst with { Shoe = to < 2 && src.Footwear(from) >= 2 ? 1 : src.Footwear(from),
                    HeelType = women ? src.HeelType : -1, BootLength = women ? src.BootLength : null,
                    Boot = src.Boot, Heel = women ? src.Heel : dst.Heel,
                    Accessory = Costume.SupportsItem(to, src.Hand(from)) ? src.Hand(from) : 0 };
            if (women) dst = dst with { TwoPiece = src.TwoPiece,
                Bikini = Wardrobe.SupportsBikini(to) && src.Bikini,
                OutfitBlend = Wardrobe.SupportsBikini(to) ? src.OutfitBlend : null };
            // Die drei Polizeiuniformen belegen gemeinsam die Stufe „Voll bekleidet“.
            int style = src.TwoPiece ? 2 : from >= Wardrobe.Nurse ? src.OutfitStyle : src.Corset ? 2 : 0;
            if (from == Wardrobe.Police && !src.TwoPiece) style = Math.Clamp(style - 2, 0, 2);
            if (women && to < Wardrobe.Bunny) dst = dst with { Corset = style == 2 };
            if (women && to >= Wardrobe.Nurse)
                dst = dst with { OutfitStyle = to != Wardrobe.Police ? style : from == Wardrobe.Police ? src.OutfitStyle : style > 0 ? style + 2 : Math.Min(dst.OutfitStyle, 2) };
            if (legs) dst = dst with { BootMode = src.BootMode, BootColor = src.BootColor, BootMetallic = src.BootMetallic };
            if (women && legs) dst = dst with { Stockings = src.Stockings, Tint = src.Tint };
        }
        if (proportions.Checked)
        {
            dst = dst with { Chest = src.Chest, Waist = src.Waist, Hips = src.Hips, Shoulders = src.Shoulders, Arms = src.Arms };
            if (women) dst = dst with { ChestHeight = src.ChestHeight, ChestVolume = src.ChestVolume };
            if (legs) dst = dst with { Legs = src.Legs, LegOffset = src.LegOffset, LegSpacing = src.LegSpacing, Thickness = src.Thickness, Boot = to == Wardrobe.Broom ? src.Boot : dst.Boot };
            if (to == Wardrobe.Broom && legs && women) dst = dst with { Heel = src.Heel };
        }
        if (to == Wardrobe.Cyber) dst = dst with { AutoBlend=false, TwoPiece=false, Bikini=false,
            Transparency=0, BlendTenths=null, OutfitBlend=null, OutfitStyle=Math.Clamp(dst.OutfitStyle,0,2) };
        return dst;
    }
}
