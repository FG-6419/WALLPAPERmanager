using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        // Lokale Koordinaten ab dem Knöchel. Die Laufanimation verformt
        // Sandale, Riemchen und Fuß gemeinsam mit dem unteren Beinsegment.
        private static void DrawSandal(Bitmap leg, int style, Costume c)
        {
            int left = 0, right = leg.Width-1;
            while (left < right && leg.GetPixel(left, 549).A < 128) left++;
            while (right > left && leg.GetPixel(right, 549).A < 128) right--;
            if (right <= left) return;
            int center = (left+right)/2;
            var tone = leg.GetPixel(center, 515);
            using var g = Graphics.FromImage(leg);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.FillRectangle(Brushes.Transparent,0,550,leg.Width,174);
            g.CompositingMode = CompositingMode.SourceOver;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(center,550);
            int half = (right-left)/2;
            int platform = style == 4 ? 29 : 0;
            int toe = 150-platform;
            int tip = style == 3 ? 5 : style == 4 ? 23 : 17;
            Color Leather(float light)
            {
                float r=light, green=light, b=light;
                ShoeColor(c,ref r,ref green,ref b);
                return Color.FromArgb(Byte(r),Byte(green),Byte(b));
            }
            Color Shade(float factor) => Color.FromArgb(Byte(tone.R*factor),Byte(tone.G*factor),Byte(tone.B*factor));
            using var metal = new LinearGradientBrush(new Point(-53,0),new Point(150,0),Leather(12),Leather(68))
            {
                InterpolationColors = new ColorBlend
                {
                    Positions = new[]{0f,.12f,.29f,.42f,.61f,.77f,.89f,1f},
                    Colors = new[]{Leather(8),Leather(170),Leather(38),Leather(100),Leather(12),Leather(184),Leather(66),Leather(20)}
                }
            };
            using var edge = new Pen(Leather(6),2);
            using var sole = new GraphicsPath();
            sole.AddBezier(-56,42, 16,52, 18,toe-12, 72,toe);
            sole.AddBezier(72,toe,110,toe+4,139,toe-4,151,toe-6);
            sole.AddLine(151,toe-6,151,154);
            sole.AddBezier(151,154,139,166,77,166,62,162);
            sole.AddBezier(62,162,20,149,20,74,-34,73);
            sole.AddLine(-34,73,-56,42);
            g.FillPath(metal,sole);
            g.DrawPath(edge,sole);
            Point[] heel = {new(-56,48),new(-8,66),new(-36+tip,161),new(-36-tip,161)};
            g.FillPolygon(metal,heel);
            g.DrawPolygon(edge,heel);
            g.FillRectangle(Brushes.Black,-36-tip,158,tip*2,6);

            using var skin = new LinearGradientBrush(new Point(-47,30),new Point(133,0),Shade(.67f),Shade(1.05f))
            {
                InterpolationColors = new ColorBlend
                {
                    Positions = new[]{0f,.3f,.62f,.9f,1f},
                    Colors = new[]{Shade(.62f),Shade(1.03f),Shade(.8f),Shade(1.1f),Shade(.79f)}
                }
            };
            using var foot = new GraphicsPath();
            foot.AddBezier(-half,-2,-half,13,-63,37,-49,55);
            foot.AddBezier(-49,55,17,56,25,toe-2,70,toe);
            foot.AddBezier(70,toe,108,toe+3,145,toe-2,146,toe-12);
            foot.AddBezier(146,toe-12,145,toe-24,121,toe-21,101,toe-32);
            foot.AddBezier(101,toe-32,73,toe-51,half,18,half,-2);
            foot.CloseFigure();
            g.FillPath(skin,foot);
            using var nail = new SolidBrush(c.Stockings is 2 or 3 ? Color.Firebrick : Shade(.68f));
            g.FillEllipse(nail,130,toe-19,13,7);

            using var strap = new Pen(metal,11) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            using var sheen = new Pen(Color.FromArgb(145,Color.White),2);
            g.DrawBezier(strap,-half,-4,-20,2,20,2,half,-6);
            g.DrawBezier(sheen,-half,-8,-20,-2,20,-2,half,-10);
            g.DrawBezier(strap,-48,54,-58,9,24,31,half,0);
            g.DrawBezier(sheen,-48,50,-55,9,24,27,half,0);
            g.DrawLine(strap,-half,0,-51,50);
            using var band = new GraphicsPath();
            band.AddBezier(47,toe-5,52,toe-35,65,toe-43,87,toe-49);
            band.AddBezier(87,toe-49,98,toe-38,110,toe-28,122,toe-25);
            band.AddBezier(122,toe-25,100,toe-22,97,toe-11,93,toe+2);
            band.AddBezier(93,toe+2,74,toe+4,64,toe+2,47,toe-5);
            g.FillPath(metal,band);
            g.DrawPath(edge,band);
            g.DrawBezier(sheen,51,toe-7,56,toe-32,69,toe-40,86,toe-46);
        }
    }
}
