using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame
{
    private sealed class Burst(Fx kind, Target target, PointF hit)
    {
        private readonly float phase = Random.Shared.NextSingle()*MathF.Tau;
        private readonly Color tint = kind switch
        {
            Fx.Smoke => Color.FromArgb(179,86,255), Fx.Pixels => Color.Cyan,
            Fx.Hearts => Color.HotPink, Fx.Snow => Color.LightSkyBlue,
            Fx.Boom => Color.OrangeRed, Fx.Puzzle => Color.Turquoise, _ => Color.Gold
        };
        private float age;
        private const float BlendSeconds = 1.2f, FadeSeconds = 2.4f;
        public static float DissolveTime(Target t) => FadeSeconds+(t.Blendable ? BlendSeconds : 0);
        private bool blended;

        private static float Smooth(float p) => p*p*(3-2*p);

        private bool Dissolve(Graphics g, float t)
        {
            float end = DissolveTime(target);
            if (t >= end) return false;
            if (target.Blendable && !blended)
            {
                float amount = Math.Min(1,t/BlendSeconds);
                target.RenderPose?.Invoke(Smooth(amount));
                blended = amount >= 1;
            }
            float fade = Math.Clamp(1-(end-t)/FadeSeconds,0,1);
            using var opacity = new ImageAttributes();
            opacity.SetColorMatrix(new ColorMatrix { Matrix33=1-Smooth(fade) });
            var image = target.Image;
            var state = g.Save();
            g.TranslateTransform(target.Origin.X,target.Origin.Y);
            g.ScaleTransform(1/target.Density,1/target.Density);
            g.DrawImage(image,new Rectangle(0,0,image.Width,image.Height),0,0,image.Width,image.Height,GraphicsUnit.Pixel,opacity);
            g.Restore(state);
            return true;
        }

        private static void Glow(Graphics g, Color color, float r, int alpha)
        {
            using var path = new GraphicsPath();
            path.AddEllipse(-r,-r,r*2,r*2);
            using var brush = new PathGradientBrush(path)
            {
                CenterColor = Color.FromArgb(alpha,color),
                SurroundColors = [Color.FromArgb(0,color)]
            };
            g.FillPath(brush,path);
        }

        public bool Draw(Graphics g, float dt)
        {
            float t = age;
            age += dt;
            if (kind == Fx.Dissolve) return Dissolve(g,t);
            if (t >= 1.45f) return false;
            var state = g.Save();
            g.TranslateTransform(hit.X,hit.Y);
            using var pen = new Pen(tint,2) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            using var brush = new SolidBrush(tint);
            if (t < .45f)
            {
                float p = t/.45f, r = 9+158*p*(2-p);
                Glow(g,tint,120+80*p,(int)(210*(1-p)));
                Glow(g,Color.White,65,(int)(250*(1-p)*(1-p)));
                pen.Color = Color.FromArgb((int)(220*(1-p)),tint);
                pen.Width = 7*(1-p);
                g.DrawEllipse(pen,-r,-r,2*r,2*r);
                pen.Width = 2;
                pen.Color = Color.FromArgb((int)(255*(1-p)),Color.White);
                g.DrawEllipse(pen,-r,-r,2*r,2*r);
            }
            if (kind == Fx.Boom && t < .52f)
            {
                float p = t/.52f;
                var points = new PointF[34];
                for (int j=0;j<points.Length;j++)
                {
                    float angle = phase+j*MathF.Tau/points.Length;
                    float length = (j%2==0 ? 105+j*31%80 : 48+j*13%25)*MathF.Sqrt(p+.04f);
                    points[j] = new PointF(MathF.Cos(angle)*length,MathF.Sin(angle)*length);
                }
                brush.Color = Color.FromArgb((int)(255*(1-p)),Color.OrangeRed);
                g.FillPolygon(brush,points);
                pen.Color = Color.FromArgb((int)(255*(1-p)),Color.Gold);
                pen.Width = 4;
                g.DrawPolygon(pen,points);
            }
            // Streaks shoot out first, then the slower themed particles take over.
            for (int i=0; i<48; i++)
            {
                float a = i*2.39996f+phase;
                float speed = 80+(i*83%220);
                float dx = MathF.Cos(a)*speed, dy = MathF.Sin(a)*speed;
                float p = t/(.8f+(i*37%65)*.01f);
                if (p>=1) continue;
                int alpha = (int)(255*Math.Min(1,3*(1-p)));
                float x = dx*t, y = dy*t+230*t*t;
                if (t<.36f)
                {
                    float d = 2.4f*t+.04f;
                    pen.Color = Color.FromArgb((int)(255*(1-t/.36f)),i%2==0?tint:Color.White);
                    pen.Width = 1+i%3;
                    g.DrawLine(pen,dx*d,dy*d,dx*(d+.14f),dy*(d+.14f));
                }
                var local = g.Save();
                brush.Color = Color.FromArgb(alpha,tint);
                pen.Color = Color.FromArgb(alpha,Color.White);
                pen.Width = 1.6f;
                switch (kind)
                {
                    case Fx.Puzzle:
                        if (i>=36) break;
                        float u = target.Image.Width/6f, v = target.Image.Height/6f;
                        float w = u/target.Density, h = v/target.Density;
                        g.TranslateTransform(target.Origin.X-hit.X+(i%6+.5f)*w+x,
                            target.Origin.Y-hit.Y+(i/6+.5f)*h+y+430*t*t);
                        g.RotateTransform(dx*t);
                        g.ScaleTransform(1-p*p,1-p*p);
                        g.DrawImage(target.Image,new RectangleF(-w/2,-h/2,w,h),
                            new RectangleF(i%6*u,i/6*v,u,v),GraphicsUnit.Pixel);
                        break;
                    case Fx.Smoke:
                        g.TranslateTransform(x*.55f+42*MathF.Sin(a+5*t)*t,dy*t*.45f-155*t);
                        if (i%3!=0) Glow(g,i%2==0?tint:Color.Indigo,25+65*p,alpha/2);
                        else Spark(g,pen,5+4*MathF.Sin(14*t+a));
                        break;
                    case Fx.Gold:
                        if (i%2==0) break;
                        g.TranslateTransform(x,y-155*t);
                        g.RotateTransform(dx*.12f);
                        float radius = 2+11*Math.Abs(MathF.Cos(a+t*13));
                        brush.Color = Color.FromArgb(alpha,Color.DarkGoldenrod);
                        g.FillEllipse(brush,-radius+3,-13,2*radius,27);
                        brush.Color = Color.FromArgb(alpha,Color.Gold);
                        g.FillEllipse(brush,-radius,-14,2*radius,27);
                        g.DrawArc(pen,-radius,-14,2*radius,27,165,134);
                        if (radius>7)
                        {
                            pen.Color = Color.FromArgb(alpha,Color.DarkGoldenrod);
                            g.DrawEllipse(pen,-radius*.68f,-10,1.36f*radius,19);
                            g.DrawLine(pen,0,-5,0,4);
                        }
                        break;
                    case Fx.Pixels:
                        g.TranslateTransform(10*MathF.Round(x/10),10*MathF.Round((dy-60)*t/10));
                        brush.Color = Color.FromArgb(alpha,i%3==0?Color.DeepPink:tint);
                        g.FillRectangle(brush,-5,-5,10,10);
                        brush.Color = Color.FromArgb(alpha/3,brush.Color);
                        g.FillRectangle(brush,-5-Math.Sign(dx)*12,-5,10,10);
                        if (i%5==0) g.DrawLine(pen,-20,0,20,0);
                        break;
                    case Fx.Boom:
                        g.TranslateTransform(x*.72f,y*.65f-100*t);
                        Glow(g,i%3==0?Color.OrangeRed:Color.Orange,12+46*(1-p),alpha/2);
                        brush.Color = Color.FromArgb(alpha,Color.LightYellow);
                        g.FillEllipse(brush,-3,-3,6,6);
                        break;
                    case Fx.Hearts:
                        if (i%2==0) break;
                        g.TranslateTransform(x*.77f,(dy-170)*t);
                        g.RotateTransform(25*MathF.Sin(a+5*t));
                        using (var heart = new GraphicsPath())
                        {
                            heart.AddBezier(0,12,-26,-4,-9,-18,0,-7);
                            heart.AddBezier(0,-7,9,-18,26,-4,0,12);
                            g.FillPath(brush,heart);
                            g.DrawPath(pen,heart);
                        }
                        break;
                    default:
                        g.TranslateTransform(x,y-90*t);
                        g.RotateTransform(a*57+t*94);
                        if (kind==Fx.Snow)
                        {
                            for (int j=0;j<6;j++)
                            {
                                g.DrawLine(pen,0,0,0,12);
                                g.DrawLine(pen,0,7,3,9);
                                g.DrawLine(pen,0,7,-3,9);
                                g.RotateTransform(60);
                            }
                        }
                        else
                        {
                            Glow(g,tint,19,alpha);
                            Spark(g,pen,8+6*MathF.Sin(t*11+a));
                        }
                        break;
                }
                g.Restore(local);
            }
            g.Restore(state);
            return true;
        }

        private static void Spark(Graphics g, Pen pen, float size)
        {
            g.DrawLine(pen,-size,0,size,0);
            g.DrawLine(pen,0,-size,0,size);
        }
    }
}
