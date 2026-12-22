using System.Drawing.Imaging;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Shoes = new(() => LoadSheet("Shoes.png"));
    private static readonly Lazy<Bitmap> BunnySheet = new(() => LoadSheet("Bunny.png"));
    private static readonly Lazy<Bitmap> Hands = new(() => LoadSheet("Hands.png"));
    private static readonly Lazy<Bitmap> Props = new(() => LoadSheet("Props.png"));
    private static readonly Lazy<Bitmap> Sign = new(() => LoadSheet("Sign.png"));

    private static readonly Lazy<Bitmap> PoliceItems = new(() => LoadSheet("SceneOfficerItems.png"));

    private static readonly Lazy<Bitmap> CyberItems = new(() =>
    {
        using var source = LoadSheet("WorldGear.png");
        return Textures.Downsample(source,600,600);
    });

    private static void DrawCyberItem(Graphics g, in Pose pose, int item, float x, float y)
    {
        var state = g.Save();
        g.TranslateTransform(x,y);
        float swing = MathF.Sin(pose.Phase)*pose.Walk;
        var sheet = CyberItems.Value;
        if (item == 16)
        {
            g.RotateTransform(14+5*swing);
            g.DrawImage(sheet,new RectangleF(-6.5f,-49,12.5f,60),new RectangleF(0,0,125,600),GraphicsUnit.Pixel);
        }
        else if (item == 17)
        {
            g.RotateTransform(6+3*swing);
            g.DrawImage(sheet,new RectangleF(-8,-33,15,42),new RectangleF(128,70,187.5f,525),GraphicsUnit.Pixel);
            float pulse = .5f+.5f*MathF.Sin(4*pose.Time);
            Ellipse(g,Color.FromArgb((int)(86*pulse),0,241,255),0,-25,4,6);
            using var ring = new Pen(Color.FromArgb((int)(130+90*pulse),Color.Cyan),.42f);
            g.DrawEllipse(ring,-5,-26+3*pulse,10,1.3f);
        }
        else
        {
            g.RotateTransform(7*swing+4*MathF.Sin(pose.Time*2.6f));
            g.DrawImage(sheet,new RectangleF(-10,-1,20,27),new RectangleF(315,130,285,385),GraphicsUnit.Pixel);
        }
        g.Restore(state);
    }

    private static void DrawPoliceItem(Graphics g, in Pose pose, float x, float y)
    {
        var state = g.Save();
        g.TranslateTransform(x, y);
        var sheet = PoliceItems.Value;
        if (pose.Outfit!.Accessory == 14)
        {
            g.RotateTransform(20 + 4 * MathF.Sin(pose.Phase) * pose.Walk);
            g.DrawImage(sheet, new RectangleF(-7.75f,-26,15.5f,32),
                new RectangleF(0,0,sheet.Width * .48f,sheet.Height), GraphicsUnit.Pixel);
        }
        else
        {
            g.RotateTransform(9 * MathF.Sin(pose.Time*3.2f) + 10 * pose.Walk * MathF.Sin(pose.Phase-.6f));
            g.DrawImage(sheet, new RectangleF(-5.4f,-.5f,10.8f,23),
                new RectangleF(sheet.Width*.47f,0,sheet.Width*.47f,sheet.Height), GraphicsUnit.Pixel);
        }
        g.Restore(state);
    }

    // Position relativ zur Hand, innerhalb derselben Transformation wie der Oberkörper.
    private static void DrawAccessory(Graphics g, in Pose pose, int id, float x, float y)
    {
        int item = pose.Outfit?.Hand(id) ?? 0;
        if (item is 0 or 6) return;
        var state = g.Save();
        g.TranslateTransform(x, y);
        if (item == 13) DrawCutlass(g);
        else if (item is >= 10 and <= 12) DrawNurseItem(g, item);
        else if (item is >= 7 and <= 9)
        {
            g.RotateTransform(pose.TrayTilt);
            DrawTray(g, item);
        }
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

    private static void DrawCutlass(Graphics g)
    {
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var blade = new System.Drawing.Drawing2D.GraphicsPath();
        blade.AddBezier(-.7f,-3, 1,-11, 6,-18, 12,-23);
        blade.AddBezier(12,-23, 10,-17, 5,-15, 1,-3);
        blade.CloseFigure();
        using var steel = new System.Drawing.Drawing2D.LinearGradientBrush(
            new PointF(0,-3),new PointF(12,-23),Color.SlateGray,Color.WhiteSmoke);
        using var edge = new Pen(Color.FromArgb(45,54,76),.34f);
        using var shine = new Pen(Color.White,.32f);
        using var brass = new Pen(Color.Goldenrod,.83f);
        g.FillPath(steel,blade);
        g.DrawPath(edge,blade);
        g.DrawBezier(shine,.64f,-3,4.6f,-15,9.5f,-17,11.6f,-22);
        g.DrawBezier(brass,-2.8f,-3.6f,6,-3.8f,5,4,-.9f,3.8f);
        g.DrawLine(brass,-2.6f,-3.6f,3.3f,-2.2f);
        g.DrawLine(shine,-2.4f,-3.9f,2.7f,-2.7f);
        Ellipse(g,Gold,-1,3.7f,1,1);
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
