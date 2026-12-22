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
        if (id == Wardrobe.Cyber)
        {
            g.TranslateTransform(85, 40 + 3*MathF.Sin(t*2));
            for (int j=0;j<7;j++)
            {
                float u = (t*1.6f+j/7f)%1;
                using var trail = new Pen(Color.FromArgb((int)(210*(1-u)),0,220,255), 1.4f);
                g.DrawLine(trail,-8-62*u,118+j,-24-62*u,118+j);
            }
            for (int j=1;j<=6;j++)
                Ellipse(g,Color.FromArgb(22,0,190,255),54,121,63+j,3+j*1.6f);
            using var metal = new LinearGradientBrush(new Point(0,110),new Point(0,124),Color.SlateGray,Color.Black);
            using var deck = new GraphicsPath();
            deck.AddBezier(-13,110,15,118,92,118,121,110);
            deck.AddBezier(121,110,113,127,7,130,-13,110);
            g.FillPath(metal,deck);
            using var rim = new Pen(Color.Cyan,1.3f);
            g.DrawBezier(rim,-11,113,20,126,97,125,119,113);
            foreach (int x in new[]{17,88})
            {
                Ellipse(g,Color.FromArgb(18,21,49),x,121,12,4);
                Ellipse(g,Color.DeepSkyBlue,x,123,10,2);
                Ellipse(g,Color.White,x,123,7,1);
            }
            DrawWoman(g,pose);
        }
        else if (id == Wardrobe.Police)
        {
            g.TranslateTransform(99, 28);
            DrawRider(g, pose, id);
        }
        else if (id is 2 or Wardrobe.Nurse or Wardrobe.Bunny or Wardrobe.Stewardess)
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
            pose.Outfit = pose.Outfit! with { Heel = 100, HeelType = 0 };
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
            p.Walk = 0;
            p.Phase = t*1.7f;
            DrawLegs(g,p,1,73, ground: 114 + p.Extension, swinging: true);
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

    private static void Rocket(Graphics g,float t)
    {
        g.DrawImage(RocketPack.Value, new RectangleF(5,24,34,68));
        for(int i=0;i<4;i++)
        {
            float len = (48-i*9)*(1+.12f*MathF.Sin(18*t+i));
            using var fire = new LinearGradientBrush(new PointF(0,89),new PointF(0,90+len),
                i<2 ? Color.OrangeRed : Color.LightYellow, Color.Transparent);
            g.FillPolygon(fire,new PointF[]{new(12+i*2,90),new(25-i*2,90),new(18,90+len)});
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
