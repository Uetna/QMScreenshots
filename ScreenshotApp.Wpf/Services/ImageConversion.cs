using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Преобразование между доменным снимком (BGRA) и WPF-изображением.
/// </summary>
public static class ImageConversion
{
    public static BitmapSource ToBitmapSource(CapturedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        var bitmap = BitmapSource.Create(
            image.Width,
            image.Height,
            image.DpiX,
            image.DpiY,
            PixelFormats.Bgra32,
            null,
            image.Pixels,
            image.Stride);

        bitmap.Freeze();
        return bitmap;
    }

    public static CapturedImage ToCapturedImage(
        BitmapSource source,
        int dpiX = 96,
        int dpiY = 96,
        bool hasTransparency = false)
    {
        ArgumentNullException.ThrowIfNull(source);

        BitmapSource converted = source;
        if (source.Format != PixelFormats.Bgra32)
        {
            converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        }

        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[checked(stride * height)];
        converted.CopyPixels(pixels, stride, 0);

        return new CapturedImage(width, height, dpiX, dpiY, pixels, hasTransparency);
    }
}
