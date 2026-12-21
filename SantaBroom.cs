using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private static readonly Lazy<Bitmap> BroomCorset = new(() => LoadSheet("BroomCorset.png"));
        private static readonly Lazy<Bitmap> BroomHair = new(() => LoadSheet("BroomHair.png"));

        // Beide Flugmotive haben dieselben Ankerpunkte auf 1774 × 887 Pixeln.
        private static Bitmap BroomBody(Costume c)
        {
            var source = c.Corset ? BroomCorset.Value : c.Hat ? BroomSheet.Value : BroomHair.Value;
            var result = source.Clone(new Rectangle(Point.Empty, source.Size), PixelFormat.Format32bppArgb);
            if (c.Corset && !c.Hat)
            {
                // Die Haarvariante bis zum Halsband einsetzen, die Corsage bleibt unverändert.
                using var canvas = Graphics.FromImage(result);
                canvas.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                canvas.SetClip(new Rectangle(0, 0, result.Width, 275));
                canvas.DrawImageUnscaled(BroomHair.Value, 0, 0);
            }
            if (c == new Costume(Hat: c.Hat, Corset: c.Corset)) return result;

            int w = result.Width, h = result.Height;
            var data = result.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                var src = new int[w * h];
                Marshal.Copy(data.Scan0, src, 0, src.Length);
                var dst = (int[])src.Clone();
                var skin = c.Skin switch
                {
                    1 => Color.Bisque, 2 => Color.FromArgb(188, 127, 93), 3 => Color.Sienna,
                    4 => Color.FromArgb(79, 45, 37), 5 => Color.FromArgb(132, 66, 43),
                    _ => Color.FromArgb(221, 163, 141)
                };
                float offset = Math.Clamp(c.LegOffset, -10, 10) * 2.8f;
                float length = (c.Legs - 100) * 2.45f;
                float cuff = 865 + (c.Boot - 100) * .94f;
                float volume = c.HairStyle switch { 1 => .68f, 2 => 1.36f, _ => 1 };
                for (int y = 0; y < h; y++)
                for (int x = 155; x < 1370; x++)
                {
                    float u = x, v = y;
                    if (y is >= 130 and < 490 && x < 900 && volume != 1)
                    {
                        float blend = Math.Clamp((y - 160) / 90f, 0, 1) * Math.Clamp((490 - y) / 60f, 0, 1);
                        u = 900 + (x - 900) / (1 + blend * (volume - 1));
                    }
                    if (y is > 270 and < 490 && x is > 975 and < 1320)
                    {
                        float weight = Math.Max(0, 1 - Square((y - 378) / 108f)) *
                            Math.Clamp((x - 975) / 65f, 0, 1) * Math.Clamp((1320 - x) / 140f, 0, 1);
                        u -= weight * (x - 1028) * (c.Chest - 100) * .004f;
                        v += weight * (c.ChestHeight - 100) * .31f;
                    }
                    // Die Oberschenkel liegen vor dem Stiel. Die Stiefel beginnen darunter.
                    if (y > 595 && x < 1170)
                    {
                        u -= offset * Math.Clamp((y - 595) / 106f, 0, 1) * Math.Clamp((1170 - x) / 90f, 0, 1);
                        float knee = Math.Clamp((y - 630) / 100f, 0, 1) * Math.Clamp((x - 875) / 145f, 0, 1)
                            * Math.Clamp((1170 - x) / 70f, 0, 1);
                        u -= knee * ((c.Thickness - 100) * .31f + length * .15f);
                        if (y > 701)
                        {
                            float strength = Math.Clamp((y - 701) / 12f, 0, 1);
                            float ankle = 600 - length;
                            float mapped = u < ankle ? u + length : u < cuff ?
                                600 + (u - ankle) * 265 / (cuff - ankle) : u < 1000 ?
                                865 + (u - cuff) * 135 / (1000 - cuff) : u;
                            u += (mapped - u) * strength;
                            float shaft = Math.Clamp((u - 540) / 130f, 0, 1) * Math.Clamp((1160 - u) / 130f, 0, 1);
                            float thickness = (c.Thickness - 100) * .0034f;
                            v = 701 + (y - 701) / (1 + shaft * thickness);
                            v += Math.Max(0, y - 822) * Math.Max(0, thickness) * shaft * 1.6f;
                            // Beide schmalen Absätze zeigen in Flugrichtung nach hinten.
                            if (u < 630 && y < 794)
                            {
                                float heel = Math.Clamp((794 - y) / 20f, 0, 1);
                                float pivot = y < 740 ? 582 : 514;
                                if (u < pivot) u = pivot + (u - pivot) / (1 + .005f * (c.Heel - 100) * heel);
                            }
                        }
                    }
                    int sx = (int)MathF.Round(u), sy = (int)MathF.Round(v);
                    if (c.ChestVolume != 100)
                        ShapeVolume(ref sx, ref sy, c.ChestVolume, 1066, 384, 132, 103);
                    int k = y * w + x;
                    int pixel = (uint)sx < w && (uint)sy < h ? src[sy * w + sx] : 0;
                    // Borsten und Stiel bleiben an ihrem Platz, auch wenn der Fuß davor schwingt.
                    if (y > 701 && (x < 534 || sx < 534))
                    {
                        int background = src[k];
                        bool wood = (background >> 16 & 255) > (background & 255);
                        bool sampleWood = (pixel >> 16 & 255) > (pixel & 255);
                        if (wood && (pixel >>> 24) < 110) continue;
                        if (sx < 534 && sampleWood)
                        {
                            if (!wood) dst[k] = 0;
                            continue;
                        }
                    }
                    dst[k] = pixel;
                    if ((pixel >>> 24) == 0) continue;
                    float r = pixel >> 16 & 255, g = pixel >> 8 & 255, b = pixel & 255;
                    float light = (r + g + b) / 3;
                    bool hat = c.Hat && sx >= 720 && (sy < 134 ||
                        sy < 162 && sx > 877 && sy < 132 + (sx - 895) * .53f ||
                        sy < 221 && sx < 905 - (sy - 134) * 1.35f || sy < 269 && sx > 1051);
                    bool face = sx is > 920 and < 1030 && sy is > 133 and < 270 && r > g * 1.08f;
                    bool hand = !c.Corset && sy is > 590 and < 683 && (sx is > 1140 and < 1238 || sx is > 1253 and < 1350)
                        && b > g * .68f && r > g * 1.12f;
                    if (hat)
                    {
                        if (c.HatMode > 0) Dye(c.HatMode, c.HatColor, MathF.Sqrt(light / 89), sx, sy, ref r, ref g, ref b);
                    }
                    else if (face || hand || sy is > 270 and < 453 && sx > (c.Corset ? 889 : 940) && r > g * 1.08f && r > b)
                    {
                        if (c.Skin > 0)
                        {
                            float shade = light / 175;
                            r = skin.R * shade; g = skin.G * shade; b = skin.B * shade;
                        }
                    }
                    else if (sy < 266 || sy < 482 && sx < 899 || sy < 316 && sx is > 1008 and < 1060)
                    {
                        dst[k] = HairShade(pixel, 1, c);
                        continue;
                    }
                    else if (sy > 702 && sx < 887 && (b >= r || light < 19))
                    {
                        if (c.BootMode > 0 || c.MetallicShoes()) ShoeColor(c, ref r, ref g, ref b);
                    }
                    else if (sy > (c.Corset ? 574 : 592) && sx > (c.Corset ? 690 : 721) && sx < 1095 && r >= b && b > g * .84f)
                    {
                        if (c.Stockings != 0)
                        {
                            var tights = c.Stockings == 4 ? Garter(c, skin, sy - 648, 1050 - sx) : Hosiery(c, skin, sy, 1050 - sx);
                            float shade = Math.Clamp(light / 75, .24f, 1.2f);
                            r = tights.R * shade; g = tights.G * shade; b = tights.B * shade;
                        }
                    }
                    else if (sx > 620 && sy < (c.Corset ? 685 : 665) && b >= r)
                    {
                        if (c.ClothMode > 0) Dye(c.ClothMode, c.ClothColor, MathF.Sqrt(light / 90), sx, sy, ref r, ref g, ref b);
                        float gain = c.Fabric switch { 1 => .77f, _ => 1 };
                        r *= gain; g *= gain; b *= gain;
                        Material(c.Fabric,src,w,sx,sy,ref r,ref g,ref b);
                        Sheer(pixel, c, ref r, ref g, ref b);
                    }
                    dst[k] = pixel & unchecked((int)0xff000000) | Byte(r) << 16 | Byte(g) << 8 | Byte(b);
                }
                Marshal.Copy(dst, 0, data.Scan0, dst.Length);
            }
            finally { result.UnlockBits(data); }
            return result;
        }
    }
}
