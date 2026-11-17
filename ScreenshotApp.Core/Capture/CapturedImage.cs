namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Снимок экрана в физических пикселях. Пиксели хранятся в формате BGRA (32 бита на пиксель).
/// </summary>
public sealed class CapturedImage
{
    public CapturedImage(int width, int height, int dpiX, int dpiY, byte[] pixels, bool hasTransparency = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        var expected = checked(width * height * 4);
        if (pixels.Length != expected)
        {
            throw new ArgumentException($"Ожидалось {expected} байт пиксельных данных, получено {pixels.Length}.", nameof(pixels));
        }

        Width = width;
        Height = height;
        DpiX = dpiX <= 0 ? 96 : dpiX;
        DpiY = dpiY <= 0 ? 96 : dpiY;
        Pixels = pixels;
        HasTransparency = hasTransparency;
    }

    public int Width { get; }

    public int Height { get; }

    public int DpiX { get; }

    public int DpiY { get; }

    public byte[] Pixels { get; }

    /// <summary>
    /// Признак наличия прозрачных пикселей: такой снимок нельзя сохранять в JPEG.
    /// </summary>
    public bool HasTransparency { get; }

    public int Stride => Width * 4;

    public override string ToString() => $"{Width}×{Height} px, DPI {DpiX}×{DpiY}";
}
