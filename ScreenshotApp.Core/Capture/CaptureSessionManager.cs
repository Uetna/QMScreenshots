using ScreenshotApp.Core.Imaging;

namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Управляет последовательностью захватов: исключает параллельные сессии,
/// выполняет обрезку области по физическим координатам.
/// </summary>
public sealed class CaptureSessionManager
{
    private readonly IScreenCaptureService _captureService;
    private int _busy;

    public CaptureSessionManager(IScreenCaptureService captureService)
    {
        _captureService = captureService ?? throw new ArgumentNullException(nameof(captureService));
    }

    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    /// <summary>
    /// Захватывает монитор и обрезает область. Координаты области — в физических пикселях
    /// виртуального рабочего стола.
    /// </summary>
    public async Task<CapturedImage> CaptureRegionAsync(
        MonitorInfo monitor,
        PixelRect region,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        if (region.IsEmpty)
        {
            throw new ArgumentException("Область захвата пуста.", nameof(region));
        }

        var localRegion = region.Offset(-monitor.Bounds.X, -monitor.Bounds.Y);
        if (localRegion.Intersect(new PixelRect(0, 0, monitor.Bounds.Width, monitor.Bounds.Height)).IsEmpty)
        {
            throw new ArgumentException("Область захвата находится за пределами монитора.", nameof(region));
        }

        EnsureNotBusy();

        try
        {
            var fullMonitor = await _captureService.CaptureMonitorAsync(monitor, cancellationToken).ConfigureAwait(false);
            return BitmapCropper.Crop(fullMonitor, localRegion);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public async Task<CapturedImage> CaptureWindowAsync(IntPtr windowHandle, CancellationToken cancellationToken = default)
    {
        EnsureNotBusy();

        try
        {
            return await _captureService.CaptureWindowAsync(windowHandle, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public async Task<CapturedImage> CaptureWholeMonitorAsync(MonitorInfo monitor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        EnsureNotBusy();

        try
        {
            return await _captureService.CaptureMonitorAsync(monitor, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    // Снимаем все мониторы до показа первого окна выбора. Контекст D3D общий.
    public async Task<IReadOnlyList<FrozenMonitor>> FreezeAsync(
        IEnumerable<MonitorInfo> monitors, CancellationToken cancellationToken = default)
    {
        EnsureNotBusy();
        try
        {
            var frames = new List<FrozenMonitor>();
            foreach (var monitor in monitors)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var image = await _captureService.CaptureMonitorAsync(monitor, cancellationToken).ConfigureAwait(false);
                if (image.Width != monitor.Bounds.Width || image.Height != monitor.Bounds.Height)
                {
                    throw new CaptureException(CaptureFailureReason.WindowUnavailable,
                        "Размер экрана изменился. Повторите захват.");
                }

                frames.Add(new FrozenMonitor(monitor, image));
            }

            return frames;
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void EnsureNotBusy()
    {
        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
        {
            throw new InvalidOperationException("Захват экрана уже выполняется.");
        }
    }
}

public sealed record FrozenMonitor(MonitorInfo Monitor, CapturedImage Image)
{
    public CapturedImage Crop(PixelRect region) =>
        BitmapCropper.Crop(Image, region.Offset(-Monitor.Bounds.X, -Monitor.Bounds.Y));
}
