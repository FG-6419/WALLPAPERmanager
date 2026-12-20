using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

public sealed record Costume(int Legs = 100, int Boot = 100, int Heel = 100, int Chest = 100,
    bool Hat = true, int Fabric = 0, int Skin = 0, int Stockings = 0, int Tint = -12434878,
    int Thickness = 100, int ChestHeight = 100, bool Corset = false,
    int ClothMode = 0, int ClothColor = -16777216, int BootMode = 0, int BootColor = -16777216,
    int HairStyle = 0, int HairTone = 0, int HairColor = -12839896,
    int HatMode = -1, int HatColor = -65536, int ChestVolume = 100);

public sealed record Wardrobe(Costume? Sack = null, Costume? Gift = null, Costume? Red = null,
    Costume? Elf = null, Costume? Wreath = null, Costume? Driver = null,
    Dictionary<int, FigureSlot>? Slots = null)
{
    public Costume Get(int i) => (i switch { 0 => Sack, 1 => Gift, 2 => Red, 3 => Elf, 4 => Wreath, DriverIndex => Driver, _ => null }) ?? new();
    public const int DriverIndex = 5, Witch = 6, Broom = 7;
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

    public static int DefaultMotif(int number, SantaFigures group)
    {
        if (number == Settings.MaxSantas) return DriverIndex;
        if (number == BroomSlot) return Broom;
        if (group == SantaFigures.Witches) return Witch;
        if (group == SantaFigures.WomenAndWitches)
            return number % 2 == 0 ? 2 + number / 2 % SantaArt.WomanStyles : Witch;
        bool woman = group == SantaFigures.Women || group == SantaFigures.Mixed && number % 2 == 1;
        int n = group == SantaFigures.Mixed ? number / 2 : number;
        return woman ? 2 + n % SantaArt.WomanStyles : n % 2;
    }

    public int Motif(int number, SantaFigures group)
    {
        int selected = Slot(number).Motif;
        if (group == SantaFigures.WomenAndWitches && selected is 0 or 1)
            return DefaultMotif(number, group);
        return number < Settings.MaxSantas && (selected is >= 0 and <= 4 or Witch)
            ? selected : DefaultMotif(number, group);
    }

    public Costume Outfit(int number, int motif) => Slot(number).Outfits?.GetValueOrDefault(motif)
        ?? (motif == Witch ? new Costume(Stockings: 1, Tint: Color.FromArgb(43, 35, 44).ToArgb()) : Get(motif));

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

public sealed record FigureSlot(int Motif = -1, int Percent = 0, string? Name = null, Dictionary<int, Costume>? Outfits = null)
{
    public FigureSlot Dress(int motif, Costume costume)
    {
        var next = Outfits == null ? new Dictionary<int, Costume>() : new(Outfits);
        next[motif] = costume;
        return this with { Outfits = next };
    }
}
internal static partial class SantaArt
{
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
        private (int, Costume?) bodyKey, legKey;
        public void Dispose() { body?.Dispose(); leg?.Dispose(); }

        public Bitmap Body(int i, Costume c)
        {
            if (body != null && bodyKey == (i, c)) return body;
            if (i is Wardrobe.Witch or Wardrobe.Broom)
            {
                body?.Dispose();
                body = i == Wardrobe.Broom ? BroomBody(c) : WitchBody(c);
                bodyKey = (i, c);
                return body;
            }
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
            if (c.HairStyle != 0 || c.HairTone != 0 || c.HatMode > 0 || c.Corset || c.ClothMode != 0 || c.ChestVolume != 100 || c.ChestHeight != 100 || c.Chest != 100 || c.Skin != 0 || c.Fabric != 0) Customize(body, i, c, false);
            bodyKey = (i, c);
            return body;
        }

        public Bitmap Leg(int style, Costume c)
        {
            if (leg != null && legKey == (style, c)) return leg;
            leg?.Dispose();
            leg = Legs.Value.Clone(new Rectangle(style * 543, 0, 543, 724), PixelFormat.Format32bppArgb);
            if (c.BootMode != 0 || c.ClothMode != 0 || c.Thickness != 100 || c.Boot != 100 || c.Stockings != 0 || c.Fabric != 0) Customize(leg, style, c, true);
            legKey = (style, c);
            return leg;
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
            float strength = Math.Clamp(percent - 100, -50, 100) * .005f * Square(influence);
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
                float wave = MathF.Cos(x * .067f + 1.4f * MathF.Sin(y * .035f) + light * 2);
                reflection = 180 * MathF.Pow(Math.Max(0, wave), 10) + 115 * Math.Max(0, light - .85f);
                light = .12f + light * .93f + wave * .19f;
            }
            else reflection = 150 * Math.Max(0, light - .84f);
            r = color.R * light + reflection;
            g = color.G * light + reflection;
            b = color.B * light + reflection;
        }

        private static void Customize(Bitmap image, int i, Costume c, bool legs)
        {
            int w = image.Width, h = image.Height;
            var data = image.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var src = new int[w * h];
                Marshal.Copy(data.Scan0, src, 0, src.Length);
                var dst = new int[src.Length];
                var hair = !legs ? StyleHair(src, w, h, i, c) : null;
                int cuff = i switch { 0 => 400, 2 => 529, _ => 286 };
                int edge = Math.Clamp(cuff - (c.Boot - 100) * 2, 80, 565);
                var tint = Color.FromArgb(c.Tint);
                var skin = c.Skin switch
                {
                    1 => Color.FromArgb(255, 218, 196), 2 => Color.FromArgb(191, 126, 87),
                    3 => Color.FromArgb(124, 73, 52), 4 => Color.FromArgb(79, 45, 37), 5 => Color.FromArgb(132, 66, 43),
                    _ => Color.FromArgb(236, 173, 141)
                };
                // Koordinaten der Taille und des Ausschnitts im jeweiligen Motiv.
                int center = i switch { 2 => 427, 3 => 367, 4 => 385, 5 => 926, _ => w / 2 };
                float stretch = Math.Clamp(c.Chest - 100, -25, 100) / 100f;
                float raise = !legs && i >= 2 ? Math.Clamp(c.ChestHeight - 100, -50, 100) * .32f : 0;
                float thickness = Math.Clamp(c.Thickness - 100, -40, 100) / 100f;
                for (int y = 0; y < h; y++)
                {
                    int sy = y;
                    if (legs && y < 600)
                        sy = y < edge ? y * cuff / edge : cuff + (y - edge) * (600 - cuff) / (600 - edge);
                    // Schaft und Wade verlaufen zum Schuh hin schmaler. Die Fußlänge bleibt unverändert.
                    float legWidth = 1 + thickness * Math.Clamp((600 - sy) / 280f, 0, 1);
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
                            if (i >= 2) falloff *= 1 - .38f * Math.Max(0, stretch - .35f);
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
                        if (c.Corset && !legs && i is >= 2 and <= 4 && sy > 641 && sx > center - 163 &&
                            (i == 3 ? r > g : g > r * .29f && g > b)) continue;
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
                            float axis = i == 2 ? 218 - sy * .06f : 237 - sy * .09f;
                            float light = Math.Clamp(1.05f - .35f * Square((sx - axis - 12) / 75), .52f, 1.05f);
                            var color = c.Stockings == 2 ? skin : tint;
                            r = color.R * light; g = color.G * light; b = color.B * light;
                        }
                        else if (!legs && c.Skin is > 0 and < 5 && r > g && g > b && g > r * .39f && b > g * .53f
                            && (IsSkin(i, sx, sy, r, g, b) || c.Corset && sy > 240 &&
                                (i == 5 ? sx is > 810 and < 1280 && sy < 630 : sy > 645 || sx < center || i == 3 && sx > 515)))
                        {
                            float light = (.55f * r + .45f * g) / 208;
                            r = skin.R * light; g = skin.G * light; b = skin.B * light;
                        }
                        else if (legs && c.BootMode != 0 && sy >= (i == 0 ? 505 : cuff))
                        {
                            float light = (r + g + b) / 3;
                            light = i == 3 ? MathF.Pow(light / 255, 3) * 1.35f :
                                MathF.Sqrt(light / (i == 2 ? 80 : 68));
                            Dye(c.BootMode, c.BootColor, light, sx, sy, ref r, ref g, ref b);
                        }
                        else if ((c.Fabric != 0 || c.ClothMode != 0) && (!legs || i == 0 && sy < cuff)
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
                            float shine = c.Fabric != 2 ? 0 : 96 * MathF.Pow(MathF.Max(0,
                                MathF.Cos((sy + .0018f * Square(sx - center) - 388) * .046f)), 12);
                            float gain = c.Fabric switch { 1 => .78f, 2 => 1.18f, _ => 1 };
                            r = r * gain + shine; g = g * gain + shine * .78f; b = b * gain + shine * .86f;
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
