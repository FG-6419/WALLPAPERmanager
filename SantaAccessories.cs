using System.Drawing.Imaging;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Shoes = new(() => LoadSheet("Shoes.png"));
    private static readonly Lazy<Bitmap> BunnySheet = new(() => LoadSheet("Bunny.png"));
    private static readonly Lazy<Bitmap> Hands = new(() => LoadSheet("Hands.png"));
    private static readonly Lazy<Bitmap> Props = new(() => LoadSheet("Props.png"));
    private static readonly Lazy<Bitmap> Sign = new(() => LoadSheet("Sign.png"));

    // Position relativ zur Hand, innerhalb derselben Transformation wie der Oberkörper.
    private static void DrawAccessory(Graphics g, in Pose pose, int id, float x, float y)
    {
        int item = pose.Outfit?.Hand(id) ?? 0;
        if (item is 0 or 6) return;
        var state = g.Save();
        g.TranslateTransform(x, y);
        if (item is >= 10 and <= 12) DrawNurseItem(g, item);
        else if (item is >= 7 and <= 9) DrawTray(g, item);
        else if (item == 5)
        {
            if (pose.Mirror) g.ScaleTransform(-1, 1);
            g.DrawImage(Sign.Value, new RectangleF(-10, -23, 20, 25));
        }
        else
        {
            var (left, width, w, h, offset) = item switch
            {
                1 => (72, 351, 12, 31, 26),
                2 => (429, 588, 23, 32, 24),
                3 => (1040, 504, 21, 22, 16),
                _ => (1558, 614, 24, 26, 13)
            };
            g.DrawImage(Props.Value, new RectangleF(-w / 2f, -offset, w, h),
                new RectangleF(left, 0, width, 724), GraphicsUnit.Pixel);
        }
        g.Restore(state);
    }

    internal sealed partial class Textures
    {
        private static Bitmap FreeHand(int id, Costume c)
        {
            bool man = id < 2;
            int left = man ? 724 : c.Corset ? 1404 : 0;
            var image = new Bitmap(724, 724);
            using (var g = Graphics.FromImage(image))
            {
                // Den halbtransparenten weißen Lichtsaum des Bildstreifens ausblenden.
                using var attr = new ImageAttributes();
                attr.SetColorMatrix(new ColorMatrix { Matrix33 = 9, Matrix43 = -7.8f });
                int start = !man && c.Corset ? 48 : 0;
                g.DrawImage(Hands.Value, new Rectangle(start, 0, 724 - start, 724),
                    left + start, 0, 724 - start, 724, GraphicsUnit.Pixel, attr);
                if (!c.Hat)
                {
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                    if (man) g.DrawImage(MenHair.Value, new Rectangle(80, 0, 500, 177), 480, 0, 459, 177, GraphicsUnit.Pixel);
                    else g.DrawImage(WomenHair.Value, new Rectangle(0, 0, 724, 244), 37, 0, 724, 244, GraphicsUnit.Pixel);
                }
            }
            Customize(image, man ? 1 : 2, c, false);
            return image;
        }
    }
}
