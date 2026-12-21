using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static LinearGradientBrush Chrome(float y, float height, Color tint) =>
        new(new PointF(0, y), new PointF(0, y + height), Color.White, tint)
        {
            InterpolationColors = new ColorBlend
            {
                Positions = [0, .13f, .29f, .63f, .87f, 1],
                Colors = [Color.SlateGray, Color.White, Color.AliceBlue, tint, Color.FromArgb(32,45,68), Color.Silver]
            }
        };

    private static void Jet(Graphics g, float t)
    {
        using var trail = new LinearGradientBrush(new PointF(-73, 0), new PointF(1, 0),
            Color.Transparent, Color.FromArgb(200, 190, 224, 255));
        g.FillPolygon(trail, new PointF[] { new(-72,78), new(10,87), new(10,91), new(-72,100) });
        using var hull = Chrome(73, 26, Color.SteelBlue);
        using var wing = Chrome(88, 34, Color.RoyalBlue);
        using var tail = Chrome(53, 34, Color.MidnightBlue);
        g.FillPolygon(tail, new PointF[] { new(4,86), new(-12,53), new(-1,53), new(32,85) });
        using var emblem = new Pen(Color.Gold, 1.2f);
        g.DrawLine(emblem,-5,59,12,74);
        g.DrawLine(emblem,-5,62,7,74);
        using var shell = new GraphicsPath();
        shell.AddBezier(-3,84, 36,71, 103,67, 122,79);
        shell.AddBezier(122,79, 156,94, 135,99, 65,98);
        shell.AddBezier(65,98, 25,97, -12,91, -3,84);
        g.FillPath(hull, shell);
        using var stripe = new Pen(Color.Goldenrod, 1.5f);
        g.DrawBezier(stripe, 1,85, 52,94, 111,91, 135,87);
        g.FillPolygon(Brushes.MidnightBlue, new PointF[] {new(104,76),new(116,77),new(128,83),new(108,83)});
        for (int i = 0; i < 10; i++)
        {
            Ellipse(g, Color.MidnightBlue, 22+i*8,84,1.7f,2.1f);
            Ellipse(g, Color.LightSteelBlue, 21.6f+i*8,83.2f,.9f,.6f);
        }
        g.FillPolygon(wing, new PointF[] { new(42,89), new(78,90), new(8,121), new(-10,120) });
        g.DrawLine(stripe, -3,119,51,95);
        using var engine = Chrome(101,14,Color.SlateGray);
        g.FillRectangle(engine, 14,101,28,14);
        Ellipse(g,Color.LightSteelBlue,42,108,5,7);
        Ellipse(g,Color.FromArgb(19,31,53),42,108,4,5.7f);
        for (int i=0;i<8;i++)
        {
            float a = t*12 + i*MathF.PI/4;
            g.DrawLine(Pens.Gray,42,108,42+3*MathF.Cos(a),108+5*MathF.Sin(a));
        }
        Sparkle(g,Color.Red,-7,119,2+2*MathF.Sin(t*7));
        Sparkle(g,Color.White,-7,54,1+3*MathF.Max(0,MathF.Cos(t*7)));
    }

    private static void Injector(Graphics g, float t)
    {
        using var steel = Chrome(70, 30, Color.LightSteelBlue);
        using var serum = Chrome(74, 22, Color.DeepPink);
        using var needle = new Pen(Color.Silver, 1.3f);
        g.DrawLine(needle,115,85,166,85);
        g.FillRectangle(steel,-43,80,54,10);
        g.FillRectangle(steel,-46,71,6,28);
        g.FillRectangle(steel,0,66,5,38);
        g.FillRectangle(steel,5,72,103,26);
        Ellipse(g,Color.LightSteelBlue,108,85,3,13);
        g.FillRectangle(serum,20 + 6*MathF.Sin(t*2),74,84 - 6*MathF.Sin(t*2),22);
        g.FillRectangle(steel,108,79,14,12);
        using var plunger = new Pen(Color.FromArgb(52,37,59),3);
        float piston = 20 + 6*MathF.Sin(t*2);
        g.DrawLine(plunger,piston,74,piston,96);
        using var mark = new Pen(Color.FromArgb(175, 40, 10, 50), .8f);
        for (int i=0;i<20;i++) g.DrawLine(mark, 8+i*5,94,8+i*5,i%5==0?86:90);
        for (int i=0;i<7;i++)
        {
            float u = (t*.55f+i/7f)%1;
            var state = g.Save();
            g.TranslateTransform(-20-45*u,80-49*u+9*MathF.Sin(i*7));
            g.ScaleTransform(1-u*.6f,1-u*.6f);
            using var pink = new SolidBrush(Color.FromArgb((int)(255*(1-u)),255,68,135));
            using var heart = new GraphicsPath();
            heart.AddBezier(0,4,-10,-3,-3,-7,0,-3);
            heart.AddBezier(0,-3,3,-7,10,-3,0,4);
            g.FillPath(pink,heart);
            g.Restore(state);
        }
        Sparkle(g,Color.White,165,85,2+MathF.Sin(5*t));
    }

    private static void Champagne(Graphics g, float t)
    {
        using var glass = new GraphicsPath();
        glass.AddBezier(6,72,12,126,98,126,104,72);
        glass.AddBezier(104,72,97,63,13,63,6,72);
        using var rim = new Pen(Color.FromArgb(215,230,248,255),1.2f);
        using var crystal = new LinearGradientBrush(new PointF(6,0), new PointF(104,0), Color.White, Color.Transparent)
        {
            InterpolationColors = new ColorBlend {Positions=[0,.11f,.17f,.52f,.83f,1],
                Colors=[Color.LightBlue,Color.FromArgb(60,Color.White),Color.White,Color.FromArgb(45,Color.LightBlue),Color.FromArgb(110,Color.White),Color.SkyBlue]}
        };
        g.FillEllipse(crystal,29,143,52,9);
        g.DrawEllipse(rim,29,143,52,9);
        g.FillPolygon(crystal,new PointF[]{new(47,111),new(63,111),new(57,119),new(57,141),new(67,147),new(43,147),new(53,141),new(53,119)});
        g.DrawLine(rim,53,113,53,143);
        g.DrawLine(rim,57,113,57,143);
        var save = g.Save();
        g.SetClip(glass,CombineMode.Intersect);
        float wave = MathF.Sin(3*t)*6;
        using var wine = new LinearGradientBrush(new PointF(0,75),new PointF(0,114),Color.FromArgb(240,255,234,143),Color.DarkOrange);
        using var liquid = new GraphicsPath();
        liquid.AddBezier(5,79+wave,33,90-wave,68,69+wave,105,79-wave);
        liquid.AddLines(new PointF[]{new(105,117),new(5,117)});
        g.FillPath(wine,liquid);
        for (int i=0;i<56;i++)
        {
            float y=111-(t*(13+i%8)+i*13)%31;
            Ellipse(g,Color.LightYellow,14+i*37%83+MathF.Sin(i+t*3),y,.45f+i%3*.24f,.85f);
        }
        g.FillPath(crystal,glass);
        g.Restore(save);
        g.DrawPath(rim,glass);
        g.DrawEllipse(rim,6,66,98,12);
        for(int i=0;i<6;i++)
        {
            float u=(t*1.3f+i/6f)%1;
            float side=i%2==0?1:-1;
            Ellipse(g, Color.FromArgb((int)(240*(1-u)),255,215,100),55+side*(48+u*24),73-46*u+72*u*u,1.5f,2);
        }
        Sparkle(g,Color.White,17,94,3+2*MathF.Sin(4*t));
    }
}
