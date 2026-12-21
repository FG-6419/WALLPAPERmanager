using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        public static int OutfitTone(int id, Costume c) => id switch
        {
            Wardrobe.Nurse when c.Clinic => 1,
            Wardrobe.Nurse when c.BlueNurse => 3,
            Wardrobe.Stewardess => c.Burgundy ? 2 : 3,
            Wardrobe.Pirate => 4,
            Wardrobe.Waitress or Wardrobe.Police => 1,
            _ => NaturalTone(id,c.Skin)
        };

        public static int NaturalTone(int i, int skin) => i == Wardrobe.Nurse ? 8 : i == Wardrobe.Cat ? 5 : i < 2 ? 5 : i is Wardrobe.Witch or Wardrobe.Broom or Wardrobe.Bunny || skin == 5 ? 1 :
            i switch { 3 => 3, 4 => 4, _ => 2 };

        private static bool HatCloth(int i, int x, int y, float r, float g, float b)
        {
            if (i == 5 && (x < 730 || x > 970 || y > 135)) return false;
            if (i < 2 && (y > 143 || x > (i == 0 ? 295 : 265))) return false;
            if (i is >= 2 and <= 4 && (y > 160 || y > 97 && x > (i == 2 ? 357 : 312))) return false;
            return i == 3 ? g > r * 1.35f && g > b * 1.12f : r > g * 2.4f && r > b * 1.4f;
        }

        // Horizontale Grenzen der Haare relativ zum Gesicht. Der Zopf reicht über die Schulter.
        private static bool HairPixel(int i, int x, int y, int pixel, bool hat)
        {
            if ((pixel >>> 24) < 14) return false;
            int r = pixel >> 16 & 255, g = pixel >> 8 & 255, b = pixel & 255;
            if (hat && HatCloth(i, x, y, r, g, b)) return false;
            if (i < 2)
            {
                if (i == 1) x += 27;
                if (x < 136 || x > 410 || y > 294 || y > 188 && x < 207) return false;
                if (hat && (y < 65 || x < 165 && y < 211 || y < 137 - (x - 146) * .54f)) return false;
                return r - b < 74 && r - g < 39 && g > 55 && b > 45;
            }
            if (i == 5)
            {
                if (x < 461 || x > 1010 || y > 344 || x > 823 && y > 231 || x < 680 && y > 252) return false;
                if (hat && (y < 62 && x > 700 || x > 698 && x < 767 && y < 167 && r > 105)) return false;
                if (x < 663 && (g > b * 1.65f || r > g * 2.65f)) return false;
                if (x > 846 && x < 969 && y > 74 + Math.Abs(x - 930) / 2 && (r > g * 1.26f || g > 94)) return false;
                return g < 170 && r < 217 && r < g * 2.65f + 12;
            }

            x += i switch { 3 => 51, 4 => 45, _ => 0 };
            if (x < 239 || x > 562 || y > 510) return false;
            if (hat && (y < 78 || x < 331 && y < 208 || y < 155 - (x - 331) * .64f)) return false;
            if (y > 268)
            {
                if (i == 3)
                {
                    if (Math.Abs(x - (y < 353 ? 342 + (y - 268) * .55f : 389 - (y - 353) * .32f)) > (y > 466 ? 24 : 34)) return false;
                    if (g > r * 1.25f) return false;
                }
                else if (y > 445 || x > Math.Max(304, 382 - (y - 268) * .85f) || x < 242 ||
                    r > g * 3 && b > g * .84f || r > 96 && g > r * .49f && b > g * .61f) return false;
            }
            if (y >= 103 && y < 270)
            {
                float left = y < 170 ? 465 - (y - 103) * 1.14f : 389 + Math.Max(0, y - 194) * .43f;
                if (x >= left && x <= 501 - Math.Max(0, y - 195) * .24f) return false;
                if (x > 520 && y > 201 && i == 3) return false;
            }
            return !hat || r < 217 || b < 165;
        }

        private static int HairShade(int pixel, int natural, Costume c)
        {
            if (c.HairTone == 0 || c.HairTone == natural) return pixel;
            var target = c.HairTone switch
            {
                1 => Color.FromArgb(26, 22, 26), 2 => Color.FromArgb(99, 55, 37),
                3 => Color.FromArgb(230, 178, 103), 4 => Color.FromArgb(178, 62, 24),
                5 => Color.FromArgb(216, 212, 207), 7 => Color.Teal, 8 => Color.FromArgb(242,164,188), _ => Color.FromArgb(c.HairColor)
            };
            float luminance = ((pixel >> 16 & 255) * .38f + (pixel >> 8 & 255) * .48f + (pixel & 255) * .14f);
            float light = luminance / (natural switch { 1 => 51f, 2 => 72f, 3 => 180f, 4 => 95f, 7 => 91f, 8 => 192f, _ => 216f });
            float shine = Math.Max(0, light - .92f) * 59;
            light = Math.Min(1.13f, light);
            return (pixel & unchecked((int)0xff000000)) | Byte(target.R * light + shine) << 16 |
                Byte(target.G * light + shine) << 8 | Byte(target.B * light + shine);
        }

        private static bool[]? StyleHair(int[] pixels, int w, int h, int i, Costume c)
        {
            int natural = NaturalTone(i, c.Skin);
            if (c.HairStyle == 0 && c.HairTone == 0) return null;
            var mask = new bool[pixels.Length];
            int bottom = Math.Min(h, i == 5 ? 345 : i < 2 ? 295 : 511);
            for (int y = 0; y < bottom; y++)
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x;
                if (!HairPixel(i, x, y, pixels[k], c.Hat)) continue;
                mask[k] = true;
                pixels[k] = HairShade(pixels[k], natural, c);
            }
            if (c.HairStyle is 1 or 2)
            {
                // Nur die äußere Silhouette bewegen, Gesicht und Mütze bleiben fest.
                var original = (int[])pixels.Clone();
                var before = (bool[])mask.Clone();
                int anchor = i switch { 0 => 224, 1 => 195, 2 => 394, 3 => 343, 4 => 349, _ => 858 };
                for (int y = 0; y < bottom; y++)
                {
                    float blend = Math.Clamp((y - (c.Hat ? 155 : 68)) / 85f, 0, 1);
                    if (i < 2) blend = Math.Clamp((y - 74) / 62f, 0, 1);
                    if (i == 5) blend = 1;
                    float width = 1 + blend * (c.HairStyle == 1 ? -.42f : i == 5 ? .13f : .45f);
                    for (int x = 0; x < anchor; x++)
                    {
                        int k = y * w + x;
                        if (!before[k] && (original[k] >>> 24) > 24) continue;
                        int sx = (int)MathF.Round(anchor + (x - anchor) / width);
                        int source = y * w + sx;
                        if (sx >= 0 && before[source])
                        {
                            pixels[k] = original[source];
                            mask[k] = true;
                        }
                        else if (before[k] && c.HairStyle == 1 && (i == 5 || y < 273 || x < anchor - 67))
                        {
                            pixels[k] = 0;
                            mask[k] = false;
                        }
                    }
                }
            }
            if (c.HairStyle == 3 && i is 2 or 4 or 5)
                AddBraid(pixels, mask, w, i, c, natural);
            return mask;
        }

        private static void AddBraid(int[] pixels, bool[] mask, int w, int i, Costume c, int natural)
        {
            // Der Zopf der Elfe dient als eigene Vordergrundebene.
            var sheet = Women.Value;
            var area = new Rectangle(990, 205, 150, 308);
            var data = sheet.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var row = new int[area.Width];
            try
            {
                var shade = c.HairTone == 0 ? c with { HairTone = natural } : c;
                for (int y = 0; y < area.Height; y++)
                {
                    Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                    float axis = y switch
                    {
                        < 66 => 39 + y * .57f,
                        < 135 => 76 + (y - 66) * .28f,
                        < 225 => 95 - (y - 135) * .22f,
                        _ => 72
                    };
                    float radius = y switch { < 64 => 25, < 137 => 24, < 208 => 16, < 256 => 11, _ => 17 };
                    for (int x = 0; x < row.Length; x++)
                    {
                        float edge = Math.Min(radius - Math.Abs(x - axis), Math.Min(y, 306 - y));
                        if (edge <= 0) continue;
                        int sample = row[x];
                        if ((sample >>> 24) < 80) continue;
                        if ((sample >> 8 & 255) > (sample >> 16 & 255))
                        {
                            if (y is < 217 or > 253) continue;
                            row[x] = unchecked((int)0xff81232a);
                        }
                        int dx = x + (i == 5 ? 762 : i == 2 ? 283 : 238);
                        int k = (y + (i == 5 ? 175 : 205)) * w + dx;
                        int value = y is >= 217 and <= 253 && row[x] != sample ? row[x] : HairShade(row[x], 3, shade);
                        float weight = Math.Min(1, edge / 6);
                        int old = pixels[k];
                        int Mix(int shift) => Byte((old >> shift & 255) * (1 - weight) + (value >> shift & 255) * weight);
                        pixels[k] = Mix(24) << 24 | Mix(16) << 16 | Mix(8) << 8 | Mix(0);
                        mask[k] = true;
                    }
                }
            }
            finally { sheet.UnlockBits(data); }
        }
    }
}
