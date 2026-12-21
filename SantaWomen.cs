using System.Drawing.Drawing2D;

namespace WALLPAPERmanager;

/// <summary>
/// Die drei Weihnachtsfrauen: rotes Samtkleid mit Geschenk, grüne Elfe mit Lolli, gestreiftes Kleid mit Türkranz.
/// Die Reihenfolge entspricht den drei rechten Motiven in Women.png.
/// </summary>
internal static partial class SantaArt
{
    public const int WomanStyles = 3;

    public static void DrawWoman(Graphics g, in Pose p)
    {
        DrawDressedWoman(g, Dress(p));
    }

    private static Pose Dress(in Pose p)
    {
        if (p.Outfit is not { } c || !Wardrobe.SupportsBikini(p.Style + 2))
            return p;
        int percent = c.FineBlend(p.Style + 2);
        var pose = p;
        bool second = c.TwoPiece || percent >= 500 || c.Bikini;
        int blend = c.Bikini ? 0 : c.TwoPiece ? percent : second ? 2 * percent - 1000 : 2 * percent;
        pose.Outfit = c with
        {
            TwoPiece = second, Transparency = (blend + 9) / 10, BlendTenths = blend, OutfitBlend = null,
            Corset = second ? p.Style + 2 < Wardrobe.Bunny : c.Corset,
            OutfitStyle = second && p.Style + 2 >= Wardrobe.Nurse ? (p.Style + 2 == Wardrobe.Police ? 4 : 2) : c.OutfitStyle
        };
        return pose;
    }

    private static void DrawDressedWoman(Graphics g, in Pose p)
    {
        int style = (p.Style % WomanStyles + WomanStyles) % WomanStyles;
        float bob = -MathF.Abs(MathF.Cos(p.Phase)) * 1.6f * p.Walk - (1 - p.Walk) * (MathF.Sin(p.Time * 2.2f) * 0.35f + 0.35f);
        float shrink = 1 - p.Hop * 0.03f;
        for (int i = 3; i >= 1; i--) Ellipse(g, Color.FromArgb(26, 0, 0, 0), 55, 114, (11 + i * 4) * shrink, 2 + i * 1.1f);

        var s = g.Save();
        g.TranslateTransform(0, -p.Hop);
        float top = p.Style == Wardrobe.Bunny - 2 ? 73 + p.Flare * 2 : 72 - p.CorsetFit;
        if (p.Style == Wardrobe.Cat - 2) top = 72.8f + p.Flare * 2;
        var legs = g.Save();
        if (p.Style == Wardrobe.Police - 2)
            g.SetClip(new RectangleF(0, (77 - 3 * (p.Outfit?.TwoPiece == true || p.Outfit?.OutfitStyle == 4 ? 1 : (p.Outfit?.Transparency ?? 0)/100f)) + bob - p.Extension, 110, 110), CombineMode.Intersect);
        DrawLegs(g, p, style + 1, top + bob - p.Extension);
        g.Restore(legs);

        DrawBody(g, p, p.Style + 2, 80 + p.Flare * 2, bob - p.Extension);
        g.Restore(s);
    }

    private static readonly Dictionary<string, GraphicsPath> NamePaths = new();   // nur im UI-Thread benutzt

    /// <summary>Name auf dem Mützenrand, auf die Breite eingepasst; bei Blick nach links zurückgespiegelt, damit er lesbar bleibt.</summary>
    private static void NameOnBand(Graphics g, string name, Color c, bool mirror)
    {
        if (!NamePaths.TryGetValue(name, out var path))
        {
            if (NamePaths.Count > 40) { foreach (var old in NamePaths.Values) old.Dispose(); NamePaths.Clear(); }
            path = new GraphicsPath();
            using var family = new FontFamily("Segoe UI");
            path.AddString(name, family, (int)FontStyle.Bold, 20, PointF.Empty, StringFormat.GenericTypographic);
            var b = path.GetBounds();
            if (b.Width > 0 && b.Height > 0)
            {
                float k = MathF.Min(32 / b.Width, 8.4f / b.Height);
                using var m = new Matrix();
                m.Scale(k, k);
                m.Translate(-b.X - b.Width / 2, -b.Y - b.Height / 2);
                path.Transform(m);
            }
            NamePaths[name] = path;
        }
        var s = g.Save();
        if (mirror) g.ScaleTransform(-1, 1);
        using var br = new SolidBrush(c);
        g.FillPath(br, path);
        g.Restore(s);
    }
}
