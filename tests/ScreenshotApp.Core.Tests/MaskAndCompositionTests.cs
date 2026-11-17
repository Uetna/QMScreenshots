using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class BitmapMaskerTests
{
    [Fact]
    public void ApplyMask_KeepsInsidePolygonAndClearsOutside()
    {
        var source = CreateSolid(4, 4, 10, 20, 30, 255);
        var polygon = new[]
        {
            new PixelPoint(0, 0),
            new PixelPoint(2, 0),
            new PixelPoint(2, 4),
            new PixelPoint(0, 4),
        };

        var masked = BitmapMasker.ApplyMask(source, polygon);

        Assert.True(masked.HasTransparency);
        Assert.Equal(255, AlphaAt(masked, 0, 0));
        Assert.Equal(255, AlphaAt(masked, 1, 3));
        Assert.Equal(0, AlphaAt(masked, 2, 0));
        Assert.Equal(0, AlphaAt(masked, 3, 3));

        // Вне контура RGB тоже обнуляется.
        Assert.Equal(0, masked.Pixels[(0 * 4 + 3) * 4]);
    }

    [Fact]
    public void ApplyMask_HandlesConcavePolygon()
    {
        var source = CreateSolid(6, 6, 200, 100, 50, 255);
        var polygon = new[]
        {
            new PixelPoint(0, 0),
            new PixelPoint(6, 0),
            new PixelPoint(6, 2),
            new PixelPoint(2, 2),
            new PixelPoint(2, 6),
            new PixelPoint(0, 6),
        };

        var masked = BitmapMasker.ApplyMask(source, polygon);

        Assert.Equal(255, AlphaAt(masked, 5, 0));
        Assert.Equal(255, AlphaAt(masked, 0, 5));
        Assert.Equal(0, AlphaAt(masked, 5, 5));
        Assert.Equal(0, AlphaAt(masked, 4, 4));
    }

    [Fact]
    public void ApplyMask_UsesEvenOddForSelfIntersection()
    {
        // «Песочные часы»: центральная полоса пересекается дважды и остаётся прозрачной.
        var source = CreateSolid(8, 8, 1, 2, 3, 255);
        var polygon = new[]
        {
            new PixelPoint(0, 0),
            new PixelPoint(7, 7),
            new PixelPoint(0, 7),
            new PixelPoint(7, 0),
        };

        var masked = BitmapMasker.ApplyMask(source, polygon);

        Assert.Equal(255, AlphaAt(masked, 0, 0));
        Assert.Equal(0, AlphaAt(masked, 7, 0));
        Assert.Equal(0, AlphaAt(masked, 3, 3));
        Assert.Equal(0, AlphaAt(masked, 7, 4));
    }

    [Fact]
    public void ApplyMask_RequiresTriangle()
    {
        var source = CreateSolid(2, 2, 0, 0, 0, 255);

        Assert.Throws<ArgumentException>(() => BitmapMasker.ApplyMask(source, new[] { new PixelPoint(0, 0) }));
    }

    private static int AlphaAt(CapturedImage image, int x, int y) =>
        image.Pixels[(y * image.Width + x) * 4 + 3];

    private static CapturedImage CreateSolid(int width, int height, byte blue, byte green, byte red, byte alpha)
    {
        var pixels = new byte[width * height * 4];
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset + 0] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = alpha;
        }

        return new CapturedImage(width, height, 96, 96, pixels);
    }
}

public sealed class MaskCropperTests
{
    [Fact]
    public void Crop_PropagatesTransparencyFlag()
    {
        var source = new CapturedImage(2, 2, 96, 96, new byte[2 * 2 * 4], hasTransparency: true);
        var cropped = BitmapCropper.Crop(source, new PixelRect(0, 0, 1, 1));

        Assert.True(cropped.HasTransparency);
    }
}

public sealed class ImageCompositorTests
{
    [Fact]
    public void Composite_OpaqueOverlayReplacesPixels()
    {
        var background = CreateSolid(2, 2, 0, 0, 0, 255);
        var overlay = CreateSolid(1, 1, 30, 60, 90, 255);

        var result = ImageCompositor.Composite(background, overlay, 1, 1);

        var offset = (1 * 2 + 1) * 4;
        Assert.Equal(30, result.Pixels[offset]);
        Assert.Equal(60, result.Pixels[offset + 1]);
        Assert.Equal(90, result.Pixels[offset + 2]);
        Assert.Equal(0, result.Pixels[0]);
    }

    [Fact]
    public void Composite_TransparentOverlayKeepsBackground()
    {
        var background = CreateSolid(1, 1, 5, 6, 7, 255);
        var overlay = CreateSolid(1, 1, 200, 200, 200, 0);

        var result = ImageCompositor.Composite(background, overlay, 0, 0);

        Assert.Equal(5, result.Pixels[0]);
        Assert.Equal(255, result.Pixels[3]);
    }

    [Fact]
    public void Composite_HalfTransparentOverlayBlendsChannels()
    {
        var background = CreateSolid(1, 1, 0, 0, 0, 255);
        var overlay = CreateSolid(1, 1, 255, 255, 255, 128);

        var result = ImageCompositor.Composite(background, overlay, 0, 0);

        Assert.Equal(255, result.Pixels[3]);
        Assert.InRange(result.Pixels[0], 127, 129);
        Assert.InRange(result.Pixels[1], 127, 129);
        Assert.InRange(result.Pixels[2], 127, 129);
    }

    [Fact]
    public void Composite_ClipsOverlayAtEdges()
    {
        var background = CreateSolid(2, 1, 0, 0, 0, 255);
        var overlay = CreateSolid(2, 2, 255, 255, 255, 255);

        var result = ImageCompositor.Composite(background, overlay, -1, 0);

        Assert.Equal(255, result.Pixels[0]);
        Assert.Equal(0, result.Pixels[4]);
    }

    [Fact]
    public void Composite_KeepsTransparencyOfFreeformBackground()
    {
        var background = CreateSolid(2, 2, 10, 20, 30, 0, hasTransparency: true);
        var overlay = CreateSolid(2, 2, 255, 0, 0, 255);

        var result = ImageCompositor.Composite(background, overlay, 0, 0);

        Assert.True(result.HasTransparency);
    }

    private static CapturedImage CreateSolid(
        int width,
        int height,
        byte blue,
        byte green,
        byte red,
        byte alpha,
        bool hasTransparency = false)
    {
        var pixels = new byte[width * height * 4];
        for (var offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset + 0] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = alpha;
        }

        return new CapturedImage(width, height, 96, 96, pixels, hasTransparency);
    }
}
