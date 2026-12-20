using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private Textures? outer, inner;
        private byte[]? mix, target;

        internal static bool CanBlend(int id, Costume style) =>
            id >= 2 && !style.Bikini && (!style.TwoPiece || Wardrobe.SupportsBikini(id));

        // Beide Ansichten bleiben beim Ziehen im Cache. Die Mischung erfolgt
        // mit vormultipliziertem Alpha, damit keine dunklen Ränder entstehen.
        private Bitmap BlendOutfit(int id, Costume style)
        {
            var dressed = style with { Transparency = 0 };
            var lingerie = dressed with
            {
                TwoPiece = true, Bikini = style.TwoPiece,
                OutfitStyle = id >= Wardrobe.Nurse ? 2 : 0,
                Corset = id < Wardrobe.Bunny
            };
            var b = (inner ??= new()).Body(id, lingerie);
            if (style.Transparency >= 100) return (Bitmap)b.Clone();
            var a = (outer ??= new()).Body(id, dressed);
            return MixImages(a, b, style.Transparency, new Bitmap(a.Width, a.Height, PixelFormat.Format32bppPArgb));
        }

        private Bitmap MixImages(Bitmap a, Bitmap b, int t, Bitmap result)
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
            Read(a, mix);
            Read(b, target!);
            for (int n = 0; n < length; n++)
                mix[n] = (byte)((mix[n] * (100-t) + target![n] * t + 50) / 100);
            var data = result.LockBits(rect, ImageLockMode.WriteOnly, format);
            try { Marshal.Copy(mix, 0, data.Scan0, length); }
            finally { result.UnlockBits(data); }
            return result;
        }
    }
}
