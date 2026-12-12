namespace WALLPAPERmanager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        using var mutex = new Mutex(true, @"Local\WALLPAPERmanager_SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("WALLPAPERmanager läuft bereits (siehe Infobereich der Taskleiste).", "WALLPAPERmanager");
            return;
        }

        // Unerwartete Fehler protokollieren statt einen Fehlerdialog auf den Desktop zu legen
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Write("Unerwarteter Fehler: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unerwarteter Fehler (beendet): " + e.ExceptionObject);

        Settings.MigrateAutostart();
        ApplicationConfiguration.Initialize();
        // --editor: Pinwand-Editor direkt öffnen (z. B. für eine Verknüpfung)
        // --settings: Einstellungsfenster direkt öffnen
        Application.Run(new App(
            openEditor: args.Contains("--editor", StringComparer.OrdinalIgnoreCase),
            openSettings: args.Contains("--settings", StringComparer.OrdinalIgnoreCase),
            openGallery: args.Contains("--gallery", StringComparer.OrdinalIgnoreCase)));
    }
}
