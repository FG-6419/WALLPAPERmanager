namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    internal sealed partial class Textures
    {
        private static readonly Lazy<Bitmap> Officer = new(() => LoadSheet("ScenePolice.png"));
        private static readonly Lazy<Bitmap> Dresses = new(() => LoadSheet("SceneOfficerDress.png"));
        private static readonly Lazy<Bitmap> Swimwear = new(() => LoadSheet("SceneOfficerSwim.png"));

        // Jede Reihe hat drei gleich breite Zellen mit demselben Hüft- und Handanker.
        private static void DrawPoliceOutfit(Graphics g, Costume c)
        {
            var (sheet, cell) = c switch
            {
                { Bikini: true } => (Swimwear, 1),
                { TwoPiece: true } => (Swimwear, 0),
                { OutfitStyle: >= 3 } => (Dresses, Math.Clamp(c.OutfitStyle - 3, 0, 2)),
                _ => (Officer, Math.Clamp(c.OutfitStyle, 0, 2))
            };
            var image = sheet.Value;
            int width = image.Width / 3;
            g.DrawImage(image, new Rectangle(0, 0, 724, 724),
                new Rectangle(cell * width, 0, width, image.Height), GraphicsUnit.Pixel);
        }
    }
}
