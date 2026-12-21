namespace WALLPAPERmanager;

internal static partial class SantaArt
{
    private static readonly Lazy<Bitmap>[] Trays =
    {
        new(() => LoadSheet("SceneBeer.png")),
        new(() => LoadSheet("SceneBurger.png")),
        new(() => LoadSheet("SceneCoffee.png"))
    };

    private static void DrawTray(Graphics g, int item)
    {
        var image = Trays[item - 7].Value;
        const float width = 32;
        float height = width * image.Height / image.Width;
        g.DrawImage(image, new RectangleF(-13, -height - .6f, width, height));
    }
}
