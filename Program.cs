namespace WALLPAPERmanager;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // --render-scenes <Ordner>: alle Szenen zu allen Tageszeiten als PNG ablegen (zum Prüfen der Shader)
        int ri = Array.FindIndex(args, a => a.Equals("--render-scenes", StringComparison.OrdinalIgnoreCase));
        if (ri >= 0 && ri + 1 < args.Length)
        {
            Directory.CreateDirectory(args[ri + 1]);
            foreach (var k in Scenes.All)
                foreach (var t in Scenes.Times.Skip(1))
                    using (var b = SceneRenderer.RenderPreview(k, t, new Size(960, 540), 40))
                        b?.Save(Path.Combine(args[ri + 1], $"{k}_{t}.png"));
            return;
        }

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
