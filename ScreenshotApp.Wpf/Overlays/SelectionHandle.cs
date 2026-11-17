namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Маркер выделения, за который пользователь тянет мышью.
/// </summary>
public enum SelectionHandle
{
    None,
    Move,
    Left,
    Top,
    Right,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}
