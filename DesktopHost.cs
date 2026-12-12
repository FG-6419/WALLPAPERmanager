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
}
