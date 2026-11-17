using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Core.Imaging;

/// <summary>
/// Накладывает полупрозрачный слой (быстрая разметка) на снимок.
/// Оба изображения хранят BGRA без премультипликации.
/// </summary>
public static class ImageCompositor
{
    /// <summary>
    /// Source-over композитинг: <paramref name="overlay"/> накладывается на
    /// <paramref name="background"/> со смещением в пикселях.
    /// </summary>
    public static CapturedImage Composite(CapturedImage background, CapturedImage overlay, int offsetX, int offsetY)
    {
        ArgumentNullException.ThrowIfNull(background);
        ArgumentNullException.ThrowIfNull(overlay);

        var width = background.Width;
        var height = background.Height;
        var target = new byte[background.Pixels.Length];
        Buffer.BlockCopy(background.Pixels, 0, target, 0, target.Length);

        var startX = Math.Max(0, offsetX);
        var startY = Math.Max(0, offsetY);
        var endX = Math.Min(width, offsetX + overlay.Width);
        var endY = Math.Min(height, offsetY + overlay.Height);

        for (var y = startY; y < endY; y++)
        {
            var overlayRow = y - offsetY;

            for (var x = startX; x < endX; x++)
            {
                var overlayOffset = (overlayRow * overlay.Width + (x - offsetX)) * 4;
                var alphaSource = overlay.Pixels[overlayOffset + 3];
                if (alphaSource == 0)
                {
                    continue;
                }

                var targetOffset = (y * width + x) * 4;

                if (alphaSource == 255)
                {
                    target[targetOffset + 0] = overlay.Pixels[overlayOffset + 0];
                    target[targetOffset + 1] = overlay.Pixels[overlayOffset + 1];
                    target[targetOffset + 2] = overlay.Pixels[overlayOffset + 2];
                    target[targetOffset + 3] = 255;
                    continue;
                }

                BlendPixel(overlay.Pixels, overlayOffset, alphaSource, target, targetOffset);
            }
        }

        return new CapturedImage(
            width,
            height,
            background.DpiX,
            background.DpiY,
            target,
            background.HasTransparency);
    }

    private static void BlendPixel(byte[] source, int sourceOffset, int alphaSource, byte[] target, int targetOffset)
    {
        var alphaDestination = target[targetOffset + 3];
        var inverse = 255 - alphaSource;
        var alphaOut = alphaSource + alphaDestination * inverse / 255.0;

        if (alphaOut <= 0)
        {
            target[targetOffset + 0] = 0;
            target[targetOffset + 1] = 0;
            target[targetOffset + 2] = 0;
            target[targetOffset + 3] = 0;
            return;
        }

        for (var channel = 0; channel < 3; channel++)
        {
            var value = (source[sourceOffset + channel] * alphaSource
                + target[targetOffset + channel] * alphaDestination * inverse / 255.0) / alphaOut;

            target[targetOffset + channel] = (byte)Math.Clamp(Math.Round(value), 0, 255);
        }

        target[targetOffset + 3] = (byte)Math.Clamp(Math.Round(alphaOut), 0, 255);
    }
}
