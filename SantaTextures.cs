using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

public sealed record Costume(int Legs = 100, int Boot = 100, int Heel = 100, int Chest = 100,
    bool Hat = true, int Fabric = 0, int Skin = 0, int Stockings = 0, int Tint = -12434878,
    int Thickness = 100, int ChestHeight = 100, bool Corset = false,
    int ClothMode = 0, int ClothColor = -16777216, int BootMode = 0, int BootColor = -16777216,
    int HairStyle = 0, int HairTone = 0, int HairColor = -12839896,
    int HatMode = -1, int HatColor = -65536, int ChestVolume = 100, int Accessory = -1, int Shoe = -1,
    int Waist = 100, int Hips = 100, int Shoulders = 100, int Arms = 100,
    int Face = 0, int Eyes = 0, int Makeup = 0, int Necklace = 0, bool Earrings = false, bool Bracelet = false,
    int Portrait = 0, int OutfitStyle = 0, bool BlueNurse = false, int Transparency = 0, bool? BootMetallic = null,
    bool Clinic = false, bool Burgundy = false, int LegOffset = 0, bool TwoPiece = false,
    [property: System.Text.Json.Serialization.JsonPropertyName("Unclothed")] bool Bikini = false,
    [property: System.Text.Json.Serialization.JsonPropertyName("ComicTransparency")] int? OutfitBlend = null,
    int LegSpacing = 0, int HeelType = -1, int? BootLength = null, int? BlendTenths = null, bool AutoBlend = false, int BlendSpeed = 100)
{
    internal const int MaxLegOffset = 20;
    internal int HorizontalOffset => Math.Clamp(LegOffset, -MaxLegOffset, MaxLegOffset);

    // Alte Vorlagen endeten bei Dessous II. Erst nach manueller Änderung
    // nutzt der Regler die zweite Hälfte des neuen Bereichs.
    public int FineBlend(int id) => Math.Clamp(BlendTenths ?? (Wardrobe.SupportsBikini(id) ? BlendPercent() : Transparency) * 10, 0, 1000);

    public Costume WithBlend(int id, int value) => this with
    {
        BlendTenths = value,
        OutfitBlend = Wardrobe.SupportsBikini(id) ? (value + 5) / 10 : null,
        Transparency = Math.Min(100, (value * (Wardrobe.SupportsBikini(id) ? 2 : 1) + 9) / 10)
    };

    public Costume AtTime(int id, float seconds)
    {
        if (!AutoBlend || !SantaArt.Textures.CanBlend(id, this)) return this;
        // Bei 100 % dauert eine Richtung 30 Sekunden. Nur bei sichtbaren Änderungen neu mischen.
        int max = FineBlend(id);
        float fraction = .5f - .5f * MathF.Cos(seconds * (Math.Clamp(BlendSpeed, 10, 300) / 100f) * MathF.PI / 30);
        int steps = Math.Max(1, (max + 4) / 5);
        return WithBlend(id, (int)MathF.Round(MathF.Round(fraction * steps) * max / steps));
    }

    public int BlendPercent() => Math.Clamp(OutfitBlend ?? (TwoPiece ? 0 : Transparency / 2), 0, 100);
    public bool MetallicShoes() => BootMetallic ?? BootMode is 2 or 3;
    internal static bool SupportsItem(int id, int item) => item switch
    {
        >= 0 and <= 5 => true,
        6 => id < 2,
        >= 7 and <= 9 => id is Wardrobe.Waitress or Wardrobe.Stewardess,
        >= 10 and <= 12 => id == Wardrobe.Nurse,
        13 => id == Wardrobe.Pirate,
        14 or 15 => id == Wardrobe.Police,
        16 or 17 or 18 => id == Wardrobe.Cyber,
        _ => false
    };
    public int Hand(int id) => SupportsItem(id, Accessory) ? Accessory :
        id switch { 0 => 6, 1 or 2 => 3, 3 => 1, 4 => 4, _ => 0 };
    // Alte Schuhnummern bleiben für gespeicherte Figuren und Vorlagen lesbar.
    public bool Boots(int id) => Footwear(id) is 0 or 1 or 4;
    public int HeelKind(int id) => HeelType is >= 0 and <= 2 ? HeelType :
        Footwear(id) switch { 3 => 2, 0 or 5 => 0, _ => 1 };
    public int ShoeTexture(int id) => Boots(id) ? BootLength.HasValue ? 1 : Footwear(id) :
        HeelKind(id) switch { 0 => 5, 2 => 3, _ => 2 };
    public int ShaftLength(int id)
    {
        if (BootLength.HasValue) return Math.Clamp(BootLength.Value, 0, 100);
        int delta = Math.Clamp(Boot - 100, -100, 100);
        int edge = Footwear(id) switch
        {
            0 => 554 - delta * (delta < 0 ? 31 : 200) / 100,
            4 => 44 - delta * (delta < 0 ? 220 : 40) / 100,
            _ => 68 - delta * (delta < 0 ? 220 : 50) / 100
        };
        return Math.Clamp((554 - edge + 2) / 5, 0, 100);
    }
    public int Footwear(int id) => Shoe is 0 or 1 || Shoe is >= 2 and <= 5 && id >= 2 ? Shoe : id < 2 || id == 3 ? 0 : 1;
}

public sealed record Wardrobe(Costume? Sack = null, Costume? Gift = null, Costume? Red = null,
    Costume? Elf = null, Costume? Wreath = null, Costume? Driver = null,
    Dictionary<int, FigureSlot>? Slots = null, Dictionary<string, FigureSlot>? Templates = null)
{
    public Costume Get(int i) => (i switch { 0 => Sack, 1 => Gift, 2 => Red, 3 => Elf, 4 => Wreath, DriverIndex => Driver, _ => null }) ?? new();
    public const int DriverIndex = 5, Witch = 6, Broom = 7, Bunny = 8, Nurse = 9, Cat = 10, Stewardess = 11, Waitress = 12, Pirate = 13, Police = 14, Cyber = 15;
    public static bool SupportsBikini(int id) => id is >= 2 and <= Police and not DriverIndex and not Broom;
    public const int CannonSlot = Settings.MaxSantas + 2;
    public const int BroomSlot = Settings.MaxSantas + 1;
    public FigureSlot Slot(int number) => Slots?.GetValueOrDefault(number) ?? new();

    // Änderungen bleiben bis zum Übernehmen im Editor. Alte Motivvorlagen bleiben erhalten.
    public Wardrobe Update(int number, FigureSlot slot)
    {
        var next = Slots == null ? new Dictionary<int, FigureSlot>() : new(Slots);
        if (slot == new FigureSlot()) next.Remove(number);
        else next[number] = slot;
        return this with { Slots = next.Count == 0 ? null : next };
    }

    // Das Markierungsbit steht jeweils hinter den 11, 10, 9, 8, 6 bzw. 4 Auswahlbits.
    public const int SelectionMarker = 2048;
    public static int Mask(SantaFigures group) => ((int)group & SelectionMarker) != 0 ? (int)group & (SelectionMarker - 1) :
        ((int)group & 1024) != 0 ? (int)group & 1023 :
        ((int)group & 512) != 0 ? (int)group & 511 :
        ((int)group & 256) != 0 ? (int)group & 255 :
        ((int)group & 64) != 0 ? (int)group & 63 :
        ((int)group & 16) != 0 ? (int)group & 15 : group switch
    {
        SantaFigures.Men => 1, SantaFigures.Women => 2, SantaFigures.Witches => 4,
        SantaFigures.WomenAndWitches => 6, _ => 3
    };
    public static int TypeOf(int id) => id switch { 1 => 0, 3 or 4 => 2, _ => id };
    private static readonly int[] Types = { 0, 2, Witch, Bunny, Nurse, Cat, Stewardess, Waitress, Pirate, Police, Cyber };
    public static bool Enabled(int id, SantaFigures group)
    {
        int bit = Array.IndexOf(Types, TypeOf(id));
        return bit >= 0 && (Mask(group) & (1 << bit)) != 0;
    }

    public static int DefaultMotif(int number, SantaFigures group)
    {
        if (number == Settings.MaxSantas) return DriverIndex;
        if (number > CannonSlot) return SpecialScenes.Items[number - CannonSlot - 1].Id;
        if (number == CannonSlot) return Pirate;
        if (number == BroomSlot) return Broom;
        var active = Types.Where(id => Enabled(id, group)).ToArray();
        return active.Length == 0 ? 0 : active[number % active.Length];
    }

    public int Motif(int number, SantaFigures group, bool editing = false)
    {
        int selected = Slot(number).Motif;
        return number < Settings.MaxSantas && Enabled(selected, editing ? (SantaFigures)(SelectionMarker * 2 - 1) : group)
            ? selected : DefaultMotif(number, group);
    }

    public Costume Outfit(int number, int motif)
    {
        var saved = Slot(number).Outfits;
        if (saved?.TryGetValue(motif, out var exact) == true) return exact;
        // Vor 1.0.059 wurden auch automatische Plätze nach Handmotiv gespeichert.
        if (saved != null && motif is 0 or 2)
            foreach (var (old, outfit) in saved)
                if (TypeOf(old) == motif)
                    return outfit with { Accessory = outfit.Hand(old), Shoe = outfit.Footwear(old) };
        return motif switch
        {
            0 when number > CannonSlot => new Costume(Accessory: 3),
            Nurse => new Costume(Stockings: 3, Tint: Color.Firebrick.ToArgb(), Shoe: 0, BootMode: 1, BootColor: Color.White.ToArgb()),
            Cat => new Costume(Shoe: 4),
            Stewardess => new Costume(Shoe: 5, Stockings: 5),
            Cyber => new Costume(Shoe: 1, BootLength: 87, Stockings: 2),
            Police => new Costume(OutfitStyle: 1, Shoe: 1, Stockings: 2, BootLength: 57),
            Pirate => new Costume(OutfitStyle: 1, Shoe: 1, BootLength: 76, HeelType: 1, Accessory: 13),
            Waitress => new Costume(Shoe: 2, Stockings: 4, Accessory: number > CannonSlot ? 8 : -1),
            Bunny => new Costume(Stockings: 2),
            Witch => new Costume(Stockings: 1, Tint: Color.FromArgb(43, 35, 44).ToArgb()),
            _ => Get(motif)
        };
    }

    public int Size(int number, int fallback) =>
        Settings.SantaPercent(Slot(number).Percent is >= 10 and <= Settings.MaxSantaPercent ? Slot(number).Percent : fallback);

    public string? Name(int number, SantaFigures group, string[] names)
    {
        if (Motif(number, group) is < 2 or > 4) return null;
        if (Slot(number).Name is string custom) return custom;
        if (names.Length == 0) return null;
        int ordinal = 0;
        for (int n = 0; n < number; n++) if (Motif(n, group) is >= 2 and <= 4) ordinal++;
        return names[ordinal % names.Length];
    }
}

public sealed record FigureSlot(int Motif = -1, int Percent = 0, string? Name = null, Dictionary<int, Costume>? Outfits = null, int SpeedPercent = 0, FigureMotion? Motion = null, int ChangeSeconds = 0)
{
    public float SpeedFactor(int fallback) => Math.Clamp(SpeedPercent == 0 ? fallback : SpeedPercent, 10, 300) / 100f;

    public FigureSlot Dress(int motif, Costume costume)
    {
        var next = Outfits == null ? new Dictionary<int, Costume>() : new(Outfits);
        next[motif] = costume;
        return this with { Outfits = next };
    }
}
internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> FootwearSheet = new(() => LoadSheet("Footwear.png"));
    private static readonly Lazy<Bitmap> MenHair = new(() => LoadSheet("MenHair.png"));
    private static readonly Lazy<Bitmap> WomenHair = new(() => LoadSheet("WomenHair.png"));
    private static readonly Lazy<Bitmap> DriverHair = new(() => LoadSheet("DriverHair.png"));

    private static readonly Lazy<Bitmap> Corsets = new(() => LoadSheet("Corsets.png"));
    private static readonly Lazy<Bitmap> DriverCorset = new(() => LoadSheet("DriverCorset.png"));
    private static readonly Lazy<Bitmap> DarkWomen = new(() => LoadSheet("DarkWomen.png"));
    private static readonly Lazy<Bitmap> DarkWomenHair = new(() => LoadSheet("DarkWomenHair.png"));
    private static readonly Lazy<Bitmap> DarkDriver = new(() => LoadSheet("DarkDriver.png"));
    private static readonly Lazy<Bitmap> DarkDriverHair = new(() => LoadSheet("DarkDriverHair.png"));
    private static readonly Lazy<Bitmap> DarkCorsets = new(() => LoadSheet("DarkCorsets.png"));
    private static readonly Lazy<Bitmap> DarkDriverCorset = new(() => LoadSheet("DarkDriverCorset.png"));

    // Eine Instanz pro Figur. Die Vorschau besitzt einen eigenen Cache.
    internal sealed partial class Textures : IDisposable
    {
        private Bitmap? body, leg;
        private Bitmap? smallBody, smallLeg;
        private Bitmap? bodySource, legSource;

        // Einmal hochwertig verkleinern. Bei Bewegung nur die vorbereiteten Pixel interpolieren.
        internal static Bitmap Downsample(Bitmap source, int width, int height)
        {
            var result = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(result);
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, new Rectangle(0, 0, width, height));
            return result;
        }

        public Bitmap DisplayBody(int id, Costume outfit)
        {
            var source = Body(id, outfit);
            if (outfit.AutoBlend && CanBlend(id, outfit)) return source;
            if (smallBody == null || source != bodySource)
            {
                var next = Downsample(source, source.Width / 3, source.Height / 3);
                smallBody?.Dispose();
                smallBody = next;
                bodySource = source;
            }
            return smallBody;
        }

        public Bitmap DisplayLeg(int style, Costume outfit, int bodyType)
        {
            var source = Leg(style, outfit, bodyType);
            if (smallLeg == null || source != legSource)
            {
                var next = Downsample(source, 181, 242);
                smallLeg?.Dispose();
                smallLeg = next;
                legSource = source;
            }
            return smallLeg;
        }
        private (int, Costume?) bodyKey;
        private (int, Costume?, int) legKey;
        public void Dispose() { smallBody?.Dispose(); smallLeg?.Dispose(); body?.Dispose(); leg?.Dispose(); skate?.Dispose(); outer?.Dispose(); inner?.Dispose(); }

        // Große Ausschläge abflachen, damit die inverse Abbildung keine
        // Texturbereiche umkehrt. Der bisherige Einstellbereich bleibt linear.
        private static int Deform(int value, int lower, int upper)
        {
            value = Math.Clamp(value, 0, 400);
            if (value < lower) return lower - (lower - value + 1) / 2;
            if (value <= 200) return value;
            return 200 + (value - 200) * (upper - 200) / 200;
        }

        public Bitmap Body(int i, Costume c)
        {
            if (c.LegSpacing != 0) c = c with { LegSpacing = 0 };
            if (i != Wardrobe.Broom && c.LegOffset != 0) c = c with { LegOffset = 0 };
            if (i >= 2 && c.TwoPiece && !Wardrobe.SupportsBikini(i) && c.Transparency != 0) c = c with { Transparency = 0 };
            if (body != null && bodyKey == (i, c)) return body;
            if (c.Transparency > 0 && CanBlend(i, c))
            {
                body?.Dispose();
                body = BlendOutfit(i, c);
                bodyKey = (i, c);
                return body;
            }
            return RenderBody(i, c);
        }

        private Bitmap RenderBody(int i, Costume originalStyle)
        {
            var c = i < 2 ? originalStyle : originalStyle with
            {
                Chest = Deform(originalStyle.Chest, 75, 265),
                ChestHeight = Deform(originalStyle.ChestHeight, 0, 255),
                ChestVolume = Deform(originalStyle.ChestVolume, 0, 280)
            };
            if (i <= 4 && c.Hand(i) != 6)
            {
                body?.Dispose();
                body = FreeHand(i, c);
                FinishBody(body, i, c);
                bodyKey = (i, originalStyle);
                return body;
            }
            if (i >= Wardrobe.Witch)
            {
                body?.Dispose();
                body = i >= Wardrobe.Nurse ? Uniform(i, c) : i == Wardrobe.Broom ? BroomBody(c) : WitchBody(c, i == Wardrobe.Bunny);
                FinishBody(body, i, c);
                bodyKey = (i, originalStyle);
                return body;
            }
            int original = i;
            if (i == 1 && c.Hand(i) == 6) i = 0;
            var source = i switch
            {
                5 when c.Skin == 5 => c.Hat ? DarkDriver.Value : DarkDriverHair.Value,
                >= 2 and <= 4 when c.Skin == 5 => c.Hat ? DarkWomen.Value : DarkWomenHair.Value,
                5 => c.Hat ? Sleigh.Value : DriverHair.Value,
                < 2 => c.Hat ? Bodies.Value : MenHair.Value,
                _ => c.Hat ? Women.Value : WomenHair.Value
            };
            int slot = i < 2 ? i : i + 1;
            var rect = i == 5 ? new Rectangle(Point.Empty, source.Size) :
                new Rectangle(Cuts[slot], 0, Cuts[slot + 1] - Cuts[slot], source.Height);
            body?.Dispose();
            body = source.Clone(rect, PixelFormat.Format32bppArgb);
            if (c.Corset && i >= 2)
            {
                var suit = i == 5 ? (c.Skin == 5 ? DarkDriverCorset : DriverCorset)
                                  : (c.Skin == 5 ? DarkCorsets : Corsets);
                // Bei abgenommener Mütze den Kopf der passenden Frisur beibehalten.
                int seam = c.Hat ? 0 : i == 5 ? 218 : 236;
                using var canvas = Graphics.FromImage(body);
                canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                canvas.SetClip(new Rectangle(0, seam, rect.Width, rect.Height - seam));
                canvas.DrawImageUnscaled(suit.Value, -rect.X, 0);
            }
            if (i is >= 2 and <= 4 && c.Chest > 120)
            {
                // Platz für die verbreiterte Silhouette, ohne das Nachbarmotiv einzublenden.
                using var crop = body;
                body = new Bitmap(rect.Width + 160, rect.Height);
                using var canvas = Graphics.FromImage(body);
                canvas.DrawImageUnscaled(crop, 0, 0);
            }
            if (c.HairStyle != 0 || c.HairTone != 0 || c.HatMode > 0 || c.Corset || c.ClothMode != 0 || c.ChestVolume != 100 || c.ChestHeight != 100 || c.Chest != 100 || c.Skin != 0 || c.Fabric != 0 || c.Transparency != 0) Customize(body, i, c, false);
            FinishBody(body, original, c);
            bodyKey = (original, originalStyle);
            return body;
        }

        // Position relativ zur Beinachse, vor der Verformung durch die Kniegelenke.
        private static Color Garter(Costume c, Color skin, float x, int y)
        {
            var fabric = Color.FromArgb(c.Tint);
            float strap = Math.Abs(x - 20 + .075f * y);
            float edge = y - 190 + .0018f * x * x;
            if (edge < -18) return strap < 8 ? fabric : skin;
            if (edge < 3 && strap < 11)
                return strap > 7 || edge < -14 || edge > -2 ? Color.Goldenrod : fabric;
            if (edge < 3 * MathF.Sin(x * .24f)) return skin;
            if (edge < 34)
            {
                if (edge is > 7 and < 23 && MathF.Cos(x * .28f) + MathF.Cos(edge * .4f) > .85f)
                    return skin;
                return Color.FromArgb(fabric.R * 2 / 3, fabric.G * 2 / 3, fabric.B * 2 / 3);
            }
            return fabric;
        }

        public Bitmap Leg(int style, Costume c, int bodyType)
        {
            if (c.AutoBlend) c = c with { Transparency = 0, OutfitBlend = null, BlendTenths = null };
            if (c.LegOffset != 0 || c.LegSpacing != 0) c = c with { LegOffset = 0, LegSpacing = 0 };
            if (leg != null && legKey == (style, c, bodyType)) return leg;
            leg?.Dispose();
            int column = style switch { 4 => 0, 5 => 2, 6 => 1, _ => style };
            leg = (style >= 4 ? FootwearSheet : Shoes).Value.Clone(new Rectangle(column * 543, 0, 543, 724), PixelFormat.Format32bppArgb);
            if (style is 1 or 2 or 5) FitBoot(leg, style, c);
            if (bodyType != 0 || style is 0 or 5 || c.BootLength.HasValue || c.BootMode != 0 || c.MetallicShoes() || c.ClothMode != 0 || c.Thickness != 100 || c.Boot != 100 || c.Stockings != 0 || c.Fabric != 0) Customize(leg, style, c, true, bodyType);
            if (style is 3 or 4 or 6) DrawSandal(leg, style, c);
            legKey = (style, c, bodyType);
            return leg;
        }

        private static void BootFinish(Costume c, ref float r, ref float g, ref float b, float across = 0, int row = 724)
        {
            // Weißer Lack reflektiert auch im Schatten viel Streulicht.
            // Die Glanzlichter folgen den Falten und Nähten der Originaltextur.
            var tint = Color.FromArgb(c.BootColor);
            int white = Math.Min(tint.R, Math.Min(tint.G, tint.B));
            if (c.BootMode != 1 || !c.MetallicShoes() || white <= 220)
            {
                ShoeColor(c, ref r, ref g, ref b);
                return;
            }

            float light = (r + g + b) / 3;
            float diffuse = .75f + .13f * light / (light + 10);
            float gloss = 41 * Math.Clamp((light - 56) / 86, 0, 1);
            // Breites Fensterlicht auf der Rundung, schmaler Reflex zur Stiefelspitze hin auslaufend.
            if (row < 550)
            {
                float shaft = Math.Clamp((550 - row) / 90f, 0, 1);
                float reflection = across - .28f - .09f * MathF.Sin(row * .018f);
                gloss += shaft * (15 * MathF.Exp(-Square((across + .28f) * 1.8f))
                    + 24 * MathF.Exp(-Square(reflection * 13)) * Math.Clamp(light / 52, 0, 1));
            }
            float weight = Math.Min(1, (white - 220) / 30f);
            weight *= weight * (3 - 2 * weight);
            ShoeColor(c, ref r, ref g, ref b);
            float Coat(float metal, byte channel) =>
                Math.Min(255, metal) * (1 - weight) + (channel * diffuse + gloss) * weight;
            r = Coat(r, tint.R);
            g = Coat(g, tint.G);
            b = Coat(b, tint.B);
        }

        private static void FitBoot(Bitmap image, int style, Costume c)
        {
            using var canvas = Graphics.FromImage(image);
            canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            // Die Schaftkante wandert über eine durchgehende Strumpftextur.
            if (style == 2 && c.BootLength.HasValue)
            {
                int edge = 554 - 5 * Math.Clamp(c.BootLength.Value, 0, 100);
                canvas.DrawImage(Shoes.Value, new Rectangle(0, 0, 543, edge),
                    543 + 24, 0, 543, edge, GraphicsUnit.Pixel);
                // Der Abschluss wird anhand der tatsächlichen Beinkontur angepasst.
            }
            int kind = c.HeelType;
            if (kind < 0 || kind == (style == 1 ? 0 : 1)) return;
            // Die Fußteile an der Knöchelnaht ausrichten, vor der Farbkorrektur.
            int axis = style switch { 1 => 260, 2 => 231, _ => 235 };
            int source = kind switch { 0 => 543 + 260, 1 => 1086 + 231, _ => 258 };
            canvas.DrawImage(kind == 2 ? FootwearSheet.Value : Shoes.Value,
                new Rectangle(0, 590, 543, 134), source - axis, 590, 543, 134, GraphicsUnit.Pixel);
        }

        // Die Schaftbreite läuft über einige Zeilen weich von der Kontur
        // des Strumpfs zur Originalbreite des Leders.
        private static void FitCuff(int[] pixels, int width, int edge)
        {
            (int left, int right) Bounds(int y)
            {
                int start = y * width, l = 0, r = width - 1;
                while (l < r && (pixels[start + l] >>> 24) < 100) l++;
                while (r > l && (pixels[start + r] >>> 24) < 100) r--;
                return (l, r);
            }
            var (left, right) = Bounds(edge - 1);
            if (right <= left) return;
            var row = new int[width];
            for (int n = 0; n < 36; n++)
            {
                int y = edge + n;
                var (l,r) = Bounds(y);
                if (r <= l) continue;
                float t = n / 36f;
                t *= t * (3 - 2*t);
                float x0 = left + (l-left)*t, x1 = right + (r-right)*t;
                Array.Copy(pixels, y*width, row, 0, width);
                for (int x = 0; x < width; x++)
                {
                    float u = l + (x-x0)*(r-l)/(x1-x0);
                    pixels[y*width+x] = u < l-1 || u > r+1 ? 0 : row[Math.Clamp((int)(u+.5f),0,width-1)];
                }
            }
        }

        private static int Byte(float value) => Math.Clamp((int)value, 0, 255);
        private static float Square(float x) => x * x;

        // Lokale Wölbung im Quellbild nach der Breiten- und Höhenkorrektur.
        // Der Einfluss fällt am Rand der Ellipse weich auf null ab.
        private static void ShapeVolume(ref int x, ref int y, int percent,
            int cx, int cy, int radiusX, int radiusY)
        {
            float dx = x - cx, dy = y - cy;
            float influence = 1 - Square(dx / radiusX) - Square(dy / radiusY);
            if (influence <= 0) return;
            float strength = Math.Clamp(percent - 100, -100, 180) * .005f * Square(influence);
            x -= (int)MathF.Round(dx * strength * .76f);
            y -= (int)MathF.Round(dy * strength);
        }

        private static bool IsSkin(int i, int x, int y, float r, float g, float b)
        {
            if (i < 2)
                return Square((x - (i == 0 ? 281 : 252)) / 69f) + Square((y - 109) / 56f) < 1
                    && r - g > 28 && r - b > 48;
            if (i == 5)
                return x is > 855 and < 980 && y is > 75 and < 224 ||
                    x is > 925 and < 1115 && y is > 235 and < 355 && r - g > 16;
            int local = x + (i == 2 ? 0 : i == 3 ? 50 : 45);
            if (i == 3 && local > 551 && y is > 260 and < 375) return r - g > 20;
            if (y < 252 && local < 525)
                return Square((local - 452) / 65f) + Square((y - 175) / 83f) < 1;
            return r - g > 16 && (y is >= 250 and < 422 && local > 389 ||
                y > 577 && local < 236 || y is > 424 and < 540 && local > 516);
        }

        private static void Dye(int mode, int argb, float light, int x, int y, ref float r, ref float g, ref float b)
        {
            var color = mode switch
            {
                2 => Color.FromArgb(255, 192, 52),
                3 => Color.FromArgb(216, 226, 242),
                _ => Color.FromArgb(argb)
            };
            float reflection = 0;
            if (mode is 2 or 3)
            {
                float peak = Math.Clamp((light - .72f) * 1.7f, 0, 1);
                reflection = 148 * Square(peak);
                light = .08f + .91f * light * light;
            }
            else reflection = 150 * Math.Max(0, light - .84f);
            r = color.R * light + reflection;
            g = color.G * light + reflection;
            b = color.B * light + reflection;
        }

        private static void Customize(Bitmap image, int i, Costume c, bool legs, int bodyType = 0)
        {
            int w = image.Width, h = image.Height;
            var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var src = new int[w * h];
                Marshal.Copy(data.Scan0, src, 0, src.Length);
                var dst = new int[src.Length];
                if (legs && i is 1 or 2 or 5)
                    FitCuff(src, w, i == 2 && c.BootLength.HasValue
                        ? 554 - 5 * Math.Clamp(c.BootLength.Value, 0, 100)
                        : i == 1 ? 554 : i == 5 ? 166 : 68);
                var hair = !legs ? StyleHair(src, w, h, i, c) : null;
                int cuff = i switch { 0 => 329, 1 => 554, 2 => 68, 4 => 548, 5 => 166, 6 => 582, _ => 573 };
                if (legs && i == 2 && c.BootLength.HasValue)
                    cuff = 554 - 5 * Math.Clamp(c.BootLength.Value, 0, 100);
                int normal = i == 5 ? 44 : cuff + (i == 0 && c.Footwear(0) == 0 ? 125 : 0);
                // Der kurze Schaft hat bis zum Knöchel weniger Spielraum als der lange.
                int offset = Math.Clamp(c.Boot - 100, -100, 100);
                int travel = offset < 0 ? Math.Min(220, 585 - normal) : i == 2 ? 50 : i == 5 ? 40 : 200;
                int edge = i is 3 or 4 or 6 || (i == 2 && c.BootLength.HasValue) ? cuff : normal - offset * travel / 100;
                var skin = c.Skin switch
                {
                    1 => Color.FromArgb(255, 218, 196), 2 => Color.FromArgb(191, 126, 87),
                    3 => Color.FromArgb(124, 73, 52), 4 => Color.FromArgb(79, 45, 37), 5 => Color.FromArgb(132, 66, 43),
                    _ when bodyType == Wardrobe.Police => Color.FromArgb(201, 135, 95),
                    _ => Color.FromArgb(236, 173, 141)
                };
                // Koordinaten der Taille und des Ausschnitts im jeweiligen Motiv.
                int center = i switch { 2 => 427, 3 => 367, 4 => 385, 5 => 926, _ => w / 2 };
                float stretch = Math.Clamp(c.Chest - 100, -65, 165) / 100f;
                float raise = !legs && i >= 2 ? Math.Clamp(c.ChestHeight - 100, -100, 155) * .32f : 0;
                float thickness = Math.Clamp(c.Thickness - 100, -40, 100) / 100f;
                for (int y = 0; y < h; y++)
                {
                    int sy = y;
                    if (legs && y < 600)
                        sy = y < edge ? y * cuff / edge : cuff + (y - edge) * (600 - cuff) / (600 - edge);
                    // Schaft und Wade verlaufen zum Schuh hin schmaler. Die Fußlänge bleibt unverändert.
                    float legWidth = 1 + thickness * Math.Clamp((600 - sy) / 280f, 0, 1);
                    // Am Body bleibt der Ansatz gleich breit, darunter greift die Beindicke.
                    if (bodyType != 0)
                    {
                        float t = Math.Min(1, y / 240f);
                        float gain = thickness > 0 ? .68f : 1;
                        float blend = t * t * (3 - 2 * t);
                        float hipWidth = bodyType == Wardrobe.Police ? 1.62f * (1 + (c.Hips - 100) * .002f) : bodyType == Wardrobe.Cat ? 1.49f * (1 + (c.Hips - 100) * .002f) : 1;
                        legWidth = hipWidth * (1 - blend) + (1 + (legWidth - 1) * gain) * blend;
                    }
                    // Die oberen Oberschenkel laufen unter dem Bund rund aus.
                    if (bodyType == Wardrobe.Police && y < 72)
                        legWidth *= MathF.Sqrt(1 - .84f * Square(1 - y / 72f));
                    float axisX = legs ? Rigs[i].Hip - i * 543 + (Rigs[i].Ankle - Rigs[i].Hip) * Math.Min(sy / 550f, 1) : 0;
                    float target = (i == 5 ? 341 : 370) - raise;
                    float radius = y < target ? target - (i == 5 ? 220 : 248) : 152;
                    float lift = raise * Math.Max(0, 1 - Square((y - target) / radius));
                    int row = sy;
                    for (int x = 0; x < w; x++)
                    {
                        int sx = legs ? (int)MathF.Round(axisX + (x - axisX) / legWidth) : x;
                        sy = row;
                        if (lift != 0)
                        {
                            float weight = Math.Clamp((x - center + 65) / 105f, 0, 1);
                            if (i == 5) weight *= Math.Clamp((1170 - x) / 95f, 0, 1);
                            sy += (int)MathF.Round(lift * weight);
                        }
                        float band = Math.Max(0, 1 - Square((sy - (i == 5 ? 341 : 370)) / 130f));
                        if (i >= 2 && stretch > .35f)
                            band = MathF.Pow(band, .72f);
                        if (!legs && stretch != 0 && band > 0 && x > center - 90)
                        {
                            float falloff = Math.Clamp((x - center + 90) / 90f, 0, 1);
                            if (i >= 2) falloff *= 1 - .38f * Math.Clamp(stretch - .35f, 0, .65f);
                            if (i < 2) falloff *= Math.Clamp((w - 8 - x) / 115f, 0, 1);
                            if (i == 5) falloff *= Math.Clamp((1190 - x) / 100f, 0, 1);
                            sx = (int)MathF.Round(center + (x - center) / (1 + stretch * band * band * falloff));
                        }
                        if (!legs && i >= 2 && c.ChestVolume != 100)
                            ShapeVolume(ref sx, ref sy, c.ChestVolume, center + 84,
                                i == 5 ? 342 : 373, 166, i == 5 ? 111 : 121);
                        if ((uint)sx >= w) continue;
                        int pixel = src[sy * w + sx];
                        if ((pixel >>> 24) == 0) continue;
                        float r = pixel >> 16 & 255, g = pixel >> 8 & 255, b = pixel & 255;
                        // Unter der Spitzenkante übernehmen die beweglichen Oberschenkel.
                        if (c.Corset && !legs && i == 2 && sy > 635 && sx > 230 &&
                            r > g * 1.12f && g > r * .42f && g > b) continue;
                        bool sock = legs && i != 0 && sy < cuff;
                        if (hair != null && hair[sy * w + sx]) { /* Bereits eingefärbt. */ }
                        else if (!legs && c.Hat && HatCloth(i, sx, sy, r, g, b))
                        {
                            int mode = c.HatMode < 0 && i != 5 ? c.ClothMode : c.HatMode;
                            if (mode > 0) Dye(mode, c.HatMode < 0 ? c.ClothColor : c.HatColor,
                                i == 3 ? g / 95 : r / 168, sx, sy, ref r, ref g, ref b);
                        }
                        else if (sock && c.Stockings != 0)
                        {
                            // Eine durchgehende Rundung ersetzt die gemalten Zuckerstangenstreifen.
                            float axis = axisX;
                            float light = Math.Clamp(1.05f - .35f * Square((sx - axis - 12) / 75), .52f, 1.05f);
                            var color = c.Stockings == 4 ? Garter(c, skin, sx - axis, y) : Hosiery(c, skin, x, y);
                            r = color.R * light; g = color.G * light; b = color.B * light;
                        }
                        else if (!legs && c.Skin is > 0 and <= 5 && (c.Skin != 5 || i == 2) && r > g && g > b && g > r * .39f && b > g * .53f
                            && (i == 2 && sy > 260 || IsSkin(i, sx, sy, r, g, b) || c.Corset && sy > 240 &&
                                (i == 5 ? sx is > 810 and < 1280 && sy < 630 : sy > 645 || sx < center || i == 3 && sx > 515)))
                        {
                            float light = (.55f * r + .45f * g) / 208;
                            r = skin.R * light; g = skin.G * light; b = skin.B * light;
                        }
                        else if (legs && (c.BootMode != 0 || c.MetallicShoes()) && sy >= (i == 0 ? 405 : cuff))
                        {
                            BootFinish(c, ref r, ref g, ref b, (sx - axisX) / 75f, sy);
                        }
                        else if ((c.Fabric != 0 || c.ClothMode != 0 || c.Transparency != 0) && (!legs || i == 0 && sy < cuff)
                            && (i == 3 && !legs ? g > r * 1.4f && g > b * 1.12f :
                                r > g * 2.3f && r > b * 1.35f && (b >= g * .8f || g < r * .19f))
                            && (legs || i < 2 || sy > 252 || sy < 155 || sy < 205 && sx < center - 67)
                            && (legs || i != 4 || sy < 406 || sy > 550 || sx < 310)
                            && (legs || i != 5 || sx is > 760 and < 1250 && sy is > 215 and < 615))
                        {
                            if (c.ClothMode != 0)
                            {
                                float light = i == 3 && !legs ? g / 95 : r / 168;
                                Dye(c.ClothMode, c.ClothColor, light, sx, sy, ref r, ref g, ref b);
                            }
                            if (c.Fabric == 1) { r *= .78f; g *= .78f; b *= .78f; }
                            Material(c.Fabric,src,w,sx,sy,ref r,ref g,ref b);
                            Sheer(pixel, c, ref r, ref g, ref b);
                        }
                        dst[y * w + x] = (pixel & unchecked((int)0xff000000)) | Byte(r) << 16 | Byte(g) << 8 | Byte(b);
                    }
                }
                Marshal.Copy(dst, 0, data.Scan0, dst.Length);
            }
            finally { image.UnlockBits(data); }
        }
    }
}
