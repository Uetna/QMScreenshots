namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Инструмент быстрой разметки в оверлее.
/// </summary>
public enum QuickMarkupTool
{
    None,
    Line,
    Rectangle,
    Ellipse,
    Arrow,
    Number,
    Pen,
    Highlighter,
    Eraser,
    Text,
    Blur,
}

/// <summary>
/// Тип элемента разметки (нужен для выбора и управляющих ручек).
/// </summary>
internal enum MarkupItemKind
{
    Line,
    Rectangle,
    Ellipse,
    Arrow,
    Number,
    Pen,
    Highlighter,
    Text,
    Blur,
}
