namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Инструмент быстрой разметки в оверлее.
/// </summary>
public enum QuickMarkupTool
{
    None,
    Pen,
    Highlighter,
    Shape,
    Eraser,
}

/// <summary>
/// Вид фигуры быстрой разметки.
/// </summary>
public enum ShapeKind
{
    Rectangle,
    Ellipse,
    Arrow,
}
