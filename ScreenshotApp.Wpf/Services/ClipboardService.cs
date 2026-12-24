using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Settings;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Копирование снимка в буфер обмена (DIB + PNG для совместимости приложений).
/// Методы, работающие с <see cref="Clipboard"/>, должны вызываться в STA-потоке.
/// </summary>
public sealed class ClipboardService
{
    private const string PngFormat = "PNG";

    private readonly ScreenshotExporter _exporter = new();

    /// <summary>
    /// Асинхронное копирование: PNG кодируется в фоне, установка в буфер выполняется
    /// в исходном (UI) контексте.
    /// </summary>
    public async Task<(bool Success, string? Error)> CopyAsync(CapturedImage image, CancellationToken cancellationToken = default)
    {
        try
        {
            var png = await Task.Run(() => _exporter.Encode(image, ScreenshotFormat.Png, 100), cancellationToken);
            return SetClipboard(image, png);
        }
        catch (OperationCanceledException)
        {
            return (false, "Копирование отменено.");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось скопировать снимок в буфер обмена.", ex);
            return (false, "Не удалось скопировать изображение в буфер обмена: " + ex.Message);
        }
    }

    /// <summary>
    /// Синхронное копирование для тестов и сценариев без UI-контекста.
    /// </summary>
    public bool TryCopy(CapturedImage image, out string? error)
    {
        try
        {
            var png = _exporter.Encode(image, ScreenshotFormat.Png, 100);
            var result = SetClipboard(image, png);
            error = result.Error;
            return result.Success;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось скопировать снимок в буфер обмена.", ex);
            error = "Не удалось скопировать изображение в буфер обмена: " + ex.Message;
            return false;
        }
    }

    public bool TryCopyText(string text, out string? error)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetData(DataFormats.UnicodeText, text);
                data.SetData(DataFormats.Text, text);
                Clipboard.SetDataObject(data, true);
                error = null;
                return true;
            }
            catch (ExternalException ex) when (attempt < 4)
            {
                AppLogger.Warn($"Буфер обмена занят, повторная попытка {attempt + 1}.", ex);
                Thread.Sleep(60);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Не удалось записать текст в буфер обмена.", ex);
                error = "Не удалось записать путь в буфер обмена: " + ex.Message;
                return false;
            }
        }

        error = "Буфер обмена занят другим приложением. Повторите попытку.";
        return false;
    }

    public static BitmapSource? TryGetClipboardImage()
    {
        try
        {
            return Clipboard.ContainsImage() ? Clipboard.GetImage() : null;
        }
        catch
        {
            return null;
        }
    }

    private static (bool Success, string? Error) SetClipboard(CapturedImage image, byte[] png)
    {
        var bitmap = ImageConversion.ToBitmapSource(image);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                var data = new DataObject();
                data.SetImage(bitmap);
                data.SetData(PngFormat, new MemoryStream(png), true);

                Clipboard.SetDataObject(data, true);
                return (true, null);
            }
            catch (ExternalException ex) when (attempt < 4)
            {
                AppLogger.Warn($"Буфер обмена занят, повторная попытка {attempt + 1}.", ex);
                Thread.Sleep(60);
            }
            catch (Exception ex)
            {
                AppLogger.Error("Не удалось записать снимок в буфер обмена.", ex);
                return (false, "Не удалось записать изображение в буфер обмена: " + ex.Message);
            }
        }

        return (false, "Буфер обмена занят другим приложением. Повторите попытку.");
    }
}
