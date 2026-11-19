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

    /// <summary>Последний использованный инструмент быстрой разметки (имя значения перечисления).</summary>
    public string MarkupTool { get; set; } = "Rectangle";

    /// <summary>Последний выбранный цвет разметки в формате #AARRGGBB.</summary>
    public string MarkupColor { get; set; } = "#FFEF4444";

    /// <summary>Последняя выбранная толщина разметки, 1–24.</summary>
    public int MarkupThickness { get; set; } = 3;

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

        if (string.IsNullOrWhiteSpace(MarkupTool))
        {
            MarkupTool = "Rectangle";
        }

        if (!IsHexColor(MarkupColor))
        {
            MarkupColor = "#FFEF4444";
        }

        MarkupThickness = Math.Clamp(MarkupThickness, 1, 24);

        return this;
    }

    /// <summary>Проверяет строку цвета вида #RRGGBB или #AARRGGBB.</summary>
    private static bool IsHexColor(string? value)
    {
        if (value is null || value.Length is not (7 or 9) || value[0] != '#')
        {
            return false;
        }

        for (var i = 1; i < value.Length; i++)
        {
            if (!Uri.IsHexDigit(value[i]))
            {
                return false;
            }
        }

        return true;
    }
}
