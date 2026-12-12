using System.Runtime.InteropServices;
using System.Text;

namespace WALLPAPERmanager;

/// <summary>
/// Globaler Maus-Hook für die Steuerung der Pinwand direkt auf dem Desktop.
/// Das Pinwand-Fenster liegt hinter den Desktop-Symbolen und bekommt selbst keine Klicks;
/// deshalb werden Mittelklick und Mausrad hier abgefangen – aber nur, wenn der Zeiger
/// wirklich auf dem Desktop steht (nicht über einem Programmfenster).
/// Linksklick, Doppelklick und Rechtsklick werden nie angefasst.
/// </summary>
internal sealed class DesktopMouseHook : IDisposable
{
    public enum Kind { MiddleDown, MiddleUp, Wheel }

    /// <summary>Rückgabe true = Ereignis verschlucken (nicht an den Desktop weitergeben).</summary>
    public delegate bool Handler(Point screenPoint, Kind kind, int wheelDelta, bool shift, bool ctrl);

    private const int WH_MOUSE_LL = 14;
    private const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MOUSEWHEEL = 0x020A;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public int X, Y; public uint MouseData, Flags, Time; public IntPtr Extra; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Native.POINT pt);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);

    private readonly HookProc _proc;   // Referenz halten, sonst sammelt der GC den Callback ein
    private readonly Handler _handler;
    private IntPtr _hook;
    private bool _swallowMiddleUp;

    public DesktopMouseHook(Handler handler)
    {
        _handler = handler;
        _proc = Callback;
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Write("Maus-Hook konnte nicht gesetzt werden: " + Marshal.GetLastWin32Error());
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int msg = (int)wParam;
            if (msg is WM_MBUTTONDOWN or WM_MBUTTONUP or WM_MOUSEWHEEL)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var pt = new Point(data.X, data.Y);
                    if (msg == WM_MBUTTONUP)
                    {
                        if (_swallowMiddleUp) { _swallowMiddleUp = false; _handler(pt, Kind.MiddleUp, 0, false, false); return (IntPtr)1; }
                    }
                    else if (IsDesktopAt(pt))
                    {
                        bool shift = (GetAsyncKeyState(0x10) & 0x8000) != 0;
                        bool ctrl = (GetAsyncKeyState(0x11) & 0x8000) != 0;
                        var kind = msg == WM_MBUTTONDOWN ? Kind.MiddleDown : Kind.Wheel;
                        int delta = msg == WM_MOUSEWHEEL ? (short)(data.MouseData >> 16) : 0;
                        // Strg+Mausrad ändert auf dem Desktop die Symbolgröße – das nicht abfangen
                        if (kind == Kind.Wheel && ctrl) return CallNextHookEx(_hook, code, wParam, lParam);
                        if (_handler(pt, kind, delta, shift, ctrl))
                        {
                            if (kind == Kind.MiddleDown) _swallowMiddleUp = true;
                            return (IntPtr)1;
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Maus-Hook: " + ex.Message); }
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    /// <summary>Steht der Zeiger auf dem Desktop (Symbolansicht bzw. Hintergrund), nicht über einem Fenster?</summary>
    private static bool IsDesktopAt(Point p)
    {
        var h = WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y });
        if (h == IntPtr.Zero) return false;
        string cls = Native.GetClassName(h);
        if (cls == "SysListView32") return Native.GetClassName(Native.GetParent(h)) == "SHELLDLL_DefView";
        if (cls is "SHELLDLL_DefView" or "WorkerW" or "Progman") return true;
        // unser eigenes Pinwand-Fenster
        var sb = new StringBuilder(64);
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString() == "WALLPAPERmanager";
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

    public void Dispose()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }
}
