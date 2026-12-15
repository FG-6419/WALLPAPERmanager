using System.Runtime.InteropServices;
using System.Text;

namespace WALLPAPERmanager;

/// <summary>
/// Globaler Maus-Hook für die Steuerung der Pinwand direkt auf dem Desktop.
/// Das Pinwand-Fenster liegt hinter den Desktop-Symbolen und bekommt selbst keine Klicks;
/// deshalb werden Mittelklick und Mausrad hier abgefangen – aber nur, wenn der Zeiger
/// wirklich auf dem Desktop steht (nicht über einem Programmfenster).
/// Linksklick, Doppelklick und Rechtsklick werden nie verschluckt (Doppelklicks nur beobachtet, für Notizen) –
/// Ausnahmen: Alt + Linksklick auf einen Rahmen an einer Stelle ohne Desktop-Symbol (Rahmen-Menü) und
/// Ziehen auf dem Rahmen, dessen Bildausschnitt gerade eingestellt wird (Ausschnitt-Modus).
///
/// Der Hook läuft in einem eigenen Thread mit eigener Nachrichtenschleife: Windows entfernt einen
/// Low-Level-Hook stillschweigend, wenn er einmal zu langsam antwortet. Im Haupt-Thread hätte schon
/// ein kurzes Warten (z. B. auf ein langsames Laufwerk) die Steuerung dauerhaft abgeschaltet.
/// Der Handler wird deshalb auf diesem Hook-Thread aufgerufen und muss schnell und threadsicher sein.
/// </summary>
internal sealed class DesktopMouseHook : IDisposable
{
    /// <summary>AltLeft = Alt + Linksklick (Rahmen-Menü); wird nur verschluckt, wenn der Handler es übernimmt.</summary>
    public enum Kind { MiddleDown, MiddleUp, Wheel, LeftDouble, AltLeft, PanDown, PanMove, PanUp }

    /// <summary>
    /// Ausschnitt-Modus (ein Rahmen wird per Ziehen verschoben): Linksklick auf dem Desktop wird als PanDown gemeldet;
    /// übernimmt der Handler ihn, werden Drücken und Loslassen verschluckt und die Bewegungen dazwischen gemeldet.
    /// </summary>
    public volatile bool PanMode;
    private bool _panDragging;
    private const int WM_MOUSEMOVE = 0x0200;

    /// <summary>
    /// Doppelklicks auf dem Desktop melden (für Notizen). Nur beobachten: der Desktop bekommt den Klick
    /// trotzdem; der Rückgabewert des Handlers wird dafür ignoriert.
    /// </summary>
    public volatile bool ObserveDoubleClick;
    private uint _lastLeftTime;
    private Point _lastLeftPt;

    /// <summary>Rückgabe true = Ereignis verschlucken (nicht an den Desktop weitergeben).</summary>
    public delegate bool Handler(Point screenPoint, Kind kind, int wheelDelta, bool shift, bool ctrl);

    private const int WH_MOUSE_LL = 14;
    [DllImport("user32.dll")] private static extern uint GetDoubleClickTime();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    private const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
    private const int VK_MENU = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KEYBDINPUT Ki; }
    [DllImport("user32.dll")] private static extern uint SendInput(uint n, INPUT[] inputs, int size);
    private const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208, WM_MOUSEWHEEL = 0x020A, WM_QUIT = 0x0012, WM_TIMER = 0x0113;
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr hwnd, IntPtr id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool KillTimer(IntPtr hwnd, IntPtr id);

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public int X, Y; public uint MouseData, Flags, Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG { public IntPtr Hwnd; public uint Message; public IntPtr WParam, LParam; public uint Time; public int X, Y; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool PostThreadMessage(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Native.POINT pt);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr h, StringBuilder sb, int max);

    private readonly HookProc _proc;   // Referenz halten, sonst sammelt der GC den Callback ein
    private readonly Handler _handler;
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new(false);
    private IntPtr _hook;
    private uint _threadId;
    private bool _swallowMiddleUp, _swallowLeftUp;

    public DesktopMouseHook(Handler handler)
    {
        _handler = handler;
        _proc = Callback;
        _thread = new Thread(Run) { IsBackground = true, Name = "Maus-Hook" };
        _thread.SetApartmentState(ApartmentState.STA);   // für die Symbol-Prüfung per Accessibility (Alt+Linksklick)
        _thread.Start();
        _ready.Wait(2000);
    }

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Log.Write("Maus-Hook konnte nicht gesetzt werden: " + Marshal.GetLastWin32Error());
        _ready.Set();
        // Sicherheitsnetz: jede Minute neu setzen – falls Windows den Hook doch einmal entfernt hat
        // (z. B. unter hoher Systemlast), ist die Steuerung spätestens dann wieder da.
        var timer = SetTimer(IntPtr.Zero, IntPtr.Zero, 60_000, IntPtr.Zero);
        while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)   // Nachrichtenschleife (Hook-Aufrufe kommen hierüber)
        {
            if (m.Message == WM_TIMER)
            {
                var fresh = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
                if (fresh != IntPtr.Zero)
                {
                    var old = _hook;
                    _hook = fresh;
                    if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
                }
            }
        }
        KillTimer(IntPtr.Zero, timer);
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int msg = (int)wParam;
            // Alt + Linksklick auf einen Rahmen: Rahmen-Menü. Nur dann wird der Klick (samt Loslassen) verschluckt.
            if (msg == WM_LBUTTONDOWN && (GetAsyncKeyState(VK_MENU) & 0x8000) != 0)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var pt = new Point(data.X, data.Y);
                    if (IsDesktopAt(pt) && _handler(pt, Kind.AltLeft, 0, (GetAsyncKeyState(0x10) & 0x8000) != 0, false))
                    {
                        _swallowLeftUp = true;
                        SuppressAltMenu();
                        return (IntPtr)1;
                    }
                }
                catch (Exception ex) { Log.Write("Maus-Hook: " + ex.Message); }
            }
            if (msg == WM_LBUTTONUP && _swallowLeftUp)
            {
                _swallowLeftUp = false;
                return (IntPtr)1;
            }
            // Ausschnitt verschieben: Ziehen auf dem Rahmen (Bewegungen nur melden, nie verschlucken)
            if (_panDragging && msg is WM_MOUSEMOVE or WM_LBUTTONUP)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var pt = new Point(data.X, data.Y);
                    if (msg == WM_MOUSEMOVE) _handler(pt, Kind.PanMove, 0, false, false);
                    else
                    {
                        _panDragging = false;
                        _handler(pt, Kind.PanUp, 0, false, false);
                        return (IntPtr)1;
                    }
                }
                catch (Exception ex) { Log.Write("Maus-Hook: " + ex.Message); }
            }
            else if (PanMode && msg == WM_LBUTTONDOWN)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var pt = new Point(data.X, data.Y);
                    if (IsDesktopAt(pt) && _handler(pt, Kind.PanDown, 0, false, false))
                    {
                        _panDragging = true;
                        return (IntPtr)1;
                    }
                }
                catch (Exception ex) { Log.Write("Maus-Hook: " + ex.Message); }
            }
            if (msg == WM_LBUTTONDOWN && ObserveDoubleClick)
            {
                try
                {
                    var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    var pt = new Point(data.X, data.Y);
                    bool dbl = data.Time - _lastLeftTime <= GetDoubleClickTime()
                               && Math.Abs(pt.X - _lastLeftPt.X) <= GetSystemMetrics(36 /*SM_CXDOUBLECLK*/) / 2 + 1
                               && Math.Abs(pt.Y - _lastLeftPt.Y) <= GetSystemMetrics(37 /*SM_CYDOUBLECLK*/) / 2 + 1;
                    if (dbl)
                    {
                        _lastLeftTime = 0;   // ein dritter Klick ist kein neuer Doppelklick
                        if (IsDesktopAt(pt)) _handler(pt, Kind.LeftDouble, 0, false, false);
                    }
                    else { _lastLeftTime = data.Time; _lastLeftPt = pt; }
                }
                catch (Exception ex) { Log.Write("Maus-Hook: " + ex.Message); }
                return CallNextHookEx(_hook, code, wParam, lParam);   // Linksklicks nie verschlucken
            }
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
                        if (ctrl) return CallNextHookEx(_hook, code, wParam, lParam);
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

    /// <summary>
    /// Ein unbelegter Tastendruck (VK 0xFF) zwischen Alt-Drücken und -Loslassen: Sonst würde das Programm, das noch
    /// den Fokus hat (der Klick ging ja nicht an den Desktop), beim Loslassen von Alt seine Menüleiste öffnen.
    /// </summary>
    private static void SuppressAltMenu()
    {
        const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 2;
        var inputs = new[]
        {
            new INPUT { Type = INPUT_KEYBOARD, Ki = new KEYBDINPUT { Vk = 0xFF } },
            new INPUT { Type = INPUT_KEYBOARD, Ki = new KEYBDINPUT { Vk = 0xFF, Flags = KEYEVENTF_KEYUP } },
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>Steht der Zeiger auf dem Desktop (Symbolansicht bzw. Hintergrund), nicht über einem Fenster?</summary>
    private static bool IsDesktopAt(Point p)
    {
        var h = WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y });
        if (h == IntPtr.Zero) return false;
        string cls = Native.GetClassName(h);
        if (cls == "SysListView32") return Native.GetClassName(Native.GetParent(h)) == "SHELLDLL_DefView";
        if (cls is "SHELLDLL_DefView" or "WorkerW" or "Progman") return true;
        var sb = new StringBuilder(64);   // unser eigenes Pinwand-Fenster
        GetWindowText(h, sb, sb.Capacity);
        return sb.ToString() == "WALLPAPERmanager";
    }

    public void Dispose()
    {
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(1000);
        _ready.Dispose();
    }
}
