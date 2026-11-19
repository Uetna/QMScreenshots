using System.Windows.Media;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Преобразование последних использованных настроек быстрой разметки
/// между значениями панели оверлея и строковым представлением в настройках.
/// </summary>
internal static class MarkupDefaults
{
    public const QuickMarkupTool DefaultTool = QuickMarkupTool.Rectangle;

    public const double DefaultThickness = 3;

    public static readonly Color DefaultColor = Color.FromRgb(0xEF, 0x44, 0x44);

    /// <summary>Имя инструмента сохраняется как значение перечисления; неизвестное значение даёт «Прямоугольник».</summary>
    public static QuickMarkupTool ParseTool(string? text) =>
        Enum.TryParse<QuickMarkupTool>(text, ignoreCase: true, out var tool) && tool != QuickMarkupTool.None
            ? tool
            : DefaultTool;

    public static string FormatTool(QuickMarkupTool tool) => tool.ToString();

    /// <summary>Цвет хранится как #AARRGGBB; альфа сбрасывается — палитра непрозрачная.</summary>
    public static Color ParseColor(string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            try
            {
                if (ColorConverter.ConvertFromString(text) is Color color)
                {
                    return Color.FromRgb(color.R, color.G, color.B);
                }
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException)
            {
                // Некорректная строка цвета — используем цвет по умолчанию.
            }
        }

        return DefaultColor;
    }

    public static string FormatColor(Color color) => $"#FF{color.R:X2}{color.G:X2}{color.B:X2}";
}
