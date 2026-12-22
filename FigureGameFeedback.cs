using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

internal sealed partial class FigureGame
{
    // One waveform per click so the hit does not cut off the shot.
    private static void PlayShot(Fx? hit, int volume) =>
        SceneCue.Play(0, volume, (time,noise) => ShotSample(hit,time,noise));

    private static double ShotSample(Fx? hit, double time, double noise)
    {
        double shot = (2.8*noise + .65*Math.Sin(Math.Tau*(95*time-8*Math.Exp(-65*time))))*Math.Exp(-30*time);
        double t = time-.065;
        if (hit == null || t < 0) return shot;
        double Note(double hz, double start=0, double decay=10)
        {
            double u = t-start;
            return u<0 ? 0 : Math.Sin(Math.Tau*hz*u)*Math.Exp(-decay*u);
        }
        double cue = hit switch
        {
            Fx.Boom => (4*noise+Note(62))*Math.Exp(-6*t),
            Fx.Puzzle => Note(370,0,33)+Note(280,.065,30)+Note(195,.14,26)+Note(125,.23,22),
            Fx.Smoke => (noise+Math.Sin(Math.Tau*(820-580*t)*t))*Math.Sin(5*t)*Math.Exp(-3*t),
            Fx.Gold => Note(988)+Note(1480,.075)+.45*Note(2960,.075),
            Fx.Pixels => Note(660,0,40)+Note(990,.045,40)+Note(1320,.09,40)+Note(1980,.135),
            Fx.Hearts => Note(523)+Note(659,.09)+Note(784,.18),
            Fx.Snow => Note(1568)+Note(2093,.08)+.4*Note(3136,.14),
            _ => Note(880)+Note(1319,.085)
        };
        return shot+.6*cue;
    }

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
