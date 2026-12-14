using System.Drawing;
using System.IO;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Settings;
using Xunit;

namespace ScreenshotApp.Core.Tests;

public sealed class ScreenshotExporterTests
{
    private static CapturedImage CreateImage(int width = 32, int height = 16, int dpi = 120)
    {
        var pixels = new byte[width * height * 4];

        for (var index = 0; index < pixels.Length; index += 4)
        {
            pixels[index] = 30;
            pixels[index + 1] = 120;
            pixels[index + 2] = 210;
            pixels[index + 3] = 255;
        }

        return new CapturedImage(width, height, dpi, dpi, pixels);
    }

    [Fact]
    public void EncodePng_ProducesReadableImageWithDpi()
    {
        var exporter = new ScreenshotExporter();
        var bytes = exporter.Encode(CreateImage(), ScreenshotFormat.Png, 100);

        using var stream = new MemoryStream(bytes);
        using var bitmap = new Bitmap(stream);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(16, bitmap.Height);
        Assert.InRange(bitmap.HorizontalResolution, 119.0f, 121.0f);
    }

    [Fact]
    public void EncodeJpeg_ProducesReadableImage()
    {
        var exporter = new ScreenshotExporter();
        var bytes = exporter.Encode(CreateImage(), ScreenshotFormat.Jpeg, 60);

        using var stream = new MemoryStream(bytes);
        using var bitmap = new Bitmap(stream);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(16, bitmap.Height);
    }

    [Fact]
    public void GetExtension_ReturnsExpectedExtension()
    {
        var exporter = new ScreenshotExporter();

        Assert.Equal(".png", exporter.GetExtension(ScreenshotFormat.Png));
        Assert.Equal(".jpg", exporter.GetExtension(ScreenshotFormat.Jpeg));
    }

    [Fact]
    public void Save_OverwritesExistingFileAndLeavesNoTempFiles()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("shot.png");
        var exporter = new ScreenshotExporter();

        exporter.Save(CreateImage(32, 16), path, ScreenshotFormat.Png, 100);
        exporter.Save(CreateImage(16, 8), path, ScreenshotFormat.Png, 100);

        Assert.True(File.Exists(path));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));

        using var bitmap = new Bitmap(path);
        Assert.Equal(16, bitmap.Width);
        Assert.Equal(8, bitmap.Height);
    }

    [Fact]
    public void Save_WritesFile()
    {
        using var temp = new TempDirectory();
        var path = temp.Combine("shot.png");
        var exporter = new ScreenshotExporter();

        exporter.Save(CreateImage(), path, ScreenshotFormat.Png, 100);

        Assert.True(File.Exists(path));
        Assert.True(new FileInfo(path).Length > 0);
    }

    [Fact]
    public void SaveNew_TransparentJpeg_DoesNotReplaceExistingPng()
    {
        using var directory = new TempDirectory();
        var existing = directory.Combine("test.png");
        File.WriteAllText(existing, "original");
        var image = new CapturedImage(2, 2, 96, 96, new byte[16], hasTransparency: true);
        var saved = new ScreenshotExporter().SaveNew(image, directory.Path, "test", ScreenshotFormat.Jpeg, 90);

        Assert.Equal(directory.Combine("test-1.png"), saved);
        Assert.Equal("original", File.ReadAllText(existing));
        using var bitmap = new Bitmap(saved);
        Assert.Equal(0, bitmap.GetPixel(0, 0).A);
    }
}
