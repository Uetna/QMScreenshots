using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Core.Imaging;

/// <summary>
/// Размывает указанные прямоугольные области снимка (инструмент «Размытие»).
/// RGB-каналы обрабатываются разделимым box-блюром, альфа-канал не меняется.
/// </summary>
public static class ImageBlurrer
{
    public const int DefaultRadius = 12;
    public const int MaxRadius = 64;

    /// <summary>
    /// Возвращает копию снимка с размытыми областями. Области заданы в пикселях снимка.
    /// </summary>
    public static CapturedImage Blur(
        CapturedImage source,
        IReadOnlyList<PixelRect> regions,
        int radius = DefaultRadius)
    {
        ArgumentNullException.ThrowIfNull(source);

        if (regions is null || regions.Count == 0)
        {
            return source;
        }

        radius = Math.Clamp(radius, 1, MaxRadius);

        var width = source.Width;
        var height = source.Height;
        var target = new byte[source.Pixels.Length];
        Buffer.BlockCopy(source.Pixels, 0, target, 0, target.Length);

        var bounds = new PixelRect(0, 0, width, height);

        foreach (var region in regions)
        {
            var area = region.Intersect(bounds);
            if (area.Width <= 0 || area.Height <= 0)
            {
                continue;
            }

            BlurArea(source.Pixels, target, width, height, area, radius);
        }

        return new CapturedImage(width, height, source.DpiX, source.DpiY, target, source.HasTransparency);
    }

    private static void BlurArea(
        byte[] source,
        byte[] target,
        int imageWidth,
        int imageHeight,
        PixelRect area,
        int radius)
    {
        var left = Math.Max(0, area.X - radius);
        var top = Math.Max(0, area.Y - radius);
        var right = Math.Min(imageWidth, area.Right + radius);
        var bottom = Math.Min(imageHeight, area.Bottom + radius);

        var paddedWidth = right - left;
        var paddedHeight = bottom - top;

        if (paddedWidth <= 0 || paddedHeight <= 0)
        {
            return;
        }

        var horizontal = new byte[paddedWidth * paddedHeight * 4];
        BlurHorizontal(source, horizontal, imageWidth, left, top, paddedWidth, paddedHeight, radius);

        var vertical = new byte[horizontal.Length];
        BlurVertical(horizontal, vertical, paddedWidth, paddedHeight, radius);

        for (var y = area.Y; y < area.Bottom; y++)
        {
            var rowOffset = (y - top) * paddedWidth * 4;
            var targetOffset = (y * imageWidth + area.X) * 4;

            for (var x = area.X; x < area.Right; x++)
            {
                var sourceOffset = rowOffset + (x - left) * 4;
                target[targetOffset + 0] = vertical[sourceOffset + 0];
                target[targetOffset + 1] = vertical[sourceOffset + 1];
                target[targetOffset + 2] = vertical[sourceOffset + 2];
                targetOffset += 4;
            }
        }
    }

    private static void BlurHorizontal(
        byte[] source,
        byte[] target,
        int sourceWidth,
        int left,
        int top,
        int width,
        int height,
        int radius)
    {
        var window = radius * 2 + 1;

        for (var row = 0; row < height; row++)
        {
            var sourceRow = ((top + row) * sourceWidth + left) * 4;
            var targetRow = row * width * 4;

            for (var channel = 0; channel < 3; channel++)
            {
                var sum = 0;

                for (var offset = -radius; offset <= radius; offset++)
                {
                    sum += source[sourceRow + Clamp(offset, 0, width - 1) * 4 + channel];
                }

                for (var column = 0; column < width; column++)
                {
                    target[targetRow + column * 4 + channel] = (byte)(sum / window);

                    var remove = Clamp(column - radius, 0, width - 1);
                    var add = Clamp(column + radius + 1, 0, width - 1);
                    sum -= source[sourceRow + remove * 4 + channel];
                    sum += source[sourceRow + add * 4 + channel];
                }
            }

            for (var column = 0; column < width; column++)
            {
                target[targetRow + column * 4 + 3] = source[sourceRow + column * 4 + 3];
            }
        }
    }

    private static void BlurVertical(
        byte[] source,
        byte[] target,
        int width,
        int height,
        int radius)
    {
        var window = radius * 2 + 1;

        for (var column = 0; column < width; column++)
        {
            for (var channel = 0; channel < 3; channel++)
            {
                var sum = 0;

                for (var offset = -radius; offset <= radius; offset++)
                {
                    sum += source[(Clamp(offset, 0, height - 1) * width + column) * 4 + channel];
                }

                for (var row = 0; row < height; row++)
                {
                    target[(row * width + column) * 4 + channel] = (byte)(sum / window);

                    var remove = Clamp(row - radius, 0, height - 1);
                    var add = Clamp(row + radius + 1, 0, height - 1);
                    sum -= source[(remove * width + column) * 4 + channel];
                    sum += source[(add * width + column) * 4 + channel];
                }
            }

            for (var row = 0; row < height; row++)
            {
                target[(row * width + column) * 4 + 3] = source[(row * width + column) * 4 + 3];
            }
        }
    }

    private static int Clamp(int value, int minimum, int maximum) =>
        value < minimum ? minimum : value > maximum ? maximum : value;
}
