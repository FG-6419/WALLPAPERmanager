using System.Runtime.InteropServices;

namespace WALLPAPERmanager;

/// <summary>Liest die Drehungs-Metadaten (z. B. von Handyvideos) aus dem Windows-Eigenschaftssystem.
/// Es werden nur Metadaten gelesen, kein Video dekodiert.</summary>
internal static class VideoInfo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PROPERTYKEY { public Guid fmtid; public uint pid; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PROPVARIANT
    {
        [FieldOffset(0)] public ushort vt;
        [FieldOffset(8)] public uint uintVal;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PROPERTYKEY key);
        void GetValue(ref PROPERTYKEY key, out PROPVARIANT value);
        void SetValue(ref PROPERTYKEY key, ref PROPVARIANT value);
        void Commit();
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHGetPropertyStoreFromParsingName(string path, IntPtr bindCtx, int flags,
        ref Guid riid, out IPropertyStore store);

    // System.Video.Orientation
    private static PROPERTYKEY s_orientation = new()
        { fmtid = new Guid("64440491-4c8b-11d1-8b70-080036b11a03"), pid = 99 };

    /// <summary>Drehung in Grad (0, 90, 180, 270); 0 wenn unbekannt.</summary>
    public static int GetRotation(string path)
    {
        IPropertyStore? store = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store);
            store.GetValue(ref s_orientation, out var v);
            uint deg = v.vt switch { 18 => v.uintVal & 0xFFFF, 19 => v.uintVal, _ => 0 };   // VT_UI2 / VT_UI4
            return (int)(deg % 360);
        }
        catch { return 0; }
        finally { if (store != null) Marshal.ReleaseComObject(store); }
    }
}
