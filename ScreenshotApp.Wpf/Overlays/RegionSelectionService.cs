using System.Windows.Input;
using ScreenshotApp.Wpf.Services;
using System.Diagnostics;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Settings;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Показывает оверлеи на всех мониторах и возвращает выбранную область
/// в физических пикселях виртуального рабочего стола.
/// </summary>
public sealed class RegionSelectionService
{
    private readonly ISettingsService _settings;
    private readonly List<RegionSelectionOverlay> _overlays = new();
    private TaskCompletionSource<RegionSelectionResult?>? _completion;
    private RegionSelectionOverlay? _activeOverlay;

    private readonly CaptureSessionManager _capture;
    private readonly Dictionary<IntPtr, FrozenMonitor> _frames = new();
    private CancellationTokenSource? _pending;

    public RegionSelectionService(ISettingsService settings, CaptureSessionManager capture)
    {
        _capture = capture;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    private RegionSelectionOverlay? _prepared;

    // Только XAML и раскладка. Не показываем окно и не читаем экран в ожидании хоткея.
    public void PrepareFirstOverlay()
    {
        if (_completion is not null || _prepared is not null)
        {
            return;
        }

        try
        {
            var monitor = MonitorEnumerator.GetNearestToCursor();
            var settings = _settings.Current;
            _prepared = new RegionSelectionOverlay(monitor, MarkupDefaults.ParseTool(settings.MarkupTool),
                MarkupDefaults.ParseColor(settings.MarkupColor), settings.MarkupThickness);
            _prepared.RootGrid.Measure(new System.Windows.Size(
                monitor.Bounds.Width / monitor.ScaleX, monitor.Bounds.Height / monitor.ScaleY));
        }
        catch (Exception ex)
        {
            _prepared?.Close();
            _prepared = null;
            AppLogger.Warn("Не удалось заранее подготовить панель выделения.", ex);
        }
    }

    public Task<RegionSelectionResult?> SelectRegionAsync() => StartAsync(null);

    /// <summary>
    /// Открывает оверлей с готовой рамкой по контуру указанного окна.
    /// </summary>
    public Task<RegionSelectionResult?> SelectWindowRegionAsync(WindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return StartAsync(window);
    }

    private async Task<RegionSelectionResult?> StartAsync(WindowInfo? initialWindow)
    {
        if (_completion is not null)
        {
            return null;
        }

        var completion = new TaskCompletionSource<RegionSelectionResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _completion = completion;

        try
        {
            var timer = Stopwatch.StartNew();
            using var pending = new CancellationTokenSource();
            _pending = pending;
            var monitors = MonitorEnumerator.Enumerate();
            var (x, y) = MonitorEnumerator.GetCursorPosition();
            if (initialWindow is not null)
            {
                x = initialWindow.Bounds.X + initialWindow.Bounds.Width / 2;
                y = initialWindow.Bounds.Y + initialWindow.Bounds.Height / 2;
            }

            var activeMonitor = monitors.FirstOrDefault(m => m.Bounds.Contains(x, y))
                ?? monitors.MaxBy(m => initialWindow is null ? 0L : Area(m.Bounds.Intersect(initialWindow.Bounds)))!;
            static long Area(PixelRect bounds) => (long)bounds.Width * bounds.Height;

            var ordered = monitors.OrderByDescending(m => m.Handle == activeMonitor.Handle).ToArray();
            var windowsTask = Task.Run(WindowEnumerator.Snapshot, pending.Token);
            var frames = await _capture.FreezeAsync(ordered, pending.Token);
            var windows = await windowsTask;
            pending.Token.ThrowIfCancellationRequested();
            _pending = null;
            var captureMs = timer.ElapsedMilliseconds;
            foreach (var frame in frames)
            {
                _frames.Add(frame.Monitor.Handle, frame);
            }

            var tool = MarkupDefaults.ParseTool(_settings.Current.MarkupTool);
            var color = MarkupDefaults.ParseColor(_settings.Current.MarkupColor);
            var thickness = _settings.Current.MarkupThickness;

            foreach (var monitor in ordered)
            {
                var overlay = _prepared;
                _prepared = null;
                if (overlay is null || overlay.Monitor != monitor || overlay.MarkupTool != tool
                    || overlay.MarkupColor != color || overlay.MarkupThickness != thickness)
                {
                    overlay?.Close();
                    overlay = new RegionSelectionOverlay(monitor, tool, color, thickness);
                }

                overlay.WindowsAtCapture = windows;
                overlay.DesktopFrame.Source = ImageConversion.ToBitmapSource(_frames[monitor.Handle].Image);
                if (monitor.Handle == activeMonitor.Handle)
                {
                    overlay.ContentRendered += (_, _) => AppLogger.Info(
                        $"Снимок готов за {captureMs} мс, интерфейс за {timer.ElapsedMilliseconds} мс от начала выбора.");
                }

                overlay.Completed += OnCompleted;
                overlay.Cancelled += OnCancelled;
                overlay.Closed += OnOverlayClosed;
                overlay.BecameActive += OnOverlayActivated;

                if (initialWindow is not null && monitor.Handle == activeMonitor.Handle)
                {
                    var frame = initialWindow.Bounds.Intersect(monitor.Bounds);
                    if (!frame.IsEmpty)
                    {
                        overlay.SetInitialSelection(frame);
                    }
                }

                _overlays.Add(overlay);
                overlay.Show();

                // Оверлей мог отменить сессию из OnLoaded (ошибка инициализации).
                if (_completion is null)
                {
                    break;
                }
            }

            var active = _overlays.FirstOrDefault(o => o.Monitor.Handle == activeMonitor.Handle)
                ?? _overlays.FirstOrDefault();

            if (active is not null && _completion is not null)
            {
                ActivateOverlay(active);
            }
        }
        catch
        {
            _pending = null;
            CloseOverlays();
            _completion = null;
            throw;
        }

        return await completion.Task;
    }

    /// <summary>Закрывает оверлеи без результата (выход из приложения, отмена).</summary>
    public void Cancel()
    {
        if (_completion is null)
        {
            return;
        }

        CloseOverlays();
        _completion.TrySetResult(null);
        _completion = null;
    }

    private void OnOverlayActivated(object? sender, EventArgs e)
    {
        if (sender is RegionSelectionOverlay overlay)
        {
            ActivateOverlay(overlay);
        }
    }

    private void ActivateOverlay(RegionSelectionOverlay active)
    {
        foreach (var overlay in _overlays)
        {
            overlay.SetActive(ReferenceEquals(overlay, active));
        }

        if (ReferenceEquals(_activeOverlay, active))
        {
            return;
        }

        _activeOverlay = active;

        // Активируем окно только при переходе на другой монитор (hover/старт сессии),
        // но не на каждый клик: Activate() во время нажатия ломает жест рисования.
        if (active.IsVisible)
        {
            active.Activate();
            Keyboard.Focus(active);
        }
    }

    private void OnCompleted(object? sender, RegionSelectionResult result)
    {
        var frame = _frames[result.Monitor.Handle];
        CloseOverlays();
        _completion?.TrySetResult(result with { Frame = frame });
        _completion = null;
    }

    private void OnCancelled(object? sender, EventArgs e)
    {
        CloseOverlays();
        _completion?.TrySetResult(null);
        _completion = null;
    }

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (_overlays.Any(o => o.IsLoaded))
        {
            return;
        }

        CloseOverlays();
        _completion?.TrySetResult(null);
        _completion = null;
    }

    /// <summary>
    /// Сохраняет последние использованные инструмент, цвет и толщину разметки
    /// с активного монитора, чтобы следующий оверлей открылся с теми же значениями.
    /// </summary>
    private void PersistMarkupDefaults()
    {
        var source = _activeOverlay ?? _overlays.FirstOrDefault();
        if (source is null)
        {
            return;
        }

        try
        {
            var settings = _settings.Current;
            var tool = MarkupDefaults.FormatTool(source.MarkupTool);
            var color = MarkupDefaults.FormatColor(source.MarkupColor);
            var thickness = (int)Math.Round(source.MarkupThickness);
            if (settings.MarkupTool == tool && settings.MarkupColor == color && settings.MarkupThickness == thickness)
            {
                return;
            }

            settings.MarkupTool = tool;
            settings.MarkupColor = color;
            settings.MarkupThickness = thickness;
            _settings.Save(settings, notify: false);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось сохранить последние настройки разметки.", ex);
        }
    }

    private void CloseOverlays()
    {
        _pending?.Cancel();
        _pending = null;
        _frames.Clear();
        PersistMarkupDefaults();

        var overlays = _overlays.ToList();
        _overlays.Clear();
        _activeOverlay = null;

        foreach (var overlay in overlays)
        {
            overlay.Completed -= OnCompleted;
            overlay.Cancelled -= OnCancelled;
            overlay.Closed -= OnOverlayClosed;
            overlay.BecameActive -= OnOverlayActivated;

            try
            {
                overlay.DesktopFrame.Source = null;
                overlay.Hide();
                overlay.Close();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Ошибка при закрытии оверлея.", ex);
            }
        }
    }
}
