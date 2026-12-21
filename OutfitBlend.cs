using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private Textures? outer, inner;
        private byte[]? mix, target;
        private Bitmap? alignedA, alignedB;
        private PointF[,]? motion;

        internal static bool CanBlend(int id, Costume style) =>
            id >= 2 && !style.Bikini && (!style.TwoPiece || Wardrobe.SupportsBikini(id));

        // Beide Ansichten bleiben beim Ziehen im Cache. Die Mischung erfolgt
        // mit vormultipliziertem Alpha, damit keine dunklen Ränder entstehen.
        private Bitmap BlendOutfit(int id, Costume style)
        {
            int amount = style.BlendTenths ?? style.Transparency * 10;
            var dressed = style with { Transparency = 0, BlendTenths = null, OutfitBlend = null, AutoBlend = false };
            var lingerie = dressed with
            {
                TwoPiece = true, Bikini = style.TwoPiece,
                OutfitStyle = id >= Wardrobe.Nurse ? 2 : 0,
                Corset = id < Wardrobe.Bunny
            };
            if (id == Wardrobe.Police)
                lingerie = dressed with { OutfitStyle = (dressed.OutfitStyle + 1) % 3 };
            var b = (inner ??= new()).Body(id, lingerie);
            if (amount >= 1000) return (Bitmap)b.Clone();
            var a = (outer ??= new()).Body(id, dressed);
            // Dessous und Bikini teilen dieselbe Pose. Hier nur die Farben mischen.
            bool align = id != Wardrobe.Police && !style.TwoPiece && id != Wardrobe.Bunny &&
                (id >= Wardrobe.Nurse ? style.OutfitStyle != 2 : !style.Corset);
            return MixImages(a, b, amount, align);
        }

        private Bitmap MixImages(Bitmap a, Bitmap b, int t, bool align)
        {
            var rect = new Rectangle(Point.Empty, a.Size);
            var format = PixelFormat.Format32bppPArgb;
            int length = rect.Width * rect.Height * 4;
            if (mix?.Length != length) { mix = new byte[length]; target = new byte[length]; }
            void Read(Bitmap source, byte[] buffer)
            {
                var bits = source.LockBits(rect, ImageLockMode.ReadOnly, format);
                try { Marshal.Copy(bits.Scan0, buffer, 0, length); }
                finally { source.UnlockBits(bits); }
            }
            if (alignedA != a || alignedB != b)
            {
                Read(a, mix);
                Read(b, target!);
                motion = align ? EstimateMotion(mix, target!, rect.Width, rect.Height) : null;
                alignedA = a;
                alignedB = b;
            }
            byte[] output;
            if (motion != null)
                output = InterpolateOutfit(mix, target!, motion, rect.Width, rect.Height, t / 1000f);
            else
            {
                output = new byte[length];
                for (int n=0; n<length; n++)
                    output[n] = (byte)((mix[n]*(1000-t) + target![n]*t + 500)/1000);
            }
            var result = new Bitmap(rect.Width, rect.Height, format);
            var data = result.LockBits(rect, ImageLockMode.WriteOnly, format);
            try { Marshal.Copy(output, 0, data.Scan0, length); }
            finally { result.UnlockBits(data); }
            return result;
        }
    }
}
