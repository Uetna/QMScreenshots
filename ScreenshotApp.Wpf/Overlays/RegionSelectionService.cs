using System.Windows.Input;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Показывает оверлеи на всех мониторах и возвращает выбранную область
/// в физических пикселях виртуального рабочего стола.
/// </summary>
public sealed class RegionSelectionService
{
    private readonly List<RegionSelectionOverlay> _overlays = new();
    private TaskCompletionSource<RegionSelectionResult?>? _completion;
    private RegionSelectionOverlay? _activeOverlay;

    public Task<RegionSelectionResult?> SelectRegionAsync() => StartAsync(null);

    /// <summary>
    /// Открывает оверлей с готовой рамкой по контуру указанного окна.
    /// </summary>
    public Task<RegionSelectionResult?> SelectWindowRegionAsync(WindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);
        return StartAsync(window);
    }

    private Task<RegionSelectionResult?> StartAsync(WindowInfo? initialWindow)
    {
        if (_completion is not null)
        {
            return Task.FromResult<RegionSelectionResult?>(null);
        }

        var completion = new TaskCompletionSource<RegionSelectionResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _completion = completion;

        try
        {
            var monitors = MonitorEnumerator.Enumerate();
            var activeMonitor = initialWindow is null
                ? MonitorEnumerator.GetNearestToCursor()
                : MonitorEnumerator.GetNearest(
                    initialWindow.Bounds.X + initialWindow.Bounds.Width / 2,
                    initialWindow.Bounds.Y + initialWindow.Bounds.Height / 2);

            foreach (var monitor in monitors)
            {
                var overlay = new RegionSelectionOverlay(monitor);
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
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось показать оверлей выбора области.", ex);
            CloseOverlays();
            completion.TrySetResult(null);
            _completion = null;
        }

        return completion.Task;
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
        CloseOverlays();
        _completion?.TrySetResult(result);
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

    private void CloseOverlays()
    {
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
