namespace ScreenshotApp.Core.Logging;

/// <summary>
/// Минималистичный файловый логгер. Приложение не отправляет данные в сеть.
/// </summary>
public static class AppLogger
{
    private const long MaxLogSizeBytes = 1024 * 1024;
    private static readonly object Sync = new();

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? exception = null) => Write("WARN", message, exception);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(AppPaths.LogsFolder);
                RotateIfNeeded();

                var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
                if (exception is not null)
                {
                    line += Environment.NewLine + exception;
                }

                File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine);
            }
        }
        catch
        {
            // Логирование не должно приводить к падению приложения.
        }
    }

    private static void RotateIfNeeded()
    {
        var file = new FileInfo(AppPaths.LogFile);
        if (!file.Exists || file.Length < MaxLogSizeBytes)
        {
            return;
        }

        var previous = AppPaths.LogFile + ".old";
        File.Delete(previous);
        File.Move(AppPaths.LogFile, previous);
    }
}
