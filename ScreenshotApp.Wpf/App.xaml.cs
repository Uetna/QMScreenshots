using System.IO;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using ScreenshotApp.Core;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Input;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Naming;
using ScreenshotApp.Core.Settings;
using ScreenshotApp.Core.Storage;
using ScreenshotApp.Wpf.Editor;
using ScreenshotApp.Wpf.Overlays;
using ScreenshotApp.Wpf.Services;
using ScreenshotApp.Wpf.Views;

namespace ScreenshotApp.Wpf;

public partial class App : Application
{
    private const int HotkeyRegionId = 1;
    private const int HotkeyWindowId = 2;

    private Mutex? _instanceMutex;
    private SettingsService? _settingsService;
    private ScreenshotHistoryRepository? _historyRepository;
    private WindowsGraphicsCaptureService? _captureService;
    private ScreenshotExporter? _exporter;
    private ClipboardService? _clipboard;
    private ScreenshotCoordinator? _coordinator;
    private GlobalHotkeyService? _hotkeys;
    private TrayIconService? _tray;
    private RegionSelectionService? _regionSelection;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private string? _startupWarning;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (CliRunner.TryRun(e.Args, out var cliExitCode))
        {
            Environment.ExitCode = cliExitCode;
            Shutdown(cliExitCode);
            return;
        }

        AppLogger.Info("=== Запуск QM Screenshots ===");

        if (!AcquireSingleInstance())
        {
            MessageBox.Show(
                "QM Screenshots уже запущен. Используйте иконку в системном трее.",
                "QM Screenshots",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLogger.Error("Необработанное исключение.", args.ExceptionObject as Exception);

        try
        {
            InitializeServices();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось инициализировать приложение.", ex);
            MessageBox.Show(
                "Не удалось запустить QM Screenshots:" + Environment.NewLine + ex.Message,
                "QM Screenshots",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void InitializeServices()
    {
        _settingsService = new SettingsService();
        var settings = _settingsService.Current;

        if (!TryPrepareSaveFolder(settings))
        {
            _startupWarning = "Папка сохранения недоступна. Снимки будут сохраняться в папку по умолчанию.";
        }

        _historyRepository = new ScreenshotHistoryRepository(limit: settings.HistoryLimit);
        _captureService = new WindowsGraphicsCaptureService { IncludeCursor = false };
        _exporter = new ScreenshotExporter();
        _clipboard = new ClipboardService();

        if (!_captureService.IsSupported)
        {
            AppLogger.Warn("Windows.Graphics.Capture недоступен в текущей среде.");
        }
        else
        {
            _ = Task.Run(_captureService.WarmUp);
        }

        var captureManager = new CaptureSessionManager(_captureService);

        _coordinator = new ScreenshotCoordinator(
            captureManager,
            _exporter,
            _settingsService,
            _historyRepository,
            _clipboard,
            ShowNotification);

        _regionSelection = new RegionSelectionService(_settingsService, captureManager);
        Dispatcher.InvokeAsync(_regionSelection.PrepareFirstOverlay, DispatcherPriority.ApplicationIdle);
        _coordinator.RegionSelector = _regionSelection.SelectRegionAsync;
        _coordinator.WindowRegionSelector = _regionSelection.SelectWindowRegionAsync;
        _coordinator.EditorPresenter = ShowEditorAsync;
        _coordinator.SaveAsPresenter = ShowSaveAsDialog;
        _coordinator.ErrorReported += (_, message) => ShowError(message);

        _tray = new TrayIconService(
            captureRegion: () => _ = _coordinator.CaptureRegionAsync(),
            captureDelayed: seconds => _ = _coordinator.CaptureRegionAsync(seconds),
            captureWindow: () => _ = _coordinator.CaptureActiveWindowAsync(),
            openHistory: ShowHistoryWindow,
            openSettings: ShowSettingsWindow,
            openFolder: () => ShellService.OpenFolder(_settingsService.Current.SaveFolder),
            exit: () => Shutdown(0));

        _hotkeys = new GlobalHotkeyService();
        _hotkeys.HotkeyPressed += OnHotkeyPressed;
        RegisterHotkeys();

        _settingsService.Changed += (_, _) => ApplySettings();
        _tray.UpdateHotkeys(settings.HotkeyRegion, settings.HotkeyWindow);

        if (_startupWarning is not null)
        {
            ShowNotification(_startupWarning);
            _startupWarning = null;
        }

        AppLogger.Info("Приложение готово к работе.");
    }

    /// <summary>
    /// Недоступная папка не должна блокировать запуск: переключаемся на папку по умолчанию.
    /// </summary>
    private bool TryPrepareSaveFolder(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(settings.SaveFolder);
            return true;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Папка сохранения недоступна: {settings.SaveFolder}", ex);
        }

        var fallback = AppPaths.DefaultScreenshotFolder;
        try
        {
            Directory.CreateDirectory(fallback);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось создать папку снимков по умолчанию.", ex);
        }

        settings.SaveFolder = fallback;
        try
        {
            _settingsService?.Save(settings);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось сохранить резервную папку снимков.", ex);
        }

        return false;
    }

    private void ApplySettings()
    {
        var settings = _settingsService?.Current;
        if (settings is null)
        {
            return;
        }

        if (_historyRepository is not null)
        {
            _historyRepository.Limit = settings.HistoryLimit;

            try
            {
                Directory.CreateDirectory(settings.SaveFolder);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"Папка сохранения недоступна: {settings.SaveFolder}", ex);
            }
        }

        _tray?.UpdateHotkeys(settings.HotkeyRegion, settings.HotkeyWindow);
        RegisterHotkeys();
    }

    private void RegisterHotkeys()
    {
        if (_hotkeys is null || _settingsService is null || _settingsWindow is { IsVisible: true })
        {
            return;
        }

        var settings = _settingsService.Current;
        RegisterHotkey(HotkeyRegionId, settings.HotkeyRegion, "захват области");
        RegisterHotkey(HotkeyWindowId, settings.HotkeyWindow, "захват активного окна");
    }

    private void RegisterHotkey(int id, string text, string description)
    {
        if (!HotkeyDefinition.TryParse(text, out var hotkey))
        {
            ShowError($"Некорректная комбинация клавиш для \"{description}\": {text}");
            return;
        }

        if (!_hotkeys!.TryRegister(id, hotkey, out var error))
        {
            ShowNotification($"Не удалось зарегистрировать {hotkey.DisplayText} для \"{description}\": {error}");
        }
    }

    private void OnHotkeyPressed(object? sender, int id)
    {
        if (_coordinator is null)
        {
            return;
        }

        switch (id)
        {
            case HotkeyRegionId:
                _ = _coordinator.CaptureRegionAsync();
                break;
            case HotkeyWindowId:
                _ = _coordinator.CaptureActiveWindowAsync();
                break;
        }
    }

    private void ShowSettingsWindow()
    {
        if (_settingsService is null || _exporter is null)
        {
            return;
        }

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settingsService, _exporter);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            RegisterHotkeys();
        };

        // Пока настройки открыты, глобальные клавиши не должны запускать захват:
        // иначе их невозможно спокойно переназначить.
        _hotkeys?.Unregister(HotkeyRegionId);
        _hotkeys?.Unregister(HotkeyWindowId);

        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ShowHistoryWindow()
    {
        if (_historyRepository is null)
        {
            return;
        }

        if (_historyWindow is { IsVisible: true })
        {
            _historyWindow.Activate();
            return;
        }

        _historyWindow = new HistoryWindow(_historyRepository);
        _historyWindow.Closed += (_, _) => _historyWindow = null;
        _historyWindow.Show();
        _historyWindow.Activate();
    }

    private Task ShowEditorAsync(CapturedImage image, string title)
    {
        if (_coordinator is null || _settingsService is null)
        {
            return Task.CompletedTask;
        }

        var editor = new EditorWindow(
            image,
            title,
            _coordinator,
            ShowNotification,
            _settingsService.Current.CopyToClipboardAfterCapture);

        editor.Show();
        editor.Activate();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Диалог «Сохранить в…». Для снимков с прозрачностью доступен только PNG.
    /// </summary>
    private string? ShowSaveAsDialog(CapturedImage image)
    {
        var settings = _settingsService?.Current;
        var folder = settings?.SaveFolder ?? AppPaths.DefaultScreenshotFolder;

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Папка сохранения недоступна: {folder}", ex);
            folder = AppPaths.DefaultScreenshotFolder;
        }

        var baseName = FileNameTemplate.Build(
            settings?.FileNameTemplate ?? FileNameTemplate.DefaultTemplate,
            DateTimeOffset.Now);

        var dialog = new SaveFileDialog
        {
            Title = "Сохранить снимок",
            InitialDirectory = folder,
            FileName = baseName + ".png",
            DefaultExt = ".png",
            AddExtension = true,
            OverwritePrompt = true,
        };

        if (image.HasTransparency)
        {
            dialog.Filter = "PNG (*.png)|*.png";
        }
        else
        {
            dialog.Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg";
        }

        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        var path = dialog.FileName;

        if (image.HasTransparency)
        {
            // Фильтр только PNG, но имя можно ввести с другим расширением.
            // Переименование не должно молча перезаписать существующий .png.
            var pngPath = Path.ChangeExtension(path, ".png");

            if (!string.Equals(pngPath, path, StringComparison.OrdinalIgnoreCase) && File.Exists(pngPath))
            {
                var answer = MessageBox.Show(
                    $"Файл «{Path.GetFileName(pngPath)}» уже существует. Перезаписать?",
                    "Сохранить снимок",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (answer != MessageBoxResult.Yes)
                {
                    return null;
                }
            }

            path = pngPath;
        }

        return path;
    }

    private void ShowNotification(string message)
    {
        if (_tray is not null)
        {
            _tray.ShowInfo(message);
        }
        else
        {
            AppLogger.Info(message);
        }
    }

    private void ShowError(string message)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => ShowError(message));
            return;
        }

        MessageBox.Show(message, "QM Screenshots", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private bool AcquireSingleInstance()
    {
        try
        {
            _instanceMutex = new Mutex(true, @"Local\QM_Screenshots_SingleInstance", out var createdNew);
            if (createdNew)
            {
                return true;
            }

            _instanceMutex.Dispose();
            _instanceMutex = null;
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось проверить единственный экземпляр приложения.", ex);
            return true;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLogger.Error("Необработанное исключение UI-потока.", e.Exception);
        e.Handled = true;
        ShowError("Произошла непредвиденная ошибка: " + e.Exception.Message);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _regionSelection?.Cancel();
        _hotkeys?.Dispose();
        _hotkeys = null;
        _tray?.Dispose();
        _captureService?.Dispose();

        if (_instanceMutex is not null)
        {
            try
            {
                _instanceMutex.ReleaseMutex();
            }
            catch
            {
                // Мьютекс не принадлежал текущему потоку — безопасно игнорировать.
            }

            _instanceMutex.Dispose();
        }

        AppLogger.Info("=== Завершение работы ===");
        base.OnExit(e);
    }
}
