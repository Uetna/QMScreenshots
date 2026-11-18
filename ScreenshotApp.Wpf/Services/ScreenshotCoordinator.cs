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
/// Связывает захват, редактор, сохранение, буфер обмена и историю.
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

    /// <summary>
    /// Оверлей с готовой рамкой активного окна; задаётся слоем UI.
    /// Возвращает <c>null</c>, если пользователь отменил выбор.
    /// </summary>
    public Func<WindowInfo, Task<RegionSelectionResult?>>? WindowRegionSelector { get; set; }

    /// <summary>Показ редактора; задаётся слоем UI.</summary>
    public Func<CapturedImage, string, Task>? EditorPresenter { get; set; }

    /// <summary>Диалог «Сохранить в…»; возвращает путь или null при отмене.</summary>
    public Func<CapturedImage, string?>? SaveAsPresenter { get; set; }

    public event EventHandler<string>? ErrorReported;

    public async Task CaptureRegionAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;

        var stopwatch = Stopwatch.StartNew();

        try
        {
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

            image = ApplySelectionPostProcessing(image, selection);

            var action = selection?.Action ?? CaptureAction.Capture;
            await ApplyActionAsync(image, action);

            AppLogger.Info($"Цикл захвата области завершён за {stopwatch.ElapsedMilliseconds} мс ({action}).");
        }
        catch (CaptureException ex)
        {
            ReportError(ex.Message, ex);
        }
        catch (InvalidOperationException)
        {
            _notify("Захват уже выполняется.");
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

    public async Task CaptureActiveWindowAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;

        try
        {
            var window = WindowEnumerator.GetForegroundWindowInfo();
            if (window is null || !window.CanBeCaptured)
            {
                ReportError("Активное окно недоступно для захвата. Убедитесь, что окно не свёрнуто, и повторите попытку.", null);
                return;
            }

            if (window.ProcessId == (uint)Environment.ProcessId)
            {
                ReportError("Активно окно самого QM Screenshots. Переключитесь на нужное окно и повторите захват.", null);
                return;
            }

            // Окно не снимается сразу: оверлей получает готовую рамку по его контуру,
            // и пользователь продолжает обычный захват области с разметкой и действиями.
            if (WindowRegionSelector is not null)
            {
                var selection = await WindowRegionSelector(window);
                if (selection is null)
                {
                    AppLogger.Info("Выбор области для активного окна отменён.");
                    return;
                }

                var selected = await CaptureSelectionAsync(selection);
                selected = ApplySelectionPostProcessing(selected, selection);
                await ApplyActionAsync(selected, selection.Action, $"Окно: {window.Title}");
                return;
            }

            var image = await _capture.CaptureWindowAsync(window.Handle);
            await CompleteCaptureAsync(image, $"Окно: {window.Title}");
        }
        catch (CaptureException ex)
        {
            ReportError(ex.Message, ex);
        }
        catch (InvalidOperationException)
        {
            _notify("Захват уже выполняется.");
        }
        catch (Exception ex)
        {
            ReportError("Не удалось захватить активное окно: " + ex.Message, ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<CapturedImage> CaptureSelectionAsync(RegionSelectionResult selection)
    {
        if (selection is { IsWindowSnap: true, WindowHandle: not 0 })
        {
            return await _capture.CaptureWindowAsync(selection.WindowHandle);
        }

        // Дожидаемся кадра композитора, в котором оверлей уже скрыт.
        await CompositionWaiter.WaitForDesktopUpdateAsync();
        return await _capture.CaptureRegionAsync(selection.Monitor, selection.Region);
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

    private async Task ApplyActionAsync(CapturedImage image, CaptureAction action, string title = "Снимок области")
    {
        switch (action)
        {
            case CaptureAction.CopyOnly:
                await CopyOnlyAsync(image);
                break;

            case CaptureAction.SaveAs:
                SaveAs(image);
                break;

            default:
                await CompleteCaptureAsync(image, title);
                break;
        }
    }

    /// <summary>Сохраняет снимок по шаблону имени и добавляет запись в историю.</summary>
    public string SaveImage(CapturedImage image, string? reusePath = null)
    {
        ArgumentNullException.ThrowIfNull(image);

        var settings = _settings.Current;
        AppPaths.EnsureDirectory(settings.SaveFolder);

        string path;
        ScreenshotFormat format;

        if (!string.IsNullOrWhiteSpace(reusePath))
        {
            path = reusePath;
            var extension = Path.GetExtension(path);
            format = extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                ? ScreenshotFormat.Jpeg
                : ScreenshotFormat.Png;
        }
        else
        {
            var baseName = FileNameTemplate.Build(settings.FileNameTemplate, DateTimeOffset.Now);
            format = settings.Format;
            var extension = _exporter.GetExtension(format);
            path = FileNameTemplate.GetUniqueFilePath(settings.SaveFolder, baseName, extension);
        }

        if (image.HasTransparency && format == ScreenshotFormat.Jpeg)
        {
            // JPEG не поддерживает прозрачность: произвольная форма всегда сохраняется в PNG.
            format = ScreenshotFormat.Png;
            path = Path.ChangeExtension(path, ".png");
        }

        _exporter.Save(image, path, format, settings.JpegQuality);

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

    private async Task CopyOnlyAsync(CapturedImage image)
    {
        var (copied, error) = await CopyToClipboardAsync(image);

        if (copied)
        {
            _notify("Снимок скопирован в буфер обмена.");
        }
        else
        {
            _notify(string.IsNullOrWhiteSpace(error)
                ? "Не удалось скопировать снимок в буфер обмена."
                : "Не удалось скопировать снимок: " + error);
        }
    }

    private void SaveAs(CapturedImage image)
    {
        if (SaveAsPresenter is null)
        {
            NotifySaved(SaveImage(image));
            return;
        }

        var path = SaveAsPresenter(image);
        if (string.IsNullOrWhiteSpace(path))
        {
            AppLogger.Info("Сохранение в выбранный файл отменено.");
            return;
        }

        NotifySaved(SaveImage(image, path));
    }

    private async Task CompleteCaptureAsync(CapturedImage image, string title)
    {
        var settings = _settings.Current;

        if (settings.OpenEditorAfterCapture && EditorPresenter is not null)
        {
            await EditorPresenter(image, title);
            return;
        }

        var path = SaveImage(image);
        if (settings.CopyToClipboardAfterCapture)
        {
            var (copied, error) = await CopyToClipboardAsync(image);
            if (!copied && !string.IsNullOrWhiteSpace(error))
            {
                AppLogger.Warn($"Автоматическое копирование не удалось: {error}");
            }
        }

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
