using ScreenshotApp.Core.Capture;

namespace ScreenshotApp.Core.Imaging;

/// <summary>
/// Обрезка снимка по прямоугольнику в физических пикселях.
/// </summary>
public static class BitmapCropper
{
    public static CapturedImage Crop(CapturedImage source, PixelRect rect)
    {
        ArgumentNullException.ThrowIfNull(source);

        var clamped = rect.Intersect(new PixelRect(0, 0, source.Width, source.Height));
        if (clamped.IsEmpty)
        {
            throw new ArgumentException("Область обрезки не пересекается с изображением.", nameof(rect));
        }

        var target = new byte[checked(clamped.Width * clamped.Height * 4)];

        for (var row = 0; row < clamped.Height; row++)
        {
            var sourceOffset = ((clamped.Y + row) * source.Width + clamped.X) * 4;
            var targetOffset = row * clamped.Width * 4;
            Buffer.BlockCopy(source.Pixels, sourceOffset, target, targetOffset, clamped.Width * 4);
        }

        return new CapturedImage(
            clamped.Width,
            clamped.Height,
            source.DpiX,
            source.DpiY,
            target,
            source.HasTransparency);
    }
}
