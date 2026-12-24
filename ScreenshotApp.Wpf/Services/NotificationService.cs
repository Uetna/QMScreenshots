using System.Windows;
using System.Windows.Threading;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Wpf.Views;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Показывает уведомления приложения в одном всплывающем окне сверху по центру.
/// </summary>
public sealed class NotificationService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private NotificationWindow? _window;

    public NotificationService()
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    public void Show(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!_dispatcher.CheckAccess())
        {
            _dispatcher.BeginInvoke(() => Show(message));
            return;
        }

        try
        {
            _window?.Close();

            var window = new NotificationWindow();
            _window = window;
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window, window))
                {
                    _window = null;
                }
            };

            window.Present(message);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось показать уведомление.", ex);
        }
    }

    public void Dispose()
    {
        _window?.Close();
        _window = null;
    }
}
