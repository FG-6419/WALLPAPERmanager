using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    // Die drei kleinen Motive werden einmal in vierfacher Auflösung gezeichnet.
    private static readonly Lazy<Bitmap>[] Trays = { new(() => TrayImage(7)), new(() => TrayImage(8)), new(() => TrayImage(9)) };

    private static void DrawTray(Graphics g, int item) =>
        g.DrawImage(Trays[item - 7].Value, new RectangleF(-13, -19, 30, 18));

    private static Bitmap TrayImage(int item)
    {
        var image = new Bitmap(120,72);
        using var g = Graphics.FromImage(image);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        void Oval(Brush b, int x,int y,int w,int h) => g.FillEllipse(b,x,y,w,h);
        void Band(int x,int y,int w,int h,Color top,Color bottom)
        {
            var rect = new Rectangle(x,y,w,h);
            using var brush = new LinearGradientBrush(rect,top,bottom,90f);
            g.FillRectangle(brush,rect);
        }
        using var rim = new Pen(Color.WhiteSmoke,3);
        using var glint = new Pen(Color.FromArgb(190,255,255,255),2);
        Oval(Brushes.MidnightBlue,2,49,116,22);
        Band(3,56,114,9,Color.White,Color.SlateGray);
        Oval(Brushes.SlateGray,2,46,116,18);
        g.DrawEllipse(rim,2,46,116,18);
        Oval(Brushes.DarkSlateGray,14,50,92,11);
        if (item == 7)
        {
            foreach (int x in new[]{18,62})
            {
                g.DrawEllipse(rim,x+20,24,19,24);
                Band(x,17,28,39,Color.Gold,Color.DarkOrange);
                g.DrawRectangle(rim,x,16,28,40);
                for (int j=0;j<3;j++) g.DrawLine(glint,x+5+8*j,24,x+5+8*j,52);
                Oval(Brushes.White, x-2,11,32,12);
                Oval(Brushes.White, x+3,6,16,12);
                Oval(Brushes.FloralWhite,x+16,8,12,18);
                Oval(Brushes.White,x+2,15,6,17);
            }
        }
        else if (item == 8)
        {
            using var fries = new Pen(Color.Gold,5);
            for (int j=0;j<7;j++) g.DrawLine(fries,74+j*4,35,69+j*6,10+j%3*4);
            g.FillPolygon(Brushes.Crimson,new Point[]{new(66,25),new(105,25),new(99,55),new(72,55)});
            Oval(Brushes.Gold,80,34,11,12);
            Oval(Brushes.SandyBrown,13,39,55,18);
            Oval(Brushes.SaddleBrown,11,33,59,17);
            g.FillPolygon(Brushes.Gold,new Point[]{new(10,34),new(70,34),new(50,46)});
            Oval(Brushes.Firebrick,14,28,52,10);
            for(int j=0;j<5;j++) Oval(Brushes.YellowGreen,10+12*j,26,15,10);
            Oval(Brushes.Peru,13,13,55,19);
            Oval(Brushes.SandyBrown,15,12,51,17);
            for(int j=0;j<8;j++) Oval(Brushes.Cornsilk,22+5*j,16+j%3*3,3,2);
        }
        else
        {
            Oval(Brushes.WhiteSmoke,10,47,51,10);
            g.DrawEllipse(rim,43,29,17,15);
            Oval(Brushes.White,16,17,35,35);
            Band(16,24,35,15,Color.White,Color.Gainsboro);
            Oval(Brushes.SaddleBrown,18,21,31,9);
            g.DrawEllipse(glint,18,21,31,9);
            g.DrawBezier(glint,34,18,42,12,25,11,34,4);
            Oval(Brushes.White,57,47,51,10);
            Band(63,26,39,25,Color.Sienna,Color.Maroon);
            Band(63,36,39,5,Color.Pink,Color.White);
            Oval(Brushes.FloralWhite,62,20,41,12);
            Oval(Brushes.White,75,14,18,13);
            Oval(Brushes.Crimson,78,8,12,12);
            Oval(Brushes.Pink,80,10,4,4);
        }
        return image;
    }
}
