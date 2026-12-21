using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Airliner = new(() => LoadSheet("SceneJet.png"));
    private static readonly Lazy<Bitmap> Syringe = new(() => LoadSheet("SceneInjector.png"));
    private static readonly Lazy<Bitmap> Coupe = new(() => LoadSheet("SceneCoupe.png"));
    private static readonly Lazy<Bitmap> RocketPack = new(() => LoadSheet("SceneRocket.png"));

    private static readonly Lazy<Bitmap> Candy = new(() => LoadSheet("SceneCandy.png"));

    private static void CandyCane(Graphics g, float time)
    {
        for (int i = 0; i < 32; i++)
        {
            float age = (time * .87f + i / 32f) % 1;
            float x = 4 - 73 * age;
            float y = 81 + MathF.Sin(i * 2.4f + 4 * age) * (4 + 17 * age);
            Color tint = i % 3 == 0 ? Color.Gold : i % 2 == 0 ? Color.White : Color.LightCyan;
            Sparkle(g, Color.FromArgb((int)(245 * (1-age)), tint), x, y, (1-age) * (2+i%4));
        }
        g.DrawImage(Candy.Value, new RectangleF(-13,31,178,59));
        Sparkle(g, Color.White, 138, 36, 1.8f + 1.5f * MathF.Sin(time * 4));
    }

    private static void Jet(Graphics g, float t)
    {
        // Kondensstreifen am Triebwerk weich auslaufen lassen.
        for (int i = 0; i < 30; i++)
        {
            float u = (t * .9f + i / 30f) % 1;
            float y = 103 + u * (1.5f * MathF.Sin(t * 2 - u * 4) + MathF.Sin(i * 7));
            Ellipse(g, Color.FromArgb((int)(24 * (1-u)), 220, 232, 247), 47 - 113*u, y, 7+u*3, 1+u*4);
        }
        g.DrawImage(Airliner.Value, new RectangleF(-59,43,222,69));
        Sparkle(g,Color.Red,-41,103,1.8f+1.6f*MathF.Sin(t*7));
        Sparkle(g,Color.White,-50,47,1+3*MathF.Max(0,MathF.Cos(t*7)));
    }

    private static void Injector(Graphics g, float t)
    {
        g.DrawImage(Syringe.Value, new RectangleF(-46,54,211,69));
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
        Sparkle(g,Color.White,164,89,2+MathF.Sin(5*t));
    }

    private static void Champagne(Graphics g, float t)
    {
        g.DrawImage(Coupe.Value, new RectangleF(6,54,98,98));
        for (int i=0;i<38;i++)
        {
            float u = (t*(.55f+i%5*.08f)+i*.37f)%1;
            float x = 55 + (i*37%61-30)*(.58f+.42f*u) + MathF.Sin(i+t*3)*.6f;
            float y = 96 - 29*u;
            float radius = .22f + .38f*u;
            Ellipse(g,Color.FromArgb((int)(210*MathF.Sin(u*MathF.PI)),Color.LightYellow),x,y,radius,radius);
        }
        for(int i=0;i<6;i++)
        {
            float u=(t*1.3f+i/6f)%1;
            float side=i%2==0?1:-1;
            Ellipse(g, Color.FromArgb((int)(240*(1-u)),255,215,100),55+side*(42+u*18),66-34*u+62*u*u,.8f,1.2f);
        }
        Sparkle(g,Color.White,17,83,2+1.5f*MathF.Sin(4*t));
    }
}
