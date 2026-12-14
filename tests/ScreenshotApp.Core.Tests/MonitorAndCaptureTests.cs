using ScreenshotApp.Core.Capture;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class MonitorAndCaptureTests
{
    [Fact]
    public void Enumerate_ReturnsAtLeastOneMonitor()
    {
        var monitors = MonitorEnumerator.Enumerate();

        Assert.NotEmpty(monitors);
        Assert.All(monitors, monitor =>
        {
            Assert.False(monitor.Bounds.IsEmpty);
            Assert.True(monitor.DpiX > 0);
            Assert.True(monitor.DpiY > 0);
        });
    }

    [Fact]
    public void GetPrimary_ReturnsPrimaryMonitor()
    {
        var primary = MonitorEnumerator.GetPrimary();

        Assert.True(primary.IsPrimary);
    }

    [Fact]
    public void VirtualScreen_IsNotEmpty()
    {
        var bounds = MonitorEnumerator.GetVirtualScreenBounds();

        Assert.False(bounds.IsEmpty);
    }

    [Fact]
    public async Task CaptureWindow_WithZeroHandle_ThrowsCaptureException()
    {
        using var service = new WindowsGraphicsCaptureService();

        var exception = await Assert.ThrowsAsync<CaptureException>(() => service.CaptureWindowAsync(IntPtr.Zero));

        Assert.True(exception.Reason is CaptureFailureReason.WindowUnavailable or CaptureFailureReason.NotSupported);
    }

    [Fact]
    public async Task CaptureSessionManager_RejectsEmptyRegion()
    {
        using var service = new WindowsGraphicsCaptureService();
        var manager = new CaptureSessionManager(service);
        var monitor = MonitorEnumerator.GetPrimary();

        await Assert.ThrowsAsync<ArgumentException>(() => manager.CaptureRegionAsync(monitor, PixelRect.Empty));
        Assert.False(manager.IsBusy);
    }

    [Fact]
    public async Task Freeze_UsesOriginalPixelsAndVirtualCoordinates()
    {
        var source = new ChangingScreen();
        var manager = new CaptureSessionManager(source);
        var left = new MonitorInfo((IntPtr)1, "left", new PixelRect(-2, -1, 2, 1), 144, 144, false);
        var right = new MonitorInfo((IntPtr)2, "right", new PixelRect(0, 0, 2, 1), 96, 96, true);

        var frames = await manager.FreezeAsync(new[] { left, right });
        var region = new PixelRect(-1, -1, 1, 1);
        Assert.Equal(11, frames[0].Crop(region).Pixels[0]);
        Assert.Equal(11, frames[0].Crop(region).Pixels[0]);
        Assert.Equal(12, frames[1].Crop(new PixelRect(1, 0, 1, 1)).Pixels[0]);
        Assert.Equal(2, source.Reads);
        Assert.False(manager.IsBusy);
    }

    [Fact]
    public async Task Freeze_ReleasesSessionAfterCancellationOrResize()
    {
        var manager = new CaptureSessionManager(new ChangingScreen());
        var monitors = new[] { new MonitorInfo((IntPtr)1, "changed", new PixelRect(0, 0, 3, 1), 96, 96, true) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            manager.FreezeAsync(monitors, new CancellationToken(true)));
        Assert.False(manager.IsBusy);
        await Assert.ThrowsAsync<CaptureException>(() => manager.FreezeAsync(monitors));
        Assert.False(manager.IsBusy);
    }

    [Fact]
    public void WindowAt_UsesBoundsAndStackingOrder()
    {
        var left = new WindowInfo((IntPtr)1, "left", "test", new PixelRect(-10, 0, 10, 10), 1, true, false);
        var right = left with { Handle = (IntPtr)2, Bounds = new PixelRect(0, 0, 10, 10) };
        var windows = new[] { left, right, right with { Handle = (IntPtr)3 } };
        Assert.Same(right, WindowEnumerator.GetWindowAt(windows, 0, 5));
        Assert.Same(left, WindowEnumerator.GetWindowAt(windows, -1, 5));
        Assert.Null(WindowEnumerator.GetWindowAt(windows, 10, 5));
    }

    private sealed class ChangingScreen : IScreenCaptureService
    {
        public int Reads { get; private set; }
        public bool IsSupported => true;

        public Task<CapturedImage> CaptureMonitorAsync(MonitorInfo monitor, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Task.FromResult(new CapturedImage(2, 1, monitor.DpiX, monitor.DpiY,
                new byte[] { 0, 0, 0, 255, (byte)(10 + Reads), 0, 0, 255 }));
        }

        public Task<CapturedImage> CaptureWindowAsync(IntPtr windowHandle, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
