using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WALLPAPERmanager;

/// <summary>
/// Virtuelle Windows-Desktops (Win + Tab): welcher ist aktiv, welche gibt es, wie heißen sie. Windows bietet dafür keine
/// offizielle Schnittstelle; der Explorer führt die Angaben aber in der Registrierung. Hier wird nur gelesen.
/// </summary>
internal static class VirtualDesktops
{
    internal static string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    /// <summary>Aktiver Desktop; null, solange es nur einen gibt und Windows nichts eingetragen hat.</summary>
    public static Guid? Current()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(KeyPath))
                if (ToGuid(k?.GetValue("CurrentVirtualDesktop")) is { } id) return id;
            // Windows 10: je Anmeldesitzung
            int session = Process.GetCurrentProcess().SessionId;
            using var s = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{session}\VirtualDesktops");
            return ToGuid(s?.GetValue("CurrentVirtualDesktop"));
        }
        catch { return null; }
    }

    private static Guid? ToGuid(object? v) => v is byte[] { Length: 16 } b ? new Guid(b) : null;

    /// <summary>Alle Desktops in der Reihenfolge der Aufgabenansicht, mit Namen ("Desktop 2", falls nicht umbenannt).</summary>
    public static List<(Guid Id, string Name)> All()
    {
        var list = new List<(Guid, string)>();
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
            if (k?.GetValue("VirtualDesktopIDs") is not byte[] ids) return list;
            for (int i = 0; i + 16 <= ids.Length; i += 16)
            {
                var id = new Guid(ids.AsSpan(i, 16));
                using var d = k.OpenSubKey($@"Desktops\{id:B}");
                string? name = d?.GetValue("Name") as string;
                list.Add((id, string.IsNullOrWhiteSpace(name) ? $"Desktop {i / 16 + 1}" : name.Trim()));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Haben die Desktops verschiedene Windows-Hintergrundbilder?</summary>
    public static bool WallpapersDiffer()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(KeyPath + @"\Desktops");
            if (k == null) return false;
            return k.GetSubKeyNames().Select(n => { using var d = k.OpenSubKey(n); return d?.GetValue("Wallpaper") as string ?? ""; })
                    .Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        }
        catch { return false; }
    }

    /// <summary>Meldet Änderungen (Desktopwechsel, neue, entfernte, umbenannte) sofort, ohne abzufragen. Aus einem eigenen Thread.</summary>
    public sealed class Watcher : IDisposable
    {
        private readonly ManualResetEvent _stop = new(false);
        private readonly Thread _thread;

        public Watcher(Action changed)
        {
            _thread = new Thread(() => Run(changed)) { IsBackground = true, Name = "Windows-Desktops" };
            _thread.Start();
        }

        private void Run(Action changed)
        {
            try
            {
                using var k = Registry.CurrentUser.OpenSubKey(KeyPath);
                if (k == null) return;   // dann genügt die Prüfung einmal pro Sekunde
                using var ev = new AutoResetEvent(false);
                while (true)
                {
                    if (RegNotifyChangeKeyValue(k.Handle, true, 0x1 | 0x4 /*NAME | LAST_SET*/, ev.SafeWaitHandle, true) != 0) return;
                    if (WaitHandle.WaitAny(new WaitHandle[] { _stop, ev }) == 0) return;
                    changed();
                }
            }
            catch (Exception ex) { Log.Write("Windows-Desktops werden nicht überwacht: " + ex.Message); }
        }

        public void Dispose()
        {
            _stop.Set();
            if (_thread.Join(1000)) _stop.Dispose();
        }

        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(SafeRegistryHandle key, bool subtree, uint filter, SafeWaitHandle ev, bool async);
    }
}

/// <summary>Was auf einem Windows-Desktop läuft. Der Stand des gerade aktiven Desktops steht immer in den <see cref="Settings"/> selbst.</summary>
public sealed class DesktopState
{
    /// <summary>App auf diesem Desktop aus: kein eigener Hintergrund, keine Notizen, keine Figuren.</summary>
    public bool Inactive { get; set; }
    public bool WindowsWallpaper { get; set; }
    public Guid? ProfileId { get; set; }

    public WallpaperMode Mode { get; set; }
    public string? Source { get; set; }
    public bool Shuffle { get; set; }
    public ScaleMode Scale { get; set; }
    public int TileCount { get; set; }
    public bool TileDifferent { get; set; }
    public PinFit SingleFit { get; set; }
    public int ImageSeconds { get; set; } = 10;
    public SceneKind Scene { get; set; }
    public SceneTime SceneTime { get; set; }
    public PinboardLayout Pinboard { get; set; } = new();
    /// <summary>Notizen und Weihnachtsfiguren; null bei Ständen aus 1.0.041 (dann gilt, was gerade eingestellt ist).</summary>
    public DesktopExtras? Extras { get; set; }

    public static DesktopState Take(Settings s) => new()
    {
        Inactive = s.DesktopInactive, WindowsWallpaper = s.UseWindowsWallpaper, ProfileId = s.ActiveProfileId,
        Mode = s.Mode, Source = s.Source, Shuffle = s.Shuffle, Scale = s.Scale, TileCount = s.TileCount, TileDifferent = s.TileDifferent,
        SingleFit = s.SingleFit, ImageSeconds = s.ImageSeconds, Scene = s.Scene, SceneTime = s.SceneTime, Pinboard = s.Pinboard.Clone(),
        Extras = DesktopExtras.Take(s),
    };

    public void Put(Settings s)
    {
        s.DesktopInactive = Inactive; s.UseWindowsWallpaper = WindowsWallpaper; s.ActiveProfileId = ProfileId;
        s.Mode = Mode; s.Source = Source; s.Shuffle = Shuffle; s.Scale = Scale; s.TileCount = TileCount; s.TileDifferent = TileDifferent;
        s.SingleFit = SingleFit; s.ImageSeconds = ImageSeconds; s.Scene = Scene; s.SceneTime = SceneTime; s.Pinboard = Pinboard.Clone();
        Extras?.Put(s);
    }

    /// <summary>Inhalt einer Konfiguration übernehmen und anzeigen.</summary>
    public void Use(WallpaperProfile p)
    {
        var tmp = new Settings();
        Put(tmp);
        p.ApplyTo(tmp);
        var n = Take(tmp);
        Mode = n.Mode; Source = n.Source; Shuffle = n.Shuffle; Scale = n.Scale; TileCount = n.TileCount; TileDifferent = n.TileDifferent;
        SingleFit = n.SingleFit; ImageSeconds = n.ImageSeconds; Scene = n.Scene; SceneTime = n.SceneTime; Pinboard = n.Pinboard;
        ProfileId = p.Id;
        Inactive = WindowsWallpaper = false;
    }

    /// <summary>
    /// Die zugehörige Konfiguration kann inzwischen (auf einem anderen Desktop) geändert oder gelöscht worden sein:
    /// geänderten Inhalt übernehmen, bei gelöschter läuft der Hintergrund ohne Konfiguration weiter.
    /// </summary>
    public void Refresh(List<WallpaperProfile> profiles)
    {
        if (ProfileId is not { } id) return;
        var p = profiles.FirstOrDefault(x => x.Id == id);
        if (p == null) { ProfileId = null; return; }
        var tmp = new Settings();
        Put(tmp);
        var mine = p.Clone();
        if (mine.UpdateFrom(tmp, allowKindChange: false) && Json(mine) == Json(p)) return;
        bool inactive = Inactive, windows = WindowsWallpaper;
        Use(p);
        Inactive = inactive; WindowsWallpaper = windows;
    }

    /// <summary>Kurzbezeichnung des Inhalts, z. B. "Pinwand (5 Elemente)"; null, wenn nichts eingestellt ist.</summary>
    public string? Describe()
    {
        var tmp = new Settings();
        Put(tmp);
        return WallpaperProfile.FromCurrent(tmp)?.DisplayName;
    }

    /// <summary>Läuft auf beiden derselbe Hintergrund (ohne Notizen und Figuren)?</summary>
    public bool SameContent(DesktopState o)
    {
        var (a, b) = (Extras, o.Extras);
        Extras = o.Extras = null;
        try { return Json(this) == Json(o); }
        finally { Extras = a; o.Extras = b; }
    }
    private static string Json<T>(T v) => JsonSerializer.Serialize(v);
}

/// <summary>Was neben dem Hintergrund je Desktop gilt: Notizen an/aus, Weihnachtsfiguren.</summary>
public sealed record DesktopExtras(bool NotesEnabled, bool SantaEnabled, int SantaCount, SantaFigures SantaFigures, string SantaNames, bool SantaSleigh, int SantaSize, bool FlyingWitch = false, bool FlyingPirate = false, SpecialScenes? Specials = null)
{
    public static DesktopExtras Take(Settings s) =>
        new(s.NotesEnabled, s.SantaEnabled, s.SantaCount, s.SantaFigures, s.SantaNames, s.SantaSleigh, s.SantaSize, s.FlyingWitch, s.FlyingPirate, s.Specials);

    public void Put(Settings s)
    {
        s.NotesEnabled = NotesEnabled; s.SantaEnabled = SantaEnabled; s.SantaCount = SantaCount; s.SantaFigures = SantaFigures;
        s.SantaNames = SantaNames; s.SantaSleigh = SantaSleigh; s.SantaSize = SantaSize; s.FlyingWitch = FlyingWitch; s.FlyingPirate = FlyingPirate; s.Specials = Specials ?? new();
    }
}

public enum DesktopChoiceKind { Keep, Own, Profile, Windows, Inactive }

/// <summary>Auswahl für einen Desktop aus dem Einstellungsfenster.</summary>
public sealed record DesktopChoice(Guid Desktop, DesktopChoiceKind Kind, Guid? ProfileId);
