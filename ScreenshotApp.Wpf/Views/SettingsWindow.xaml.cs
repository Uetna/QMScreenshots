using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using ScreenshotApp.Core;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Input;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Naming;
using ScreenshotApp.Core.Settings;
using ScreenshotApp.Wpf.Services;

namespace ScreenshotApp.Wpf.Views;

/// <summary>
/// Настройки сохранения, шаблонов имён, горячих клавиш и истории.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly ISettingsService _settingsService;
    private readonly ScreenshotExporter _exporter;
    private bool _initializing = true;

    public SettingsWindow(ISettingsService settingsService, ScreenshotExporter exporter)
    {
        InitializeComponent();

        _settingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
        _exporter = exporter ?? throw new ArgumentNullException(nameof(exporter));

        LoadSettings(_settingsService.Current);
        _initializing = false;
        UpdatePreview();
    }

    private void LoadSettings(AppSettings settings)
    {
        FolderBox.Text = settings.SaveFolder;
        TemplateBox.Text = settings.FileNameTemplate;
        RegionHotkeyBox.Text = settings.HotkeyRegion;
        WindowHotkeyBox.Text = settings.HotkeyWindow;
        QualitySlider.Value = settings.JpegQuality;
        QualityText.Text = settings.JpegQuality.ToString();
        HistoryLimitSlider.Value = settings.HistoryLimit;
        HistoryLimitText.Text = settings.HistoryLimit.ToString();
        CopyCheck.IsChecked = settings.CopyToClipboardAfterCapture;
        EditorCheck.IsChecked = settings.OpenEditorAfterCapture;

        FormatBox.SelectedIndex = settings.Format == ScreenshotFormat.Jpeg ? 1 : 0;
        UpdateQualityAvailability();
    }

    private void OnFormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        UpdateQualityAvailability();
        UpdatePreview();
    }

    private void OnQualityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (QualityText is not null)
        {
            QualityText.Text = ((int)Math.Round(e.NewValue)).ToString();
        }
    }

    private void OnHistoryLimitChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (HistoryLimitText is not null)
        {
            HistoryLimitText.Text = ((int)Math.Round(e.NewValue)).ToString();
        }
    }

    private void OnTemplateChanged(object sender, TextChangedEventArgs e)
    {
        if (!_initializing)
        {
            UpdatePreview();
        }
    }

    private void UpdateQualityAvailability()
    {
        var isJpeg = GetSelectedFormat() == ScreenshotFormat.Jpeg;
        QualitySlider.IsEnabled = isJpeg;
        QualityLabel.Opacity = isJpeg ? 1 : 0.5;
        QualityText.Opacity = isJpeg ? 1 : 0.5;
    }

    private void UpdatePreview()
    {
        var format = GetSelectedFormat();
        var extension = _exporter.GetExtension(format);
        var name = FileNameTemplate.Build(TemplateBox.Text, DateTimeOffset.Now);
        PreviewText.Text = "Пример имени: " + name + extension;
    }

    private ScreenshotFormat GetSelectedFormat()
    {
        if (FormatBox.SelectedItem is ComboBoxItem { Tag: string tag }
            && Enum.TryParse<ScreenshotFormat>(tag, out var format))
        {
            return format;
        }

        return ScreenshotFormat.Png;
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new OpenFolderDialog
            {
                Title = "Папка для снимков",
                InitialDirectory = Directory.Exists(FolderBox.Text) ? FolderBox.Text : AppPaths.DefaultScreenshotFolder,
            };

            if (dialog.ShowDialog(this) == true)
            {
                FolderBox.Text = dialog.FolderName;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось открыть диалог выбора папки.", ex);
            ShowError("Не удалось открыть диалог выбора папки: " + ex.Message);
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowError("Укажите папку для снимков.");
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            ShellService.OpenFolder(folder);
        }
        catch (Exception ex)
        {
            ShowError("Не удалось открыть папку: " + ex.Message);
        }
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private void OnHotkeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box)
        {
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key is Key.LeftCtrl or Key.RightCtrl
            or Key.LeftShift or Key.RightShift
            or Key.LeftAlt or Key.RightAlt
            or Key.LWin or Key.RWin
            or Key.Tab or Key.Escape)
        {
            return;
        }

        if (key is Key.Back or Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            box.Text = string.Empty;
            e.Handled = true;
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey == 0)
        {
            return;
        }

        var parts = new List<string>(5);
        var modifiers = Keyboard.Modifiers;

        if ((modifiers & ModifierKeys.Control) != 0)
        {
            parts.Add("Ctrl");
        }

        if ((modifiers & ModifierKeys.Shift) != 0)
        {
            parts.Add("Shift");
        }

        if ((modifiers & ModifierKeys.Alt) != 0)
        {
            parts.Add("Alt");
        }

        if ((modifiers & ModifierKeys.Windows) != 0)
        {
            parts.Add("Win");
        }

        parts.Add(HotkeyKeyNames.GetName((uint)virtualKey));

        box.Text = string.Join("+", parts);
        box.CaretIndex = box.Text.Length;
        ErrorText.Visibility = Visibility.Collapsed;
        e.Handled = true;
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        var folder = FolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(folder))
        {
            ShowError("Укажите папку для сохранения снимков.");
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex)
        {
            ShowError("Папка недоступна для записи: " + ex.Message);
            return;
        }

        var template = TemplateBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(template))
        {
            ShowError("Шаблон имени файла не может быть пустым.");
            return;
        }

        if (!HotkeyDefinition.TryParse(RegionHotkeyBox.Text, out var regionHotkey))
        {
            ShowError("Некорректная комбинация для захвата области. Пример: Ctrl+Shift+S.");
            return;
        }

        if (!HotkeyDefinition.TryParse(WindowHotkeyBox.Text, out var windowHotkey))
        {
            ShowError("Некорректная комбинация для захвата окна. Пример: Ctrl+Shift+A.");
            return;
        }

        if (regionHotkey == windowHotkey)
        {
            ShowError("Комбинации захвата области и окна должны различаться.");
            return;
        }

        var settings = new AppSettings
        {
            SaveFolder = folder,
            Format = GetSelectedFormat(),
            JpegQuality = (int)Math.Round(QualitySlider.Value),
            FileNameTemplate = template,
            HotkeyRegion = regionHotkey.ToString(),
            HotkeyWindow = windowHotkey.ToString(),
            HistoryLimit = (int)Math.Round(HistoryLimitSlider.Value),
            CopyToClipboardAfterCapture = CopyCheck.IsChecked == true,
            OpenEditorAfterCapture = EditorCheck.IsChecked == true,
        };

        try
        {
            _settingsService.Save(settings);
            Close();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось сохранить настройки.", ex);
            ShowError("Не удалось сохранить настройки: " + ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
