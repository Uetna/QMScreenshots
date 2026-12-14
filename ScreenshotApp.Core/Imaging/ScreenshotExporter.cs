using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Settings;
using DrawingEncoder = System.Drawing.Imaging.Encoder;

namespace ScreenshotApp.Core.Imaging;

/// <summary>
/// Кодирование снимка в PNG (без потерь) или JPEG с настраиваемым качеством.
/// </summary>
public sealed class ScreenshotExporter
{
    public string GetExtension(ScreenshotFormat format) => format == ScreenshotFormat.Jpeg ? ".jpg" : ".png";

    public byte[] Encode(CapturedImage image, ScreenshotFormat format, int jpegQuality)
    {
        ArgumentNullException.ThrowIfNull(image);

        using var bitmap = ToBitmap(image);
        using var stream = new MemoryStream();

        if (format == ScreenshotFormat.Jpeg)
        {
            SaveJpeg(bitmap, stream, Math.Clamp(jpegQuality, 1, 100));
        }
        else
        {
            bitmap.Save(stream, ImageFormat.Png);
        }

        return stream.ToArray();
    }

    public string SaveNew(CapturedImage image, string folder, string baseName, ScreenshotFormat format, int jpegQuality)
    {
        format = image.HasTransparency ? ScreenshotFormat.Png : format;
        var extension = GetExtension(format);
        var bytes = Encode(image, format, jpegQuality);
        for (var attempt = 0; ; attempt++)
        {
            var path = Naming.FileNameTemplate.GetUniqueFilePath(folder, baseName, extension);
            try
            {
                WriteAtomic(path, bytes, overwrite: false);
                return path;
            }
            catch (IOException) when (attempt < 5 && File.Exists(path))
            {
                // Другой процесс успел занять имя до переноса временного файла.
            }
        }
    }

    public void Save(CapturedImage image, string path, ScreenshotFormat format, int jpegQuality)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var bytes = Encode(image, format, jpegQuality);
        WriteAtomic(path, bytes);
    }

    /// <summary>
    /// Записывает файл через временную копию: прежний снимок не теряется при сбое записи.
    /// </summary>
    private static void WriteAtomic(string path, byte[] bytes, bool overwrite = true)
    {
        var directory = Path.GetDirectoryName(path);
        var tempPath = Path.Combine(
            string.IsNullOrEmpty(directory) ? "." : directory,
            Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");

        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, path, overwrite);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Временный файл будет очищен системой или при следующей записи.
            }
        }
    }

    private static Bitmap ToBitmap(CapturedImage image)
    {
        var bitmap = new Bitmap(image.Width, image.Height, PixelFormat.Format32bppArgb);

        try
        {
            var data = bitmap.LockBits(
                new Rectangle(0, 0, image.Width, image.Height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb);

            try
            {
                for (var row = 0; row < image.Height; row++)
                {
                    Marshal.Copy(
                        image.Pixels,
                        row * image.Stride,
                        IntPtr.Add(data.Scan0, row * data.Stride),
                        image.Stride);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            bitmap.SetResolution(image.DpiX, image.DpiY);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void SaveJpeg(Bitmap bitmap, Stream stream, int quality)
    {
        var codec = ImageCodecInfo.GetImageEncoders().FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid)
            ?? throw new InvalidOperationException("Кодек JPEG недоступен в системе.");

        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(DrawingEncoder.Quality, quality);
        bitmap.Save(stream, codec, parameters);
    }
}
