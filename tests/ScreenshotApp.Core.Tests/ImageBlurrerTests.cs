using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class ImageBlurrerTests
{
    [Fact]
    public void Blur_UniformRegionKeepsPixels()
    {
        var source = CreateSolid(8, 8, 40, 80, 120, 255);
        var blurred = ImageBlurrer.Blur(source, new[] { new PixelRect(2, 2, 4, 4) });

        for (var offset = 0; offset < blurred.Pixels.Length; offset += 4)
        {
            Assert.Equal(40, blurred.Pixels[offset + 0]);
            Assert.Equal(80, blurred.Pixels[offset + 1]);
            Assert.Equal(120, blurred.Pixels[offset + 2]);
            Assert.Equal(255, blurred.Pixels[offset + 3]);
        }
    }

    [Fact]
    public void Blur_SmoothsBoundaryInsideRegionAndKeepsOutsideUntouched()
    {
        // Левая половина чёрная, правая — белая.
        var source = CreateSplit(20, 20, 10);
        var blurred = ImageBlurrer.Blur(source, new[] { new PixelRect(8, 8, 4, 4) }, radius: 2);

        // На границе появляются промежуточные значения.
        var left = ChannelAt(blurred, 9, 9, 0);
        var right = ChannelAt(blurred, 10, 9, 0);

        Assert.InRange(left, 20, 235);
        Assert.InRange(right, 20, 235);
        Assert.True(left < right);

        // Вне области пиксели не меняются.
        Assert.Equal(0, ChannelAt(blurred, 2, 2, 0));
        Assert.Equal(255, ChannelAt(blurred, 18, 18, 0));

        // Вертикальный градиент не появился: столбцы вдали от края области однородны.
        Assert.Equal(0, ChannelAt(blurred, 0, 10, 0));
    }

    [Fact]
    public void Blur_PreservesAlphaAndTransparencyFlag()
    {
        var source = CreateSolid(6, 6, 10, 20, 30, 90, hasTransparency: true);
        var blurred = ImageBlurrer.Blur(source, new[] { new PixelRect(1, 1, 3, 3) });

        Assert.True(blurred.HasTransparency);

        for (var offset = 3; offset < blurred.Pixels.Length; offset += 4)
        {
            Assert.Equal(90, blurred.Pixels[offset]);
        }
    }

    [Fact]
    public void Blur_ClipsRegionAtImageEdge()
    {
        var source = CreateSplit(10, 10, 5);
        var blurred = ImageBlurrer.Blur(source, new[] { new PixelRect(-4, -4, 9, 9) }, radius: 3);

        Assert.Equal(source.Width, blurred.Width);
        Assert.Equal(source.Height, blurred.Height);
        Assert.InRange(ChannelAt(blurred, 4, 4, 0), 1, 254);
    }

    [Fact]
    public void Blur_WithoutRegionsReturnsSource()
    {
        var source = CreateSolid(4, 4, 1, 2, 3, 255);

        Assert.Same(source, ImageBlurrer.Blur(source, Array.Empty<PixelRect>()));
    }

    private static int ChannelAt(CapturedImage image, int x, int y, int channel) =>
        image.Pixels[(y * image.Width + x) * 4 + channel];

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

    private static CapturedImage CreateSplit(int width, int height, int splitX)
    {
        var pixels = new byte[width * height * 4];

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var offset = (y * width + x) * 4;
                var value = x < splitX ? (byte)0 : (byte)255;
                pixels[offset + 0] = value;
                pixels[offset + 1] = value;
                pixels[offset + 2] = value;
                pixels[offset + 3] = 255;
            }
        }

        return new CapturedImage(width, height, 96, 96, pixels);
    }
}
