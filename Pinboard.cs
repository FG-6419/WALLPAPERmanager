using System.Text.Json.Serialization;

namespace WALLPAPERmanager;

/// <summary>
/// Pinwand: frei angeordnete, gedrehte und überlappende Videos und Bilder.
/// Positionen und Größen sind relativ zur Bildschirmfläche gespeichert (0..1),
/// damit die Pinwand bei einer anderen Auflösung mitskaliert.
/// </summary>
public sealed class PinboardLayout
{
    public int BackgroundColor { get; set; } = unchecked((int)0xFF2B2B2B);   // ARGB
    public string? BackgroundImage { get; set; }
    public List<PinItem> Items { get; set; } = new();   // Reihenfolge = Ebenen (letztes oben)

    public PinboardLayout Clone() => new()
    {
        BackgroundColor = BackgroundColor,
        BackgroundImage = BackgroundImage,
        Items = Items.Select(i => i.Clone()).ToList(),
    };
}

public enum PinFit { Fill, Fit }

public sealed class PinItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Video, Bild oder Ordner (Videos und Bilder nacheinander).</summary>
    public string Source { get; set; } = "";
    /// <summary>Mittelpunkt relativ zur Bildschirmbreite/-höhe (0..1).</summary>
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    /// <summary>Breite relativ zur Bildschirmbreite, Höhe relativ zur Bildschirmhöhe (max. 1).</summary>
    public double W { get; set; } = 0.3;
    public double H { get; set; } = 0.3;
    /// <summary>Drehung in Grad, im Uhrzeigersinn.</summary>
    public double Rotation { get; set; }
    public bool Frame { get; set; } = true;
    public bool Shadow { get; set; } = true;
    public bool Sound { get; set; }
    public PinFit Fit { get; set; } = PinFit.Fill;
    public bool Shuffle { get; set; }
    /// <summary>Anzeigedauer von Bildern in einem Ordner (Sekunden).</summary>
    public int ImageSeconds { get; set; } = 10;

    [JsonIgnore] public bool IsFolder => Directory.Exists(Source);
    [JsonIgnore] public bool IsImage => !IsFolder && Playlist.IsImage(Source);

    public PinItem Clone()
    {
        var c = (PinItem)MemberwiseClone();
        return c;
    }

    /// <summary>Gleicher Inhalt (Datei/Ordner und Wiedergabe) – dann muss der Renderer nichts neu laden.</summary>
    public bool SameContent(PinItem o) =>
        string.Equals(Source, o.Source, StringComparison.OrdinalIgnoreCase) && Shuffle == o.Shuffle
        && ImageSeconds == o.ImageSeconds;
}
