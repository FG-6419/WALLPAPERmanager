using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame(int effect) : IDisposable
{
    public static readonly string[] Effects = ["Passend zur Figur", "Comic-Explosion", "Puzzle", "Zufall"];
    private enum Fx { Boom, Puzzle, Smoke, Gold, Pixels, Snow, Hearts, Stars }
    private sealed class Target(Bitmap image)
    {
        public readonly Bitmap Image = image;
        public PointF Origin;
        public float Density;
        public int Motif;
        public float Cooldown;
    }

    private sealed class Burst(Fx kind, Target target, PointF hit)
    {
        public float Age;
        public bool Draw(Graphics g, float dt)
        {
            Age += dt;
            if (Age >= 1) return false;
            float t = Age;
            int alpha = (int)(255*Math.Min(1, (1-t)*2));
            using var brush = new SolidBrush(Color.White);
            for (int i=0; i<36; i++)
            {
                float a = i*2.4f, r = (45+i%7*32)*t;
                float dx = MathF.Cos(a)*r, dy = MathF.Sin(a)*r;
                float x = hit.X+dx, y = hit.Y+dy+170*t*t;
                if (kind == Fx.Puzzle)
                {
                    float w = target.Image.Width/(6f*target.Density), h = target.Image.Height/(6f*target.Density);
                    float u = i%6*w, v = i/6*h;
                    var state = g.Save();
                    g.TranslateTransform(target.Origin.X+u+w/2+dx,target.Origin.Y+v+h/2+dy+900*t*t);
                    g.RotateTransform(55*dx/100);
                    g.ScaleTransform(1-t*t,1-t*t);
                    g.DrawImage(target.Image,new RectangleF(-w/2,-h/2,w,h),new RectangleF(u*target.Density,v*target.Density,w*target.Density,h*target.Density),GraphicsUnit.Pixel);
                    g.Restore(state);
                    continue;
                }
                if (kind == Fx.Smoke)
                {
                    float size = 28+80*t;
                    brush.Color = Color.FromArgb(alpha/4,i%2==0 ? Color.MediumPurple : Color.Indigo);
                    g.FillEllipse(brush,x-size/2,hit.Y+dy*.6f-155*t-size/2,size,size);
                }
                else if (kind == Fx.Gold)
                {
                    float w = 3+16*Math.Abs(MathF.Cos(a+t*16));
                    brush.Color = Color.FromArgb(alpha,Color.DarkOrange);
                    g.FillEllipse(brush,x,y-80*t,w,21);
                    brush.Color = Color.FromArgb(alpha,Color.Gold);
                    g.FillEllipse(brush,x,y-80*t,w*.83f,18);
                }
                else if (kind == Fx.Pixels)
                {
                    brush.Color = Color.FromArgb(alpha,i%2==0 ? Color.Cyan : Color.DeepPink);
                    g.FillRectangle(brush,x,hit.Y+dy,13,13);
                }
                else if (kind == Fx.Boom)
                {
                    brush.Color = Color.FromArgb(alpha,i%2==0 ? Color.OrangeRed : Color.Yellow);
                    g.FillPolygon(brush,new PointF[]{new(x,hit.Y+dy),new(x-dx*.65f-8,hit.Y+dy*.35f),new(x-dx*.65f+8,hit.Y+dy*.35f+10)});
                }
                else
                {
                    brush.Color = Color.FromArgb(alpha,kind==Fx.Hearts ? Color.HotPink : kind==Fx.Snow ? Color.White : Color.Gold);
                    g.DrawString(kind==Fx.Hearts ? "♥" : kind==Fx.Snow ? "❄" : "★",SystemFonts.DefaultFont,brush,x,y);
                }
            }
            return true;
        }
    }

    private readonly Dictionary<object,Target> targets = new();
    private readonly List<Target> visible = new();
    private readonly List<Burst> bursts = new();
    private readonly Font font = new("Segoe UI", 26, FontStyle.Bold, GraphicsUnit.Pixel);
    private float delta;
    private int hits, shots;
    public float PixelScale = 1;
    public int Volume;
    public bool Muted;

    public void BeginFrame(float dt)
    {
        delta = dt;
        visible.Clear();
        foreach (var target in targets.Values) target.Cooldown -= dt;
    }

    public void DrawTarget(object key, int motif, Graphics output, float x, float y, SizeF units, float scale,
        float facing, float angle, Action<Graphics> draw)
    {
        // Keep the actual pose for alpha testing and for the falling puzzle pieces.
        if (!targets.TryGetValue(key,out var target) || target.Density != PixelScale)
        {
            target?.Image.Dispose();
            int side = (int)Math.Ceiling(PixelScale*scale*Math.Sqrt(units.Width*units.Width+units.Height*units.Height))+4;
            target = new Target(new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppPArgb));
            target.Density = PixelScale;
            targets[key] = target;
        }
        if (target.Cooldown > 0) return;
        var image = target.Image;
        float center = image.Width/(2*PixelScale);
        target.Origin = new PointF(x+units.Width*scale/2-center,y+units.Height*scale/2-center);
        target.Motif = motif;
        using (var g = Graphics.FromImage(image))
        {
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(PixelScale,PixelScale);
            g.TranslateTransform(center,center);
            g.ScaleTransform(scale*MathF.CopySign(Math.Max(.12f,Math.Abs(facing)),facing),scale);
            g.RotateTransform(angle);
            g.TranslateTransform(-units.Width/2,-units.Height/2);
            draw(g);
        }
        output.DrawImage(image,target.Origin.X,target.Origin.Y,image.Width/PixelScale,image.Height/PixelScale);
        visible.Add(target);
    }

    public void Shoot(float x,float y)
    {
        shots++;
        Fx? sound = null;
        for (int i=visible.Count-1;i>=0;i--)
        {
            var target = visible[i];
            int u = (int)MathF.Floor((x-target.Origin.X)*target.Density), v = (int)MathF.Floor((y-target.Origin.Y)*target.Density);
            if (u<0 || v<0 || u>=target.Image.Width || v>=target.Image.Height || target.Image.GetPixel(u,v).A<80) continue;
            var kind = effect switch
            {
                1 => Fx.Boom, 2 => Fx.Puzzle, 3 => (Fx)Random.Shared.Next(Enum.GetValues<Fx>().Length),
                _ => target.Motif switch
                {
                    Wardrobe.Witch or Wardrobe.Broom => Fx.Smoke,
                    Wardrobe.Pirate => Fx.Gold,
                    Wardrobe.Cyber => Fx.Pixels,
                    Wardrobe.Bunny or Wardrobe.Nurse => Fx.Hearts,
                    Wardrobe.Police => Fx.Boom,
                    <= Wardrobe.DriverIndex => Fx.Snow,
                    _ => Fx.Stars
                }
            };
            bursts.Add(new Burst(kind,target,new PointF(x,y)));
            target.Cooldown = 2;
            visible.RemoveAt(i);
            sound = kind;
            hits++;
            break;
        }
        if (!Muted && Volume > 0) PlayShot(sound, Volume);
    }

    public void Paint(Graphics g)
    {
        for (int i=bursts.Count-1;i>=0;i--)
            if (!bursts[i].Draw(g,delta)) bursts.RemoveAt(i);
        using var panel = new SolidBrush(Color.FromArgb(190,8,18,38));
        g.FillRectangle(panel,24,24,760,56);
        g.DrawString($"Treffer  {hits} / {shots}     ·     M  Ton {(Muted || Volume == 0 ? "aus" : "an")}     ·     Esc zum Beenden",font,Brushes.White,40,34);
    }

    public void Dispose()
    {
        font.Dispose();
        foreach (var t in targets.Values) t.Image.Dispose();
        targets.Clear();
    }
}
