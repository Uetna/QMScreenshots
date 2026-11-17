using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class PixelRectTests
{
    [Fact]
    public void FromEdges_NormalizesReversedCoordinates()
    {
        var rect = PixelRect.FromEdges(100, 200, 40, 150);

        Assert.Equal(new PixelRect(40, 150, 60, 50), rect);
    }

    [Fact]
    public void Intersect_ReturnsOverlappingArea()
    {
        var rect = new PixelRect(0, 0, 100, 100).Intersect(new PixelRect(50, 50, 100, 100));

        Assert.Equal(new PixelRect(50, 50, 50, 50), rect);
    }

    [Fact]
    public void Intersect_ReturnsEmptyWhenDisjoint()
    {
        var rect = new PixelRect(0, 0, 10, 10).Intersect(new PixelRect(20, 20, 5, 5));

        Assert.True(rect.IsEmpty);
    }

    [Fact]
    public void Offset_ShiftsCoordinates()
    {
        var rect = new PixelRect(10, 20, 30, 40).Offset(-5, 7);

        Assert.Equal(new PixelRect(5, 27, 30, 40), rect);
    }

    [Fact]
    public void Contains_ChecksHalfOpenBounds()
    {
        var rect = new PixelRect(0, 0, 10, 10);

        Assert.True(rect.Contains(0, 0));
        Assert.True(rect.Contains(9, 9));
        Assert.False(rect.Contains(10, 10));
    }
}

public sealed class BitmapCropperTests
{
    [Fact]
    public void Crop_ExtractsPhysicalPixels()
    {
        const int width = 4;
        const int height = 4;
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                pixels[offset] = (byte)(x + 10 * y);
                pixels[offset + 1] = (byte)(x);
                pixels[offset + 2] = (byte)(y);
                pixels[offset + 3] = 255;
            }
        }

        var source = new CapturedImage(width, height, 120, 120, pixels);
        var cropped = BitmapCropper.Crop(source, new PixelRect(1, 1, 2, 2));

        Assert.Equal(2, cropped.Width);
        Assert.Equal(2, cropped.Height);

        // Верхний левый пиксель исходника (1,1) имел R = 11.
        Assert.Equal(11, cropped.Pixels[0]);
        Assert.Equal(1, cropped.Pixels[1]);
        Assert.Equal(1, cropped.Pixels[2]);
        Assert.Equal(21, cropped.Pixels[8]);
    }

    [Fact]
    public void Crop_ClampsToImageBounds()
    {
        var source = new CapturedImage(4, 4, 96, 96, new byte[4 * 4 * 4]);
        var cropped = BitmapCropper.Crop(source, new PixelRect(2, 2, 100, 100));

        Assert.Equal(2, cropped.Width);
        Assert.Equal(2, cropped.Height);
    }

    [Fact]
    public void Crop_ThrowsWhenOutsideImage()
    {
        var source = new CapturedImage(4, 4, 96, 96, new byte[4 * 4 * 4]);

        Assert.Throws<ArgumentException>(() => BitmapCropper.Crop(source, new PixelRect(10, 10, 5, 5)));
    }

    [Fact]
    public void CapturedImage_RejectsWrongBufferSize()
    {
        Assert.Throws<ArgumentException>(() => new CapturedImage(2, 2, 96, 96, new byte[10]));
    }
}
