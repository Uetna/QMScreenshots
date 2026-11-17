namespace ScreenshotApp.Core;

/// <summary>
/// Пути локального хранения данных приложения. Сетевые хранилища не используются.
/// </summary>
public static class AppPaths
{
    public static string LocalAppDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenshotApp");

    public static string DefaultScreenshotFolder => Path.Combine(LocalAppDataRoot, "Screenshots");

    public static string SettingsFile => Path.Combine(LocalAppDataRoot, "settings.json");

    public static string HistoryFile => Path.Combine(LocalAppDataRoot, "history.json");

    public static string LogsFolder => Path.Combine(LocalAppDataRoot, "logs");

    public static string LogFile => Path.Combine(LogsFolder, "screenshotapp.log");

    public static void EnsureDirectory(string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
        {
            Directory.CreateDirectory(path);
        }
    }
}
