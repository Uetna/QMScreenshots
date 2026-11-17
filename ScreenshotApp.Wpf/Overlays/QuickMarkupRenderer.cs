using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Рендер визуального слоя разметки в <see cref="CapturedImage"/> (BGRA без премультипликации).
/// </summary>
public static class QuickMarkupRenderer
{
    /// <summary>
    /// Рендерит <paramref name="visual"/> в физические пиксели. DPI задаёт масштаб DIP → пиксель.
    /// </summary>
    public static CapturedImage RenderToCapturedImage(
        Visual visual,
        int pixelWidth,
        int pixelHeight,
        double dpiX,
        double dpiY)
    {
        ArgumentNullException.ThrowIfNull(visual);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixelHeight);

        var dpiXValue = dpiX <= 0 ? 96.0 : dpiX;
        var dpiYValue = dpiY <= 0 ? 96.0 : dpiY;

        var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, dpiXValue, dpiYValue, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();

        var stride = pixelWidth * 4;
        var premultiplied = new byte[stride * pixelHeight];
        bitmap.CopyPixels(premultiplied, stride, 0);

        var pixels = UnPremultiply(premultiplied);

        return new CapturedImage(
            pixelWidth,
            pixelHeight,
            (int)Math.Round(dpiXValue),
            (int)Math.Round(dpiYValue),
            pixels,
            hasTransparency: true);
    }

    /// <summary>
    /// Преобразует Pbgra32 (премультиплицированный) в Bgra32. WPF отдаёт буфер кадров
    /// в премультиплицированном виде, а <see cref="CapturedImage"/> хранит обычные BGRA.
    /// </summary>
    internal static byte[] UnPremultiply(byte[] premultiplied)
    {
        var pixels = new byte[premultiplied.Length];

        for (var offset = 0; offset < premultiplied.Length; offset += 4)
        {
            var alpha = premultiplied[offset + 3];
            if (alpha == 0)
            {
                continue;
            }

            if (alpha == 255)
            {
                pixels[offset + 0] = premultiplied[offset + 0];
                pixels[offset + 1] = premultiplied[offset + 1];
                pixels[offset + 2] = premultiplied[offset + 2];
                pixels[offset + 3] = 255;
                continue;
            }

            pixels[offset + 0] = UnPremultiplyChannel(premultiplied[offset + 0], alpha);
            pixels[offset + 1] = UnPremultiplyChannel(premultiplied[offset + 1], alpha);
            pixels[offset + 2] = UnPremultiplyChannel(premultiplied[offset + 2], alpha);
            pixels[offset + 3] = alpha;
        }

        return pixels;
    }

    private static byte UnPremultiplyChannel(byte value, byte alpha)
    {
        var result = (value * 255 + alpha / 2) / alpha;
        return (byte)Math.Clamp(result, 0, 255);
    }
}
