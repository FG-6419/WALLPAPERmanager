using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> BootPhoto = new(() => LoadSheet("SceneSkate.png"));

    internal sealed partial class Textures
    {
        private Bitmap? skate;
        private (int, int, bool) skateKey;

        public Bitmap RollerBoot(Costume c)
        {
            var key = (c.BootMode, c.BootColor, c.MetallicShoes());
            if (skate != null && skateKey == key) return skate;
            skate?.Dispose();
            skate = new Bitmap(320, 320);
            using (var canvas = Graphics.FromImage(skate))
            {
                canvas.InterpolationMode = InterpolationMode.HighQualityBicubic;
                canvas.DrawImage(BootPhoto.Value, 0, 0, 320, 320);
            }
            // Nur das Leder färben. Schnürsenkel, Achsen und Rollen behalten ihr Material.
            if (c.BootMode != 0 || c.MetallicShoes())
            {
                for (int y = 0; y < 203; y++)
                for (int x = 0; x < skate.Width; x++)
                {
                    var color = skate.GetPixel(x, y);
                    if (color.A == 0 || color.GetBrightness() > .58f) continue;
                    float r = color.R, g = color.G, b = color.B;
                    ShoeColor(c, ref r, ref g, ref b);
                    static int Channel(float value) => Math.Clamp((int)value, 0, 255);
                    skate.SetPixel(x, y, Color.FromArgb(color.A, Channel(r), Channel(g), Channel(b)));
                }
            }
            skateKey = key;
            return skate;
        }
    }

    private static void Skate(Graphics g, Bitmap boot, float ankle, float time, bool far)
    {
        var state = g.Save();
        g.TranslateTransform(ankle - 3.4f, 103);
        void Draw() => g.DrawImage(boot, new PointF[] { new(0,0), new(16,0), new(0,16) },
            new RectangleF(0,0,boot.Width,boot.Height), GraphicsUnit.Pixel, far ? FarLeg.Value : null);
        Draw();
        // Drehende Radkerne, feste Achsen und Reflexe auf der Außenkante.
        foreach (float x in new[] { 3f, 11.46f })
        {
            var wheel = g.Save();
            using var circle = new GraphicsPath();
            circle.AddEllipse(x-1.42f, 12.62f, 2.84f, 2.84f);
            g.SetClip(circle, CombineMode.Intersect);
            g.TranslateTransform(x, 14.04f);
            g.RotateTransform(time * 720 % 360);
            g.TranslateTransform(-x, -14.04f);
            Draw();
            g.Restore(wheel);
        }
        g.Restore(state);
    }
}
