using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

public enum Gait { Normal, Stroll, March, Skip }
public enum WalkZone { Desktop, Bottom, Middle, Top, Left, Right, Ground }
public enum Gesture { Random, Still, Wave, Spin, Hop, Dance, Kiss }

public sealed record FigureMotion(int Stride = 100, Gait Gait = Gait.Normal, WalkZone Zone = WalkZone.Desktop,
    int RestSeconds = -1, Gesture Action = Gesture.Random, bool Greet = true)
{
    internal static readonly FigureMotion Default = new();
    internal float Reach => Math.Clamp(Stride, 50, 160) / 100f;
    internal float Pace => Gait switch { Gait.Stroll => .72f, Gait.March => 1.16f, Gait.Skip => 1.28f, _ => 1 };

    // Der Bereich beschreibt mögliche Fußpunkte, einschließlich Platz für Kopf und Schuhe.
    internal RectangleF Limits(Rectangle area, float scale)
    {
        float inset = Math.Min(area.Width / 2f, SantaArt.WalkerSize.Width * scale / 2);
        float bottom = area.Bottom - 8 * scale;
        float top = Math.Min(bottom, area.Top + SantaArt.WalkerSize.Height * scale + 10);
        float h = (bottom - top) / 3;
        float left = area.Left + inset, right = area.Right - inset;
        switch (Zone)
        {
            case WalkZone.Bottom: top = bottom - h; break;
            case WalkZone.Middle: top += h; bottom -= h; break;
            case WalkZone.Top: bottom = top + h; break;
            case WalkZone.Left: right = Math.Max(left, area.Left + area.Width / 2f - inset); break;
            case WalkZone.Right: left = Math.Min(right, area.Left + area.Width / 2f + inset); break;
            case WalkZone.Ground: top = bottom; break;
        }
        return RectangleF.FromLTRB(left, top, right, bottom);
    }

    internal void Draw(Graphics g, SantaArt.Pose pose, bool woman, Gesture action, float progress)
    {
        var state = g.Save();
        float envelope = MathF.Sin(Math.Clamp(progress,0,1)*MathF.PI);
        float beat = progress * MathF.Tau * 2;
        pose.StepScale = Reach;
        pose.LiftScale = Gait switch { Gait.March => 1.7f, Gait.Stroll => .55f, Gait.Skip => 1.35f, _ => 1 };
        if (Gait == Gait.Skip) pose.Hop = 4 * MathF.Abs(MathF.Cos(pose.Phase)) * pose.Walk;
        float tilt = 0, shift = 0;
        switch (action)
        {
            case Gesture.Wave:
                pose.Wave = envelope;
                tilt = -4 * envelope * MathF.Sin(beat*1.5f);
                break;
            case Gesture.Dance:
                pose.Phase = beat;
                pose.Walk = envelope * .85f;
                shift = MathF.Sin(beat) * 6 * envelope;
                tilt = shift;
                pose.Hop = MathF.Abs(MathF.Sin(beat)) * 4 * envelope;
                pose.Flare = envelope;
                break;
            case Gesture.Kiss: tilt = 6 * envelope; break;
            case Gesture.Hop: pose.Hop = MathF.Abs(MathF.Sin(beat*.5f)) * 9; break;
            case Gesture.Spin:
                float x = MathF.Cos(beat);
                g.TranslateTransform(55,0);
                g.ScaleTransform(MathF.CopySign(Math.Max(.08f,Math.Abs(x)),x),1);
                g.TranslateTransform(-55,0);
                pose.Flare = envelope;
                pose.Mirror ^= x < 0;
                break;
        }
        g.TranslateTransform(55+shift,114);
        g.RotateTransform(tilt);
        g.TranslateTransform(-55,-114);
        if (!woman) g.TranslateTransform(0,-pose.Hop);
        if (woman) SantaArt.DrawWoman(g,pose); else SantaArt.DrawWalker(g,pose);
        g.Restore(state);

        if (action == Gesture.Kiss)
        {
            using var heart = new GraphicsPath();
            heart.AddBezier(0,5,-12,-3,-4,-9,0,-4);
            heart.AddBezier(0,-4,4,-9,12,-3,0,5);
            for (int i=0;i<3;i++)
            {
                float u = Math.Clamp((progress-.14f*i)/.72f,0,1);
                if (u <= 0 || u >= 1) continue;
                var s = g.Save();
                g.TranslateTransform(65+35*u, (woman?23:34)-pose.Extension-24*u+3*MathF.Sin(6*u+i));
                float size = .42f+.55f*u;
                g.ScaleTransform(size,size);
                using var brush = new SolidBrush(Color.FromArgb((int)(250*MathF.Sin(u*MathF.PI)),255,42,94));
                g.FillPath(brush,heart);
                g.Restore(s);
            }
        }
        if (action == Gesture.Wave && envelope > .01f)
        {
            var s = g.Save();
            g.TranslateTransform(88, 31-pose.Extension);
            g.RotateTransform(24*MathF.Sin(beat*1.5f));
            g.ScaleTransform(envelope,envelope);
            using var pen = new Pen(Color.White,1.3f) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            // Ein winkender Handschuh bleibt auch bei belegten Händen sichtbar.
            using var glove = new Pen(Color.Gold,2.4f) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            g.FillEllipse(Brushes.Gold,-4,-1,8,9);
            for (int finger=0; finger<4; finger++)
            {
                float x = (finger-1.5f)*2;
                g.DrawLine(glove,x,2,x*1.35f,-6+MathF.Abs(x));
            }
            g.DrawLine(glove,-2,5,-6,0);
            g.DrawArc(pen,-9,-14,18,16,215,110);
            g.DrawArc(pen,-12,-18,24,21,215,110);
            g.Restore(s);
        }
    }
}
