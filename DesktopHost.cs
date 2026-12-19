using System.Runtime.InteropServices;
using static WALLPAPERmanager.Native;

namespace WALLPAPERmanager;

/// <summary>Findet das Fenster hinter den Desktop-Symbolen, in das das Video eingebettet wird.</summary>
internal static class DesktopHost
{
    public readonly record struct Host(IntPtr Parent, IntPtr InsertAfter, bool Layered);

    public static Host Find()
    {
        IntPtr progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return default;

        // Explorer anweisen, das WorkerW-Fenster hinter den Symbolen anzulegen.
        SendMessageTimeout(progman, 0x052C, (IntPtr)0xD, (IntPtr)0x1, SMTO_NORMAL, 1000, out _);
        SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 1000, out _);

        // Windows 11 24H2 und neuer: Progman -> [SHELLDLL_DefView (Symbole), WorkerW (Hintergrundbild)]
        IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        IntPtr innerWorker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        if (defView != IntPtr.Zero && innerWorker != IntPtr.Zero)
        {
            // Unser Fenster kommt zwischen Symbole und Hintergrundbild. Progman hat keine
            // Redirection-Bitmap, Kindfenster müssen daher "layered" sein, um sichtbar zu werden.
            bool layered = (GetExStyle(progman) & WS_EX_NOREDIRECTIONBITMAP) != 0;
            return new Host(progman, defView, layered);
        }

        // Klassisches Layout (Windows 10 / Windows 11 vor 24H2):
        // eigenständiges WorkerW direkt hinter dem Fenster, das SHELLDLL_DefView enthält.
        IntPtr worker = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                worker = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);

        return worker != IntPtr.Zero
            ? new Host(worker, IntPtr.Zero, false)
            : new Host(progman, defView, false);
    }

    /// <summary>
    /// Vor dem Hintergrundbild von Windows bleiben: Beim Wechsel des virtuellen Desktops (und beim Ändern des
    /// Hintergrundbilds) holt der Explorer sein WorkerW-Fenster nach vorn und verdeckt uns damit. Dann wieder direkt hinter
    /// die Symbole setzen. false = unser Fenster gibt es nicht mehr (neu aufbauen).
    /// </summary>
    public static bool KeepInFront(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        for (var h = GetWindow(hwnd, 3 /*GW_HWNDPREV*/); h != IntPtr.Zero; h = GetWindow(h, 3))
        {
            if (Native.GetClassName(h) != "WorkerW") continue;
            var defView = FindWindowEx(GetParent(hwnd), IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero) SetWindowPos(hwnd, defView, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            break;
        }
        return true;
    }

    /// <summary>Meldet sofort, wenn der Explorer die Fenster des Desktops umsortiert (im Thread, der <see cref="Attach"/> aufruft).</summary>
    public sealed class OrderWatcher : IDisposable
    {
        private readonly WinEventProc _proc;   // Referenz halten, solange der Hook lebt
        private readonly Action _changed;
        private IntPtr _hook, _progman;

        public OrderWatcher(Action changed) { _changed = changed; _proc = OnEvent; }

        /// <summary>An den laufenden Explorer anhängen (nach dessen Neustart erneut aufrufen).</summary>
        public void Attach()
        {
            var progman = FindWindow("Progman", null);
            if (progman == _progman && _hook != IntPtr.Zero) return;
            Dispose();
            _progman = progman;
            if (progman == IntPtr.Zero) return;
            GetWindowThreadProcessId(progman, out uint pid);
            _hook = SetWinEventHook(0x8004, 0x8004 /*EVENT_OBJECT_REORDER*/, IntPtr.Zero, _proc, pid, 0, 0 /*WINEVENT_OUTOFCONTEXT*/);
            if (_hook == IntPtr.Zero) Log.Write("Reihenfolge der Desktop-Fenster wird nur einmal pro Sekunde geprüft");
        }

        private void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
        {
            if (hwnd == _progman) _changed();
        }

        public void Dispose()
        {
            if (_hook != IntPtr.Zero) UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }

        private delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc proc, uint pid, uint thread, uint flags);
        [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
}
