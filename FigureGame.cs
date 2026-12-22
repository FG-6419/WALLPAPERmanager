using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame(int effect) : IDisposable
{
    public static readonly string[] Effects = ["Passend zur Figur", "Comic-Explosion", "Puzzle", "Zufall", "Auflösen"];
    private enum Fx { Boom, Puzzle, Smoke, Gold, Pixels, Snow, Hearts, Stars, Dissolve }
    private sealed class Target(Bitmap image)
    {
        public readonly Bitmap Image = image;
        public PointF Origin;
        public float Density;
        public int Motif;
        public float Cooldown;
        public Action<float>? RenderPose;
        public bool Blendable;
    }

    private readonly Dictionary<object,Target> targets = new();
    private readonly List<Target> visible = new();
    private readonly List<Burst> bursts = new();
    private readonly Font font = new("Segoe UI", 26, FontStyle.Bold, GraphicsUnit.Pixel);
    private float delta;
    private int hits, shots;
    public float PixelScale = 1;
    public int Volume;
    private readonly GameAudio audio = new();
    public bool Muted { get => audio.Muted; set => audio.Muted = value; }

    public void BeginFrame(float dt)
    {
        delta = dt;
        visible.Clear();
        foreach (var target in targets.Values) target.Cooldown -= dt;
    }

    public void DrawTarget(object key, int motif, bool blendable, Graphics output, float x, float y, SizeF units, float scale,
        float facing, float angle, Action<Graphics,float> draw)
    {
        // Keep the actual pose for alpha testing and for the falling puzzle pieces.
        if (targets.TryGetValue(key,out var target) && target.Cooldown > 0) return;
        if (target == null || target.Density != PixelScale)
        {
            target?.Image.Dispose();
            int side = (int)Math.Ceiling(PixelScale*scale*Math.Sqrt(units.Width*units.Width+units.Height*units.Height))+4;
            target = new Target(new Bitmap(side,side,System.Drawing.Imaging.PixelFormat.Format32bppPArgb));
            target.Density = PixelScale;
            targets[key] = target;
        }
        var image = target.Image;
        float center = image.Width/(2*PixelScale);
        target.Origin = new PointF(x+units.Width*scale/2-center,y+units.Height*scale/2-center);
        target.Motif = motif;
        void Render(float amount)
        {
            using var g = Graphics.FromImage(image);
            g.Clear(Color.Transparent);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(PixelScale,PixelScale);
            g.TranslateTransform(center,center);
            g.ScaleTransform(scale*MathF.CopySign(Math.Max(.12f,Math.Abs(facing)),facing),scale);
            g.RotateTransform(angle);
            g.TranslateTransform(-units.Width/2,-units.Height/2);
            draw(g,amount);
        }
        Render(0);
        target.RenderPose = Render;
        target.Blendable = blendable;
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
                1 => Fx.Boom, 2 => Fx.Puzzle, 4 => Fx.Dissolve, 3 => (Fx)Random.Shared.Next(Enum.GetValues<Fx>().Length),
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
            target.Cooldown = kind == Fx.Dissolve ? Burst.DissolveTime(target)+.5f : 2;
            visible.RemoveAt(i);
            sound = kind;
            hits++;
            break;
        }
        if (!Muted && Volume > 0) audio.Play(sound, Volume, x/960f-1);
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
        audio.Dispose();
        font.Dispose();
        foreach (var t in targets.Values) t.Image.Dispose();
        targets.Clear();
    }
}
