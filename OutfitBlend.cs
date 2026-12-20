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
            id >= 2 && !style.TwoPiece;

        // Beide Ansichten bleiben beim Ziehen im Cache. Die Mischung erfolgt
        // mit vormultipliziertem Alpha, damit keine dunklen Ränder entstehen.
        private Bitmap BlendOutfit(int id, Costume style)
        {
            var dressed = style with { Transparency = 0 };
            var lingerie = dressed with
            {
                TwoPiece = true,
                OutfitStyle = id >= Wardrobe.Nurse ? 2 : 0,
                Corset = id < Wardrobe.Bunny
            };
            var b = (inner ??= new()).Body(id, lingerie);
            if (style.Transparency >= 100) return (Bitmap)b.Clone();
            var a = (outer ??= new()).Body(id, dressed);
            return MixImages(a, b, style.Transparency, new Bitmap(a.Width, a.Height, PixelFormat.Format32bppPArgb));
        }

        private Bitmap? frameA, frameB;

        internal void BlendWalk(Graphics g, Pose pose, int amount)
        {
            const int scale = 3;
            var bounds = new Rectangle(0, -Headroom, (int)WalkerSize.Width, (int)WalkerSize.Height);
            Bitmap Render(ref Bitmap? frame, bool comic)
            {
                frame ??= new Bitmap(bounds.Width * scale, bounds.Height * scale, PixelFormat.Format32bppPArgb);
                using var canvas = Graphics.FromImage(frame);
                canvas.Clear(Color.Transparent);
                canvas.ScaleTransform(scale, scale);
                canvas.TranslateTransform(0, Headroom);
                if (comic) DrawComic(canvas, pose);
                else DrawDressedWoman(canvas, pose);
                return frame;
            }
            var a = Render(ref frameA, false);
            var b = Render(ref frameB, true);
            g.DrawImage(MixImages(a, b, amount, a), bounds);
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
