namespace WALLPAPERmanager;

internal sealed partial class CostumeEditor
{
    private readonly List<Button> tiles = new();
    private readonly HashSet<int> dirty = new();
    private readonly System.Windows.Forms.Timer galleryClock = new() { Interval = 65 };
    private static readonly Color Accent = Color.FromArgb(0, 104, 119);

    private readonly TabControl galleryTabs = new() { Dock = DockStyle.Left, Width = 316 };
    private readonly int[] lastSelection = { 0, Settings.MaxSantas };

    internal void SelectScenes() => figure.SelectedIndex = lastSelection[1];

    private string Caption(int n)
    {
        string label = n < Settings.MaxSantas ? $"{n + 1:00}" : n switch
        {
            Settings.MaxSantas => "Schlitten",
            Wardrobe.BroomSlot => "Hexenbesen",
            Wardrobe.CannonSlot => "Kanonenkugel",
            _ => SpecialScenes.Items[n - Wardrobe.CannonSlot - 1].Title.Split(' ')[^1]
        };
        return label + (Title(n).Contains("(inaktiv)") ? "  ○" : "  ●");
    }

    private Control Gallery()
    {
        foreach (string title in new[] { "Figuren", "Szenen" })
        {
            var page = new TabPage(title);
            var grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
                BackColor = Color.FromArgb(222, 231, 236), Padding = new Padding(5) };
            grid.Scroll += (_, _) => galleryClock.Start();
            grid.SizeChanged += (_, _) => galleryClock.Start();
            page.Controls.Add(grid);
            galleryTabs.TabPages.Add(page);
        }
        galleryTabs.SelectedIndexChanged += (_, _) =>
        {
            if (galleryTabs.SelectedIndex >= 0)
                figure.SelectedIndex = lastSelection[galleryTabs.SelectedIndex];
        };
        for (int i = 0; i <= SpecialScenes.LastSlot; i++)
        {
            int n = i;
            var tile = new Button { Width = n < Settings.MaxSantas ? 62 : 132, Height = n < Settings.MaxSantas ? 102 : 99,
                FlatStyle = FlatStyle.Flat, ForeColor = Color.White, TextAlign = ContentAlignment.BottomCenter,
                ImageAlign = ContentAlignment.TopCenter, Margin = new Padding(3), UseVisualStyleBackColor = false };
            tile.Click += (_, _) => figure.SelectedIndex = n;
            tiles.Add(tile);
            tile.AccessibleName = Title(n);
            tile.Text = Caption(n);
            galleryTabs.TabPages[n < Settings.MaxSantas ? 0 : 1].Controls[0].Controls.Add(tile);
        }
        // Render one thumbnail per tick and keep only the small bitmap.
        galleryClock.Tick += (_, _) =>
        {
            if (galleryTabs.SelectedTab?.Controls[0] is not FlowLayoutPanel grid) return;
            bool VisibleTile(int i) => tiles[i].Parent == grid && grid.ClientRectangle.IntersectsWith(tiles[i].Bounds);
            int n = dirty.Contains(Number) && VisibleTile(Number) ? Number : dirty.FirstOrDefault(VisibleTile, -1);
            if (n < 0) { galleryClock.Stop(); return; }
            dirty.Remove(n);
            var tile = tiles[n];
            var image = n < Settings.MaxSantas ? new Bitmap(51, 70) : new Bitmap(116, 45);
            using (var cache = new SantaArt.Textures())
            using (var g = Graphics.FromImage(image)) DrawFigure(g, image.Width, image.Height, n, cache, .18f);
            var old = tile.Image;
            tile.Image = image;
            old?.Dispose();
            tile.AccessibleName = Title(n);
            tile.Text = Caption(n);
        };
        RefreshGallery();
        return galleryTabs;
    }

    private void RefreshGallery()
    {
        for (int n = 0; n < tiles.Count; n++) dirty.Add(n);
        galleryClock.Start();
    }

    private void Highlight()
    {
        if (Number < 0) return;
        int tab = Number < Settings.MaxSantas ? 0 : 1;
        lastSelection[tab] = Number;
        galleryTabs.SelectedIndex = tab;
        galleryClock.Start();
        for (int i = 0; i < tiles.Count; i++)
        {
            tiles[i].BackColor = i == Number ? Accent : Color.FromArgb(30, 48, 65);
            tiles[i].FlatAppearance.BorderColor = i == Number ? Color.Turquoise : tiles[i].BackColor;
            tiles[i].FlatAppearance.BorderSize = i == Number ? 2 : 1;
        }
        if (Number >= 0 && tiles[Number].Parent is ScrollableControl grid) grid.ScrollControlIntoView(tiles[Number]);
    }

    private void Header(int i)
    {
        if (i == 4 && Number >= Settings.MaxSantas) return;
        bool open = section.SelectedIndex == i;
        var b = new Button { Width = 290, Height = 36, TextAlign = ContentAlignment.MiddleLeft,
            Text = (open ? "  ▾   " : "  ▸   ") + section.Items[i], FlatStyle = FlatStyle.Flat,
            BackColor = open ? Accent : Color.FromArgb(226, 235, 239), ForeColor = open ? Color.White : Color.FromArgb(27, 49, 66) };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => section.SelectedIndex = open ? -1 : i;
        controls.Controls.Add(b);
    }

    private void Library()
    {
        if (Number >= Settings.MaxSantas)
        {
            controls.Controls.Add(new Label { Width = 285, Height = 55, Text = "Vorlagen gelten für die 20 Laufplätze." });
            return;
        }
        var entries = new Dictionary<string, FigureSlot>(Result.Templates ?? new(), StringComparer.OrdinalIgnoreCase);
        var list = new ListBox { Width = 290, Height = 145 };
        var name = new TextBox { Width = 290, PlaceholderText = "Name der Vorlage", MaxLength = 80 };
        var save = new Button { Width = 290, Height = 33, Text = "Aktuelle Figur speichern" };
        var apply = new Button { Width = 290, Height = 33, Enabled = false, Text = $"Auf Platz {Number + 1:00} anwenden" };
        var remove = new Button { Width = 290, Height = 33, Enabled = false, Text = "Vorlage löschen" };
        void Reload()
        {
            list.Items.Clear();
            list.Items.AddRange(entries.Keys.OrderBy(x => x).ToArray());
            apply.Enabled = remove.Enabled = false;
            name.Clear();
        }
        Reload();
        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedItem is not string key) return;
            name.Text = key;
            apply.Enabled = remove.Enabled = true;
        };
        save.Click += (_, _) =>
        {
            string key = name.Text.Trim();
            if (key.Length == 0) { name.Focus(); return; }
            if (entries.ContainsKey(key) && MessageBox.Show(this, $"„{key}“ ersetzen?", "Vorlagen",
                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            entries[key] = new FigureSlot(Index, Result.Size(Number, defaultSize), Result.Name(Number, group, names), SpeedPercent: Slot.SpeedPercent, Motion: Slot.Motion, ChangeSeconds: Slot.ChangeSeconds).Dress(Index, Current);
            Result = Result with { Templates = new(entries) };
            Reload();
            list.SelectedItem = entries.Keys.First(k => entries.Comparer.Equals(k, key));
        };
        apply.Click += (_, _) =>
        {
            if (list.SelectedItem is not string key) return;
            var tpl = entries[key];
            if (tpl.Outfits == null || !tpl.Outfits.TryGetValue(tpl.Motif, out var outfit)) return;
            UpdateSlot(Slot.Dress(tpl.Motif, outfit) with { Motif = tpl.Motif, Percent = tpl.Percent, ChangeSeconds = tpl.ChangeSeconds, Motion = tpl.Motion, SpeedPercent = tpl.SpeedPercent, Name = tpl.Name });
            section.SelectedIndex = 0;
        };
        remove.Click += (_, _) =>
        {
            if (list.SelectedItem is not string key || MessageBox.Show(this, $"„{key}“ löschen?", "Vorlagen",
                MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            entries.Remove(key);
            Result = Result with { Templates = entries.Count == 0 ? null : new(entries) };
            Reload();
        };
        controls.Controls.AddRange(new Control[] { name, save, list, apply, remove });
    }
}
