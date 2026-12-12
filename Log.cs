namespace WALLPAPERmanager;

/// <summary>Minimales Fehlerprotokoll in %TEMP%\WALLPAPERmanager.log (wird klein gehalten).</summary>
internal static class Log
{
    private static readonly string FilePath = Path.Combine(Path.GetTempPath(), "WALLPAPERmanager.log");

    public static void Write(string message)
    {
        try
        {
            var fi = new FileInfo(FilePath);
            if (fi.Exists && fi.Length > 256 * 1024) fi.Delete();
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch { }
    }
}
