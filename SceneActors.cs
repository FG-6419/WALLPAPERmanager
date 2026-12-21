using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    public static readonly SizeF SpecialSize = new(268, 186);

    public static void DrawSpecial(Graphics g, Pose pose, int id)
    {
        var state = g.Save();
        g.SetClip(new RectangleF(PointF.Empty, SpecialSize), CombineMode.Intersect);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        float t = pose.Time;
        pose.Style = id - 2;
        pose.Wave = 0;
        pose.Walk = 0;
        if (id is Wardrobe.Nurse or Wardrobe.Bunny or Wardrobe.Stewardess)
        {
            g.TranslateTransform(84, 15);
            DrawRider(g, pose, id);
        }
        else if (id == Wardrobe.Waitress)
        {
            float turn = Math.Clamp((t % 8 - 6.8f) / 1.2f, 0, 1);
            float facing = MathF.Cos(turn * MathF.Tau);
            g.TranslateTransform(134, 61);
            g.ScaleTransform(MathF.CopySign(Math.Max(.12f, Math.Abs(facing)), facing),1);
            g.TranslateTransform(-55,0);
            var p = Dress(pose);
            p.TrayTilt = 4 * MathF.Sin(t * 3);
            float bob = MathF.Sin(t * 3) - p.Extension;
            Ellipse(g,Color.FromArgb(56,0,0,0),55,119,30,3);
            DrawLegs(g,p,1,72+bob,true);
            DrawBody(g,p,id,80,bob);
        }
        else if (id == Wardrobe.Cat)
        {
            g.TranslateTransform(149, -2);
            g.RotateTransform(23 * MathF.Sin(1.7f*t));
            g.TranslateTransform(-85, 24);
            var p = Dress(pose);
            float reach = (p.Outfit!.Arms - 100)*.045f;
            using var cable = new Pen(Color.FromArgb(26,26,38),2.6f);
            using var gleam = new Pen(Color.Silver,.6f);
            g.DrawLine(cable,85,-28,85+reach,78);
            g.DrawLine(gleam,84,-28,84+reach,78);
            g.DrawBezier(cable,85+reach,77,85,91,99,89,101,103);
            p.Walk = .68f;
            p.Phase = t*1.7f;
            DrawLegs(g,p,1,73, ground: 114 + p.Extension);
            p.Walk = 0;
            DrawBody(g,p,id,80,0);
        }
        else
        {
            g.TranslateTransform(130,87);
            g.RotateTransform(16);
            g.TranslateTransform(-55,-62);
            Rocket(g,t);
            pose.Walk = .75f;
            pose.Phase = t * 2.4f;
            DrawLegs(g,pose,0,85, ground: 114 + pose.Extension);
            DrawBody(g,pose,0,94,0);
        }
        g.Restore(state);
    }

    private static void Skate(Graphics g,float ankle,float t)
    {
        using var rail = new Pen(Color.Silver,1.8f);
        g.DrawLine(rail,ankle-2,114,ankle+8,114);
        for(int i=0;i<2;i++)
        {
            float x=ankle-1+i*8;
            Ellipse(g,Color.MidnightBlue,x,116.5f,2.7f,2.7f);
            Ellipse(g,Color.DeepPink,x,116.5f,2.1f,2.1f);
            Ellipse(g,Color.White,x+MathF.Cos(12*t),116.5f+MathF.Sin(12*t),.75f,.75f);
        }
    }

    private static void Rocket(Graphics g,float t)
    {
        using var tank = new LinearGradientBrush(new PointF(10,0),new PointF(33,0),Color.Black,Color.White)
        {
            InterpolationColors = new ColorBlend {Positions=[0,.24f,.4f,.7f,1],
                Colors=[Color.DarkRed,Color.OrangeRed,Color.MistyRose,Color.Firebrick,Color.Maroon]}
        };
        g.FillEllipse(tank,10,37,23,23);
        g.FillRectangle(tank,10,48,23,38);
        using var steel = Chrome(80,10,Color.SlateGray);
        g.FillRectangle(steel,10,50,23,5);
        g.FillRectangle(steel,10,80,23,10);
        for(int i=0;i<4;i++)
        {
            float len = (48-i*9)*(1+.12f*MathF.Sin(18*t+i));
            using var fire = new LinearGradientBrush(new PointF(0,89),new PointF(0,90+len),
                i<2 ? Color.OrangeRed : Color.LightYellow, Color.Transparent);
            g.FillPolygon(fire,new PointF[]{new(10+i*2,90),new(33-i*2,90),new(18,90+len)});
        }
        for(int i=0;i<25;i++)
        {
            float u=(t*1.7f+i/25f)%1;
            Ellipse(g,Color.FromArgb((int)(255*(1-u)),255,207,67),21+u*18*MathF.Sin(i*9),91+u*59,1,1.7f);
            if(i%3==0) Ellipse(g,Color.FromArgb((int)(86*(1-u)),205,208,210),18-25*u,112+u*40,5+u*9,6+u*8);
        }
        for(int i=0;i<3;i++)
        {
            float u=(t*.46f+i/3f)%1;
            var state=g.Save();
            g.TranslateTransform(9-46*u,60+84*u*u);
            g.RotateTransform(320*u);
            float width = 17 * (1-u*u*u);
            g.DrawImage(Props.Value, new RectangleF(-width/2,-width/2,width,width),
                new RectangleF(1040,0,504,724),GraphicsUnit.Pixel);
            g.Restore(state);
        }
    }
}
