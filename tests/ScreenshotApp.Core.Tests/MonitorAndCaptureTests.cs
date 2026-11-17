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
}
