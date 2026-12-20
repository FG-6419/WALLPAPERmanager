using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    // Eigenständige Cel-Shading-Figur in denselben lokalen Koordinaten wie der Läufer.
    private static void DrawComic(Graphics g, Pose p)
    {
        var c = p.Outfit!;
        int id = p.Style + 2;
        Color Rgb(int rgb) => Color.FromArgb(rgb | unchecked((int)0xff000000));
        var skin = Rgb(c.Skin switch { 1 => 0xffdfce, 2 => 0xd89570, 3 => 0xa9644b,
            4 => 0x704237, 5 => 0x90503c, _ => c.BlueNurse ? 0xc3795a : 0xf6b995 });
        var hair = Rgb((c.HairTone == 0 ? Textures.OutfitTone(id,c) : c.HairTone) switch
        {
            2 => 0x653539, 3 => 0xffcf70, 4 => 0xbe4825, 5 => 0xe2deef,
            6 => c.HairColor, 7 => 0x22babc, 8 => 0xf69ebb, _ => 0x2d2338
        });
        var ink = Rgb(0x392136);
        var shade = Color.FromArgb(skin.R*4/5,skin.G*3/4,skin.B*4/5);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Ellipse(g, Color.FromArgb(52,0,0,0),55,114,19,3);
        float bounce = -1.6f * MathF.Abs(MathF.Cos(p.Phase)) * p.Walk;
        g.TranslateTransform(55, bounce - p.Extension - p.Hop);
        void Oval(Color color,float x,float y,float w,float h) => Ellipse(g,color,x,y,w,h);
        void Stroke(Color color,float width,params PointF[] points)
        {
            using var pen = new Pen(color,width) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round };
            g.DrawLines(pen, points);
        }
        void Shape(Color fill, params PointF[] points)
        {
            using var brush = new SolidBrush(fill);
            using var edge = new Pen(ink,.52f);
            g.FillClosedCurve(brush,points);
            g.DrawClosedCurve(edge,points);
        }
        static float Scale(int value) => Math.Clamp(.5f + value*.005f,.72f,1.42f);
        float hips = 11 * Scale(c.Hips), waist = 7 * Scale(c.Waist), shoulder = 10 * Scale(c.Shoulders);
        float swing = MathF.Cos(p.Phase)*p.Walk;
        void Leg(int side)
        {
            float x = side*hips*.5f + Math.Clamp(c.LegOffset,-10,10)*.3f;
            float lift = Math.Max(0,side*MathF.Sin(p.Phase))*p.Walk;
            float foot = x + side*swing*10, bottom = 111 + p.Extension - bounce - lift*5;
            float knee = (x+foot)*.5f + lift*5, y = (bottom+67)*.5f;
            float r = Scale(c.Thickness);
            var fill = side > 0 ? shade : skin;
            Shape(fill, new(x-5*r,65),new(x+5*r,65),new(knee+3*r,y),new(foot+1.6f,bottom-2),
                new(foot+6,bottom+1.5f),new(foot+4,bottom+3),new(foot-2,bottom+2),
                new(foot-2,bottom-3),new((foot+knee)/2-3.6f*r,y+7),new(knee-3*r,y),new(x-5*r,75));
        }
        void Arm(int side)
        {
            var fill = side > 0 ? shade : skin;
            float x = side*shoulder, dx = -side*swing*8;
            PointF a = new(x,33), b = new(x*1.38f+dx*.5f,47), d = new(x*1.45f+dx+3,60-Math.Abs(dx)*.3f);
            Stroke(ink,5.6f*Scale(c.Arms)+1,a,b,d);
            Stroke(fill,5.6f*Scale(c.Arms),a,b,d);
            Oval(ink,d.X,d.Y+1,3.1f,4.4f);
            Oval(fill,d.X,d.Y+1,2.7f,4);
            Oval(fill,d.X,d.Y-1,2.5f,2);
        }
        float volume = c.HairStyle == 2 ? 15 : c.HairStyle == 1 ? 10 : 12;
        bool bun = id == Wardrobe.Bunny || id == Wardrobe.Nurse && c.Clinic;
        float length = c.HairStyle == 1 || bun ? 26 : id == Wardrobe.Witch ? 53 : 42;
        if (bun) Oval(hair,-6,9,7,7);
        Shape(hair,new(-volume,16),new(-6,6),new(6,6),new(11,15),new(11,length),
            new(-5,length-3),new(-volume-3,length),new(-volume,21));
        Arm(1);
        Leg(1);
        Leg(-1);
        Shape(skin,new(-4,23),new(4,23),new(5,28),new(shoulder,32),new(waist,51),
            new(hips,64),new(hips*.65f,69),new(0,71),new(-hips*.75f,69),new(-hips,64),
            new(-waist,51),new(-shoulder,32),new(-4,28));
        // Die Hüfte überlappt die beweglichen Oberschenkel ohne umlaufende Saumlinie.
        Oval(skin,0,66,hips*.86f,5.6f);
        Oval(shade,2,56,.65f,.95f);
        float chest = 5.9f*Scale(c.ChestVolume), level = 40-(c.ChestHeight-100)*.036f;
        foreach(float x in new[]{7f,-1.7f})
        {
            float h = 6*Scale(c.Chest);
            Oval(shade,x,level+.7f,chest+.2f,h);
            Oval(skin,x,level,chest,h);
            Oval(shade,x+2,level+1,1,.85f);
        }
        Arm(-1);
        Shape(skin,new(-8,14),new(1,8),new(10,14),new(9,22),new(5,26),new(0,25),new(-6,21));
        Oval(skin,-6,19,1.9f,2.5f);
        Shape(hair,new(-10,16),new(-6,7),new(3,5),new(10,9),new(11,15),new(6,11),new(-6,17),new(-8,24));
        Stroke(Color.FromArgb(95,Color.White),1,new(-8,12),new(-5,9),new(0,7.5f));
        var iris = Rgb(c.Eyes switch { 1 => 0x4288d0, 2 => 0x258664, 4 => 0x768094, _ => 0x733937 });
        foreach(float x in new[]{1f,8f})
        {
            Oval(Color.White,x,17.8f,2,1.6f);
            Oval(iris,x+.5f,17.8f,1.3f,1.6f);
            Oval(ink,x+.6f,17.8f,.75f,1.3f);
            Oval(Color.White,x+.9f,17.3f,.4f,.4f);
            Stroke(ink,.62f,new(x-2.2f,17),new(x,16.3f),new(x+1.7f,17));
            Stroke(ink,.52f,new(x-1.6f,15),new(x,14.6f),new(x+1.2f,15));
        }
        Stroke(shade,.5f,new(5,19),new(6,20.5f),new(5,21));
        Stroke(Rgb(0xb72c50),.9f,new(3,22.4f),new(5,23),new(6.7f,22.6f));
        g.Restore(state);
    }
}
