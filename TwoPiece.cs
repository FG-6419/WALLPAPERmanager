using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private static readonly Lazy<Bitmap> Midriff = new(() => LoadSheet("Midriff.png"));

        // Koordinaten der Seitennähte auf den einzelnen Corsagen.
        // Die unteren Ecken liegen innen, wenn eine Hand die Hüfte verdeckt.
        private record struct Cut(int Top, int Bottom, int Left, int Right, int EndLeft, int EndRight);
        private static void DrawMidriff(Bitmap image, int id, Costume c)
        {
            Cut cut = id switch
            {
                Wardrobe.DriverIndex => new(394, 444, 937, 1059, 952, 1036),
                Wardrobe.Witch => new(700, 852, 401, 565, 399, 555),
                Wardrobe.Broom => new(478, 578, 900, 971, 848, 913),
                Wardrobe.Bunny => new(710, 884, 328, 529, 378, 501),
                Wardrobe.Nurse when c.Clinic => new(528, 634, 321, 473, 337, 463),
                Wardrobe.Nurse when c.BlueNurse => new(506, 625, 324, 479, 311, 485),
                Wardrobe.Nurse => new(500, 623, 337, 491, 332, 495),
                Wardrobe.Cat => new(521, 638, 326, 486, 371, 475),
                Wardrobe.Stewardess => new(535, 643, 301, 483, 341, 470),
                Wardrobe.Pirate => new(491, 598, 309, 459, 331, 453),
                Wardrobe.Waitress => new(536, 636, 302, 475, 321, 467),
                _ => new(461, 558, 355, 501, 331, 499)
            };
            var (top, bottom, left, right, endLeft, endRight) = cut;
            if (c.Bikini)
            {
                int extra = (bottom - top) / 6;
                top -= extra;
                bottom += extra;
                left -= 6;
                right += 6;
            }
            int mid = (top + bottom) / 2;
            using var path = new GraphicsPath();
            path.AddBezier(left, top, left+45, top+15, right-28, top+16, right, top-6);
            path.AddBezier(right, top-6, right-12, mid, endRight-8, mid, endRight, bottom);
            path.AddBezier(endRight, bottom, endRight-36, bottom+23, endLeft+45, bottom+2, endLeft, bottom-12);
            path.AddBezier(endLeft, bottom-12, endLeft+7, mid, left+13, mid, left, top);
            using var g = Graphics.FromImage(image);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            var tone = c.Skin switch
            {
                1 => Color.Bisque, 2 => Color.FromArgb(195,130,94),
                3 => Color.FromArgb(145,84,59), 4 => Color.FromArgb(91,52,40),
                5 => Color.FromArgb(137,73,55),
                _ when c.BlueNurse => Color.FromArgb(207,122,98),
                _ when id == Wardrobe.Waitress => Color.FromArgb(231,145,116),
                _ => Color.FromArgb(245,191,167)
            };
            using var attr = new ImageAttributes();
            attr.SetColorMatrix(new ColorMatrix { Matrix00 = tone.R / 244f, Matrix11 = tone.G / 167f, Matrix22 = tone.B / 120f });
            var state = g.Save();
            g.SetClip(path);
            var tex = Midriff.Value;
            g.DrawImage(tex, Rectangle.Ceiling(path.GetBounds()), 0, 0, tex.Width, tex.Height, GraphicsUnit.Pixel, attr);
            g.Restore(state);
            using var seam = new Pen(Color.FromArgb(135, 57, 25, 30), 2);
            g.DrawPath(seam, path);
            if (!c.Bikini) return;

            // Kontrastpaspeln und goldene Ringe an Oberteil und Hüftband.
            float scale = (right - left) / 175f;
            using var trim = new Pen(Color.Ivory, 5 * scale);
            using var gold = new Pen(Color.Goldenrod, 4 * scale);
            using var shine = new Pen(Color.LemonChiffon, 1.6f * scale);
            g.DrawBezier(trim, left, top, left+45, top+15, right-28, top+16, right, top-6);
            g.DrawBezier(trim, endRight, bottom, endRight-36, bottom+23, endLeft+45, bottom+2, endLeft, bottom-12);
            void Ring(float x, float y)
            {
                float r = 9 * scale;
                g.DrawEllipse(gold, x-r, y-r, 2*r, 2*r);
                g.DrawArc(shine, x-r, y-r, 2*r, 2*r, 175, 140);
            }
            Ring(left + (right-left)*.62f, top+10);
            Ring(endLeft + (endRight-endLeft)*.68f, bottom+9);
        }
    }
}
