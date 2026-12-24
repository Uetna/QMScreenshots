using System.IO;
using System.Diagnostics;
using ScreenshotApp.Core;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Naming;
using ScreenshotApp.Core.Settings;
using ScreenshotApp.Core.Storage;
using ScreenshotApp.Wpf.Overlays;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Связывает захват, сохранение, буфер обмена и историю.
/// </summary>
public sealed class ScreenshotCoordinator
{
    private readonly CaptureSessionManager _capture;
    private readonly ScreenshotExporter _exporter;
    private readonly ISettingsService _settings;
    private readonly ScreenshotHistoryRepository _history;
    private readonly ClipboardService _clipboard;
    private readonly Action<string> _notify;
    private bool _busy;

    public ScreenshotCoordinator(
        CaptureSessionManager capture,
        ScreenshotExporter exporter,
        ISettingsService settings,
        ScreenshotHistoryRepository history,
        ClipboardService clipboard,
        Action<string> notify)
    {
        _capture = capture;
        _exporter = exporter;
        _settings = settings;
        _history = history;
        _clipboard = clipboard;
        _notify = notify;
    }

    /// <summary>Интерактивный выбор области; задаётся слоем UI.</summary>
    public Func<Task<RegionSelectionResult?>>? RegionSelector { get; set; }

    /// <summary>Диалог «Сохранить в…»; возвращает путь или null при отмене.</summary>
    public Func<CapturedImage, string?>? SaveAsPresenter { get; set; }

    public event EventHandler<string>? ErrorReported;

    public async Task CaptureRegionAsync(int delaySeconds = 0)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;

        var stopwatch = Stopwatch.StartNew();

        try
        {
            if (delaySeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
            }

            RegionSelectionResult? selection = null;

            if (RegionSelector is not null)
            {
                selection = await RegionSelector();
                if (selection is null)
                {
                    AppLogger.Info("Выбор области отменён.");
                    return;
                }
            }

            var monitor = selection?.Monitor ?? MonitorEnumerator.GetNearestToCursor();

            CapturedImage image;
            if (selection is null)
            {
                image = await _capture.CaptureWholeMonitorAsync(monitor);
            }
            else
            {
                image = await CaptureSelectionAsync(selection);
            }

            var action = selection?.Action ?? CaptureAction.SaveToClipboard;
            await ApplyActionAsync(image, action);

            AppLogger.Info($"Цикл захвата области завершён за {stopwatch.ElapsedMilliseconds} мс ({action}).");
        }
        catch (CaptureException ex)
        {
            ReportError(ex.Message, ex);
        }
        catch (OperationCanceledException)
        {
            AppLogger.Info("Захват отменён пользователем.");
        }
        catch (Exception ex)
        {
            ReportError("Не удалось выполнить захват экрана: " + ex.Message, ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private static Task<CapturedImage> CaptureSelectionAsync(RegionSelectionResult selection)
    {
        var frame = selection.Frame ?? throw new InvalidOperationException("Отсутствует исходный кадр.");
        return Task.Run(() => ApplySelectionPostProcessing(frame.Crop(selection.Region), selection));
    }

    private static CapturedImage ApplySelectionPostProcessing(CapturedImage image, RegionSelectionResult? selection)
    {
        // Размытие применяется к фону до маски и до наложения разметки.
        if (selection?.BlurRegions is { Count: > 0 } blurRegions)
        {
            image = ImageBlurrer.Blur(image, blurRegions);
        }

        if (selection is { FreeformPolygon: not null })
        {
            image = BitmapMasker.ApplyMask(image, selection.FreeformPolygon);
        }

        if (selection is { MarkupOverlay: not null })
        {
            image = ImageCompositor.Composite(image, selection.MarkupOverlay, 0, 0);
        }

        return image;
    }

    private async Task ApplyActionAsync(CapturedImage image, CaptureAction action)
    {
        switch (action)
        {
            case CaptureAction.SaveAs:
                await SaveAsAsync(image);
                break;

            default:
                await SaveToClipboardAsync(image);
                break;
        }
    }

    /// <summary>Сохраняет снимок по шаблону имени и добавляет запись в историю.</summary>
    public string SaveImage(CapturedImage image, string? reusePath = null)
    {
        ArgumentNullException.ThrowIfNull(image);

        var settings = _settings.Current;


        string path;
        ScreenshotFormat format;

        if (string.IsNullOrWhiteSpace(reusePath))
        {
            format = image.HasTransparency ? ScreenshotFormat.Png : settings.Format;
            path = _exporter.SaveNew(image, settings.SaveFolder,
                FileNameTemplate.Build(settings.FileNameTemplate, DateTimeOffset.Now), format, settings.JpegQuality);
        }
        else
        {
            path = reusePath;
            var extension = Path.GetExtension(path);
            format = extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                ? ScreenshotFormat.Jpeg
                : ScreenshotFormat.Png;
            if (image.HasTransparency && format == ScreenshotFormat.Jpeg)
            {
                throw new InvalidOperationException("Для прозрачного снимка выберите PNG.");
            }

            _exporter.Save(image, path, format, settings.JpegQuality);
        }

        var fileInfo = new FileInfo(path);
        _history.Add(new ScreenshotHistoryEntry
        {
            FilePath = path,
            CreatedAt = DateTimeOffset.Now,
            Width = image.Width,
            Height = image.Height,
            FileSizeBytes = fileInfo.Exists ? fileInfo.Length : 0,
            Format = format == ScreenshotFormat.Jpeg ? "JPEG" : "PNG",
        });

        AppLogger.Info($"Снимок сохранён: {path}");
        return path;
    }
    public async Task<(bool Success, string? Error)> CopyToClipboardAsync(CapturedImage image)
    {
        var result = await _clipboard.CopyAsync(image);
        if (result.Success)
        {
            AppLogger.Info("Снимок скопирован в буфер обмена.");
        }
        else if (!string.IsNullOrWhiteSpace(result.Error))
        {
            AppLogger.Warn($"Копирование в буфер обмена не удалось: {result.Error}");
        }

        return result;
    }

    public void NotifySaved(string path) => _notify($"Снимок сохранён: {Path.GetFileName(path)}");

    private async Task SaveToClipboardAsync(CapturedImage image)
    {
        var (copied, error) = await CopyToClipboardAsync(image);

        if (copied)
        {
            _notify("Снимок сохранён в буфер обмена.");
        }
        else
        {
            _notify(string.IsNullOrWhiteSpace(error)
                ? "Не удалось сохранить снимок в буфер обмена."
                : "Не удалось сохранить снимок в буфер обмена: " + error);
        }
    }

    private async Task SaveAsAsync(CapturedImage image)
    {
        string? path;

        if (SaveAsPresenter is null)
        {
            path = await Task.Run(() => SaveImage(image));
        }
        else
        {
            path = SaveAsPresenter(image);
            if (string.IsNullOrWhiteSpace(path))
            {
                AppLogger.Info("Сохранение в выбранный файл отменено.");
                return;
            }

            path = await Task.Run(() => SaveImage(image, path));
        }

        if (_clipboard.TryCopyText(path, out var error))
        {
            _notify("Путь к изображению сохранён в буфер обмена.");
            return;
        }

        AppLogger.Warn($"Не удалось скопировать путь к изображению в буфер обмена: {error}");
        NotifySaved(path);
    }

    private void ReportError(string message, Exception? exception)
    {
        if (exception is not null)
        {
            AppLogger.Error(message, exception);
        }
        else
        {
            AppLogger.Warn(message);
        }

        ErrorReported?.Invoke(this, message);
    }
}
