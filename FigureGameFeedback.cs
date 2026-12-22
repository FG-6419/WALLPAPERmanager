using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame
{
    public static Cursor CreateSight()
    {
        const int size=48, center=size/2;
        using var bitmap = new Bitmap(size,size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(center+.5f,center+.5f);
            using var border = new Pen(Color.FromArgb(240,8,15,28),4);
            using var light = new Pen(Color.White,1.6f);
            foreach (var pen in new[]{border,light})
            {
                g.DrawEllipse(pen,-13,-13,26,26);
                for (int i=0;i<4;i++)
                {
                    g.DrawLine(pen,6,0,21,0);
                    g.RotateTransform(90);
                }
            }
            g.FillEllipse(Brushes.Black,-3,-3,6,6);
            g.FillEllipse(Brushes.OrangeRed,-2,-2,4,4);
        }

        // A Windows CUR resource keeps the pointer responsive between frames.
        const int maskStride = ((size+31)/32)*4;
        const int dataBytes = size*(size*4+maskStride);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((short)0); writer.Write((short)2); writer.Write((short)1);
        writer.Write((byte)size); writer.Write((byte)size); writer.Write((short)0);
        writer.Write((short)center); writer.Write((short)center);
        writer.Write(40+dataBytes); writer.Write(22);
        writer.Write(40); writer.Write(size); writer.Write(size*2);
        writer.Write((short)1); writer.Write((short)32);
        writer.Write(0); writer.Write(dataBytes); writer.Write(new byte[16]);
        var mask = new byte[maskStride*size];
        for (int row=0; row<size; row++)
            for (int x=0; x<size; x++)
            {
                var pixel = bitmap.GetPixel(x,size-1-row);
                writer.Write(pixel.ToArgb());
                if (pixel.A==0) mask[row*maskStride+x/8] |= (byte)(128>>(x%8));
            }
        writer.Write(mask);
        stream.Position = 0;
        return new Cursor(stream);
    }
}
