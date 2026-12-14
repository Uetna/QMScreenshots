using System.Windows.Controls;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Иконка в системном трее с меню быстрого доступа.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _taskbarIcon;
    private MenuItem? _regionItem;
    private MenuItem? _windowItem;

    public TrayIconService(
        Action captureRegion,
        Action captureWindow,
        Action<int> captureDelayed,
        Action? openHistory,
        Action? openSettings,
        Action openFolder,
        Action exit)
    {
        _taskbarIcon = new TaskbarIcon
        {
            ToolTipText = "QM Screenshots — Ctrl+Shift+S",
            NoLeftClickDelay = true,
            IconSource = LoadIconSource(),
            ContextMenu = BuildMenu(captureRegion, captureWindow, captureDelayed, openHistory, openSettings, openFolder, exit),
        };

        _taskbarIcon.TrayLeftMouseUp += (_, _) => captureRegion();
        _taskbarIcon.ForceCreate(true);
        AppLogger.Info("Иконка трея создана.");
    }

    public void ShowInfo(string message) => Show("QM Screenshots", message, NotificationIcon.Info);

    private void Show(string title, string message, NotificationIcon icon)
    {
        try
        {
            _taskbarIcon.ShowNotification(title, message, icon);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось показать уведомление в трее.", ex);
        }
    }

    public void UpdateHotkeys(string regionText, string windowText)
    {
        if (_regionItem is not null)
        {
            _regionItem.InputGestureText = regionText;
        }

        if (_windowItem is not null)
        {
            _windowItem.InputGestureText = windowText;
        }

        _taskbarIcon.ToolTipText = $"QM Screenshots — {regionText}";
    }

    private ContextMenu BuildMenu(
        Action captureRegion,
        Action captureWindow,
        Action<int> captureDelayed,
        Action? openHistory,
        Action? openSettings,
        Action openFolder,
        Action exit)
    {
        var menu = new ContextMenu();

        // Дождаться исчезновения только собственного меню трея. Хоткеи вызывают захват сразу.
        async void AfterMenuClosed(Action capture)
        {
            menu.IsOpen = false;
            await CompositionWaiter.WaitForDesktopUpdateAsync();
            capture();
        }

        _regionItem = CreateItem("Захват области", "Ctrl+Shift+S", () => AfterMenuClosed(captureRegion));
        _windowItem = CreateItem("Захват активного окна", "Ctrl+Shift+A", () => AfterMenuClosed(captureWindow));
        menu.Items.Add(_regionItem);
        menu.Items.Add(_windowItem);
        var delayed = new MenuItem { Header = "Захват области с задержкой" };
        delayed.Items.Add(CreateItem("Через 3 секунды", null, () => captureDelayed(3)));
        delayed.Items.Add(CreateItem("Через 5 секунд", null, () => captureDelayed(5)));
        menu.Items.Add(delayed);
        menu.Items.Add(new Separator());
        if (openHistory is not null)
        {
            menu.Items.Add(CreateItem("История снимков…", null, openHistory));
        }

        menu.Items.Add(CreateItem("Папка со снимками", null, openFolder));

        if (openSettings is not null)
        {
            menu.Items.Add(CreateItem("Настройки…", null, openSettings));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(CreateItem("Выход", null, exit));

        return menu;
    }

    private static MenuItem CreateItem(string header, string? gesture, Action action)
    {
        var item = new MenuItem
        {
            Header = header,
            InputGestureText = gesture ?? string.Empty,
        };

        item.Click += (_, _) => action();
        return item;
    }

    private static BitmapImage? LoadIconSource()
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri("pack://application:,,,/Assets/app.ico", UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось загрузить иконку приложения.", ex);
            return null;
        }
    }

    public void Dispose()
    {
        _taskbarIcon.Dispose();
    }
}
