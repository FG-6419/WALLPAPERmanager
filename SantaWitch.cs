using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    public static readonly SizeF BroomSize = new(318, 166);
    private static readonly Lazy<Bitmap> BroomSheet = new(() => LoadSheet("Broom.png"));

    public static void DrawBroom(Graphics g, in Pose pose)
    {
        var state = g.Save();
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        float bob = MathF.Sin(pose.Time * 3) * 2;
        for (int i = 0; i < 32; i++)
        {
            float age = (pose.Time * .85f + i / 32f) % 1;
            float x = 89 - 83 * age;
            float y = 116 + bob + MathF.Sin(i * 2.4f + age * 5) * (5 + age * 12);
            Sparkle(g, Color.FromArgb((int)(220 * (1 - age)), i % 3 == 0 ? Color.White : i % 2 == 0 ? Color.Plum : Color.LightSkyBlue),
                x, y, (1 - age) * (2 + i % 4));
        }
        var image = pose.Textures?.Body(Wardrobe.Broom, pose.Outfit!) ?? BroomSheet.Value;
        g.DrawImage(image, new RectangleF(48, 16 + bob, 264, 132));
        g.Restore(state);
    }

    private static readonly Lazy<Bitmap> WitchCorset = new(() => LoadSheet("WitchCorset.png"));
    private static readonly Lazy<Bitmap> WitchSheet = new(() => LoadSheet("Witch.png"));

    internal sealed partial class Textures
    {
        private static Bitmap WitchBody(Costume c, bool bunny)
        {
            // Der Kopf des zweiten Motivs liegt 28 Pixel weiter links.
            var result = new Bitmap(768, 1024);
            using (var g = Graphics.FromImage(result))
            {
                if (bunny)
                {
                    int left = c.Hat ? 80 : 741;
                    // Beide Varianten teilen dieselbe Saumkontur. Die gemalten
                    // Oberschenkel unterhalb der Beinausschnitte bleiben transparent.
                    using var bodice = new System.Drawing.Drawing2D.GraphicsPath();
                    bodice.AddLines(new PointF[] { new(0, 0), new(768, 0), new(768, 948), new(570, 950) });
                    bodice.AddBezier(570, 950, 525, 971, 481, 999, 461, 1024);
                    bodice.AddLine(461, 1024, 434, 1024);
                    bodice.AddBezier(434, 1024, 393, 968, 310, 956, 244, 975);
                    bodice.AddLine(244, 975, 0, 975);
                    bodice.CloseFigure();
                    g.SetClip(bodice);
                    g.DrawImage(BunnySheet.Value, new Rectangle(55, 0, 670, 1024), left, 0, 670, 980, GraphicsUnit.Pixel);
                }
                else
                {
                    g.SetClip(new Rectangle(c.Hat ? 0 : 28, 0, c.Hat ? 768 : 740, 1024));
                    var sheet = c.Corset ? WitchCorset : WitchSheet;
                    g.DrawImageUnscaled(sheet.Value, c.Hat ? 0 : -740, 0);
                }
            }
            if (c.ChestVolume == 100 && c.Chest == 100 && c.ChestHeight == 100 && c.HairStyle == 0 && c.HairTone <= 1 &&
                c.ClothMode == 0 && c.HatMode <= 0 && c.Skin == 0 && c.Fabric == 0 && c.Transparency == 0) return result;

            var data = result.LockBits(new Rectangle(0, 0, 768, 1024), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var src = new int[768 * 1024];
                var dst = new int[src.Length];
                Marshal.Copy(data.Scan0, src, 0, src.Length);
                var tone = c.Skin switch
                {
                    1 => Color.Bisque, 2 => Color.FromArgb(188, 127, 93), 3 => Color.Sienna,
                    4 => Color.FromArgb(79, 45, 37), _ => Color.FromArgb(132, 66, 43)
                };
                for (int y = 0; y < 1024; y++)
                for (int x = 0; x < 768; x++)
                {
                    float band = Math.Max(0, 1 - Square((y - (bunny ? 613 : 563)) / 179f));
                    float weight = band * Math.Clamp((x - (bunny ? 240 : 295)) / 90f, 0, 1) * Math.Clamp(((bunny ? 606 : 743) - x) / 123f, 0, 1);
                    int sy = y + (int)(weight * (c.ChestHeight - 100) * .43f);
                    int sx = (int)MathF.Round(x - weight * (x - (bunny ? 415 : 475)) * (c.Chest - 100) * .0036f);
                    if (c.ChestVolume != 100)
                        ShapeVolume(ref sx, ref sy, c.ChestVolume, bunny ? 420 : 516, bunny ? 613 : 565, bunny ? 155 : 238, 164);
                    bool hat = bunny ? c.Hat && y < 202 : c.Hat && (y < 202 || y < 250 && x > 350 && y < 208 + (x - 350) * .45f ||
                        y < 384 && (x < 350 - (y - 200) * .45f || x > 528 + (y - 230) * .35f));
                    if (bunny && !hat && c.HairStyle != 0 && y is > 175 and < 300)
                        sx += (int)((x - 400) * (c.HairStyle == 1 ? .13f : -.13f) * (1 - Square((y - 238) / 63f)));
                    if (!bunny && !hat && c.HairStyle != 0 && y > 235 && y < 479 && x < 361)
                    {
                        float blend = 1 - Square((y - 357) / 122f);
                        sx += (int)((361 - x) * blend * (c.HairStyle == 1 ? -.23f : .23f));
                    }
                    if ((uint)sx >= 768 || (uint)sy >= 1024) continue;
                    int pixel = src[sy * 768 + sx];
                    if ((pixel >>> 24) == 0) continue;
                    float r = pixel >> 16 & 255, g = pixel >> 8 & 255, b = pixel & 255;
                    float light = (r + g + b) / 3;
                    if (hat)
                    {
                        if (c.HatMode > 0) Dye(c.HatMode, c.HatColor, MathF.Sqrt(light / 114), sx, sy, ref r, ref g, ref b);
                    }
                    else if (r > g * 1.08f && r > b && r > 55)
                    {
                        if (c.Skin > 0)
                        {
                            float shade = light / 179;
                            r = tone.R * shade; g = tone.G * shade; b = tone.B * shade;
                        }
                    }
                    else if (bunny ? sy < 287 : sy < 425 || sy < 810 && sx is > 240 and < 360 && b < g * 1.27f ||
                        sy < 563 && sx is > 480 and < 668 && b < g * 1.3f)
                    {
                        dst[y * 768 + x] = HairShade(pixel, 1, c);
                        continue;
                    }
                    else
                    {
                        if (c.ClothMode > 0) Dye(c.ClothMode, c.ClothColor, MathF.Sqrt(light / 90), sx, sy, ref r, ref g, ref b);
                        float gain = c.Fabric switch { 1 => .77f, _ => 1 };
                        r *= gain; g *= gain; b *= gain;
                        Material(c.Fabric,src,768,sx,sy,ref r,ref g,ref b);
                        Sheer(pixel, c, ref r, ref g, ref b);
                    }
                    dst[y * 768 + x] = pixel & unchecked((int)0xff000000) | Byte(r) << 16 | Byte(g) << 8 | Byte(b);
                }
                Marshal.Copy(dst, 0, data.Scan0, dst.Length);
            }
            finally { result.UnlockBits(data); }
            return result;
        }
    }
}
