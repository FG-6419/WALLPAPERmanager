using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap> Cruiser = new(() => LoadSheet("SceneCruiser.png"));

    private static readonly Lazy<Bitmap> RoadSprite = new(() => Textures.Downsample(Cruiser.Value, 750, 250));

    private static void PatrolCar(Graphics g, float angle, float time)
    {
        var original = g.Save();
        g.TranslateTransform(6, 0);
        using var transform = g.Transform;
        var car = Math.Abs(transform.Elements[0]) <= 3.5f ? RoadSprite.Value : Cruiser.Value;
        var bounds = new RectangleF(-90, 68, 250, 83.33f);
        Ellipse(g, Color.FromArgb(65,0,0,0), 35, 151, 113, 3.2f);
        g.DrawImage(car, bounds);

        // Raddrehung aus dem zurückgelegten Weg, unabhängig von Skalierung und Bildrate.
        void Wheel(float x)
        {
            var state = g.Save();
            using var circle = new GraphicsPath();
            circle.AddEllipse(x - 15.8f, 132.4f - 15.8f, 31.6f, 31.6f);
            g.SetClip(circle, CombineMode.Intersect);
            g.TranslateTransform(x, 132.4f);
            g.RotateTransform(angle * 180 / MathF.PI);
            g.TranslateTransform(-x, -132.4f);
            g.DrawImage(car, bounds);
            g.Restore(state);
        }
        Wheel(-39.8f);
        Wheel(111.9f);

        // Weicher Wechsel statt harter Lichtblitze.
        float blue = .5f + .5f * MathF.Sin(time * 6);
        Beacon(8, Color.DodgerBlue, blue);
        Beacon(28, Color.Crimson, 1-blue);
        g.Restore(original);

        void Beacon(float x, Color tint, float strength)
        {
            for (int i = 1; i <= 7; i++)
                Ellipse(g, Color.FromArgb((int)(76*strength/i), tint), x, 71, 8+i*1.6f, 2+i);
            Ellipse(g, Color.FromArgb((int)(225*strength), Color.White), x, 71, 4, .9f);
        }
    }
}
