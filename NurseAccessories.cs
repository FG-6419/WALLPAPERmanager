using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap>[] NurseItems =
    {
        new(() => NurseItem(10)), new(() => NurseItem(11)), new(() => NurseItem(12))
    };

    private static void DrawNurseItem(Graphics g, int item) =>
        g.DrawImage(NurseItems[item-10].Value, new RectangleF(-12, -24, 28, 48));

    private static Bitmap NurseItem(int item)
    {
        var image = new Bitmap(168,288);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(72,144);
        using var dark = new Pen(Color.FromArgb(34,40,59), 4);
        using var shine = new Pen(Color.White, 2);
        using var steel = new Pen(Color.LightSteelBlue, 6);
        using var rubber = new Pen(Color.FromArgb(16,54,76), 10) { EndCap=LineCap.Round, StartCap=LineCap.Round };
        using var glint = new Pen(Color.CadetBlue, 2);
        using var glass = new LinearGradientBrush(new Point(-32,0), new Point(32,0), Color.White, Color.SteelBlue)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = new[]{0f,.16f,.52f,1f},
                Colors = new[]{Color.LightSteelBlue,Color.White,Color.AliceBlue,Color.SlateGray}
            }
        };
        if (item == 10)
        {
            g.RotateTransform(20);
            g.DrawLine(dark,0,-141,0,-94);
            g.DrawLine(shine,1,-141,1,-94);
            g.FillRectangle(Brushes.DeepPink,-7,-100,14,18);
            g.FillRectangle(glass,-15,-84,30,87);
            g.DrawRectangle(dark,-15,-84,30,87);
            g.FillRectangle(Brushes.Crimson,-12,-81,24,55);
            g.DrawLine(shine,-8,-78,-8,-8);
            for (int i=0;i<8;i++) g.DrawLine(dark,14,-73+i*9,i%2==0 ? 1 : 7,-73+i*9);
            g.FillRectangle(Brushes.DarkSlateGray,-13,-26,26,7);
            g.DrawLine(steel,0,-18,0,24);
            g.DrawLine(steel,-24,3,24,3);
            g.DrawLine(steel,-16,24,16,24);
            g.DrawLine(shine,-24,1,24,1);
        }
        else if (item == 11)
        {
            foreach (int side in new[]{-1,1})
            {
                int x = side*34;
                g.DrawBezier(steel, x/2,-69,x*2,-87,x,-24,0,-15);
                g.DrawBezier(shine, x/2,-70,x*2,-88,x,-25,0,-16);
                g.DrawLine(rubber,x/2,-69,x/2+side*7,-72);
                g.DrawLine(rubber,x/2,-30,0,-14);
            }
            g.DrawBezier(rubber,0,-15,-28,126,69,105,49,32);
            g.DrawBezier(glint,-2,-15,-30,126,67,105,47,32);
            g.FillEllipse(Brushes.MidnightBlue,27,8,42,42);
            g.DrawEllipse(steel,30,11,36,36);
            g.FillEllipse(Brushes.Gainsboro,36,17,24,24);
            g.DrawArc(shine,32,13,32,32,175,135);
        }
        else
        {
            g.DrawEllipse(steel,-10,-11,20,27);
            g.DrawBezier(rubber,0,78,-14,149,69,148,59,46);
            g.DrawBezier(glint,-2,78,-16,149,67,148,57,46);
            g.FillRectangle(glass,53,22,12,32);
            g.FillEllipse(Brushes.Teal,53,18,12,12);
            g.FillRectangle(Brushes.Teal,-8,73,16,18);
            using var bag = new GraphicsPath();
            bag.AddBezier(-30,25,-30,5,30,5,30,25);
            bag.AddBezier(30,25,32,78,32,78,0,81);
            bag.AddBezier(0,81,-32,78,-32,78,-30,25);
            g.FillPath(glass,bag);
            g.DrawPath(dark,bag);
            g.FillRectangle(Brushes.DeepSkyBlue,-26,34,52,31);
            g.FillEllipse(Brushes.DeepSkyBlue,-25,53,50,21);
            g.DrawLine(shine,-20,22,-20,61);
            for(int y=29;y<=62;y+=8) g.DrawLine(dark,16,y,27,y);
            g.FillRectangle(Brushes.Crimson,-4,36,8,25);
            g.FillRectangle(Brushes.Crimson,-12,44,24,8);
        }
        return image;
    }
}
