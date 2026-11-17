namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Захват статичного снимка монитора или окна в физических пикселях.
/// </summary>
public interface IScreenCaptureService
{
    bool IsSupported { get; }

    Task<CapturedImage> CaptureMonitorAsync(MonitorInfo monitor, CancellationToken cancellationToken = default);

    Task<CapturedImage> CaptureWindowAsync(IntPtr windowHandle, CancellationToken cancellationToken = default);
}
