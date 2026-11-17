namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Точка в физических пикселях экрана.
/// </summary>
public readonly record struct PixelPoint(int X, int Y)
{
    public override string ToString() => $"({X},{Y})";
}
