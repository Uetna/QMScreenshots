using Naming = ScreenshotApp.Core.Naming;

namespace ScreenshotApp.Core.Settings;

/// <summary>
/// Пользовательские настройки приложения. Хранятся только локально.
/// </summary>
public sealed class AppSettings
{
    public string SaveFolder { get; set; } = AppPaths.DefaultScreenshotFolder;

    public ScreenshotFormat Format { get; set; } = ScreenshotFormat.Png;

    public int JpegQuality { get; set; } = 92;

    public string FileNameTemplate { get; set; } = Naming.FileNameTemplate.DefaultTemplate;

    public string HotkeyRegion { get; set; } = "Ctrl+Shift+S";

    public string HotkeyWindow { get; set; } = "Ctrl+Shift+A";

    public int HistoryLimit { get; set; } = 100;

    public bool CopyToClipboardAfterCapture { get; set; } = true;

    public bool OpenEditorAfterCapture { get; set; } = true;

    public AppSettings Normalize()
    {
        if (string.IsNullOrWhiteSpace(SaveFolder))
        {
            SaveFolder = AppPaths.DefaultScreenshotFolder;
        }

        JpegQuality = Math.Clamp(JpegQuality, 1, 100);
        HistoryLimit = Math.Clamp(HistoryLimit, 10, 500);

        if (string.IsNullOrWhiteSpace(FileNameTemplate))
        {
            FileNameTemplate = Naming.FileNameTemplate.DefaultTemplate;
        }

        if (string.IsNullOrWhiteSpace(HotkeyRegion))
        {
            HotkeyRegion = "Ctrl+Shift+S";
        }

        if (string.IsNullOrWhiteSpace(HotkeyWindow))
        {
            HotkeyWindow = "Ctrl+Shift+A";
        }

        return this;
    }
}
