using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Результат выбора области: монитор, прямоугольник в физических пикселях виртуального экрана,
/// действие захвата, контур произвольной формы, готовая разметка и области размытия.
/// </summary>
public sealed record RegionSelectionResult(
    MonitorInfo Monitor,
    PixelRect Region,
    bool IsWindowSnap,
    IntPtr WindowHandle = default,
    CaptureAction Action = CaptureAction.Capture,
    IReadOnlyList<PixelPoint>? FreeformPolygon = null,
    CapturedImage? MarkupOverlay = null,
    IReadOnlyList<PixelRect>? BlurRegions = null);
