namespace WALLPAPERmanager;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, @"Local\WALLPAPERmanager_SingleInstance", out bool first);
        if (!first)
        {
            MessageBox.Show("WALLPAPERmanager läuft bereits (siehe Infobereich der Taskleiste).", "WALLPAPERmanager");
            return;
        }

        Settings.MigrateAutostart();
        ApplicationConfiguration.Initialize();
        Application.Run(new App());
    }
}
