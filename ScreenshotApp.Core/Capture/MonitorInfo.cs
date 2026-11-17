namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Описание монитора: координаты и размеры указаны в физических пикселях.
/// </summary>
public sealed record MonitorInfo(
    IntPtr Handle,
    string DeviceName,
    PixelRect Bounds,
    int DpiX,
    int DpiY,
    bool IsPrimary)
{
    public double ScaleX => DpiX / 96.0;

    public double ScaleY => DpiY / 96.0;

    public override string ToString() =>
        $"{DeviceName}: {Bounds}, DPI {DpiX}×{DpiY} ({(int)Math.Round(ScaleX * 100)}%){(IsPrimary ? ", основной" : string.Empty)}";
}
