using System.IO;
using System.Windows;
using System.Windows.Controls;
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

        ApplyHotkeyToUi(
            settings.HotkeyRegion,
            "Ctrl+Shift+S",
            RegionPrintScreenRadio,
            RegionCustomRadio,
            RegionCtrlCheck,
            RegionShiftCheck,
            RegionAltCheck,
            RegionWinCheck,
            RegionKeyBox);

        ApplyHotkeyToUi(
            settings.HotkeyWindow,
            "Ctrl+Shift+A",
            WindowPrintScreenRadio,
            WindowCustomRadio,
            WindowCtrlCheck,
            WindowShiftCheck,
            WindowAltCheck,
            WindowWinCheck,
            WindowKeyBox);

        QualitySlider.Value = settings.JpegQuality;
        QualityText.Text = settings.JpegQuality.ToString();
        HistoryLimitSlider.Value = settings.HistoryLimit;
        HistoryLimitText.Text = settings.HistoryLimit.ToString();
        CopyCheck.IsChecked = settings.CopyToClipboardAfterCapture;
        EditorCheck.IsChecked = settings.OpenEditorAfterCapture;

        FormatBox.SelectedIndex = settings.Format == ScreenshotFormat.Jpeg ? 1 : 0;
        UpdateQualityAvailability();
        UpdateHotkeyPanels();
    }

    private static void ApplyHotkeyToUi(
        string text,
        string fallback,
        RadioButton printScreenRadio,
        RadioButton customRadio,
        CheckBox ctrl,
        CheckBox shift,
        CheckBox alt,
        CheckBox win,
        TextBox keyBox)
    {
        if (!HotkeyDefinition.TryParse(text, out var hotkey)
            && !HotkeyDefinition.TryParse(fallback, out hotkey))
        {
            hotkey = new HotkeyDefinition(HotkeyModifiers.Control | HotkeyModifiers.Shift, 0x53);
        }

        if (hotkey.Modifiers == HotkeyModifiers.None && hotkey.VirtualKey == 0x2C)
        {
            printScreenRadio.IsChecked = true;
            HotkeyDefinition.TryParse(fallback, out hotkey);
        }
        else
        {
            customRadio.IsChecked = true;
        }

        ctrl.IsChecked = hotkey.Modifiers.HasFlag(HotkeyModifiers.Control);
        shift.IsChecked = hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift);
        alt.IsChecked = hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt);
        win.IsChecked = hotkey.Modifiers.HasFlag(HotkeyModifiers.Win);
        keyBox.Text = HotkeyKeyNames.GetName(hotkey.VirtualKey);
    }

    private void OnHotkeyModeChanged(object sender, RoutedEventArgs e) => UpdateHotkeyPanels();

    private void UpdateHotkeyPanels()
    {
        if (RegionCustomPanel is null || WindowCustomPanel is null)
        {
            return;
        }

        RegionCustomPanel.IsEnabled = RegionCustomRadio.IsChecked == true;
        WindowCustomPanel.IsEnabled = WindowCustomRadio.IsChecked == true;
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

        if (!TryBuildHotkey(
                RegionPrintScreenRadio.IsChecked == true,
                RegionCtrlCheck.IsChecked == true,
                RegionShiftCheck.IsChecked == true,
                RegionAltCheck.IsChecked == true,
                RegionWinCheck.IsChecked == true,
                RegionKeyBox.Text,
                "захвата области",
                out var regionHotkey))
        {
            return;
        }

        if (!TryBuildHotkey(
                WindowPrintScreenRadio.IsChecked == true,
                WindowCtrlCheck.IsChecked == true,
                WindowShiftCheck.IsChecked == true,
                WindowAltCheck.IsChecked == true,
                WindowWinCheck.IsChecked == true,
                WindowKeyBox.Text,
                "захвата окна",
                out var windowHotkey))
        {
            return;
        }

        if (regionHotkey == windowHotkey)
        {
            ShowError("Комбинации захвата области и окна должны различаться.");
            return;
        }

        var current = _settingsService.Current;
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
            MarkupTool = current.MarkupTool,
            MarkupColor = current.MarkupColor,
            MarkupThickness = current.MarkupThickness,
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

    private bool TryBuildHotkey(
        bool usePrintScreen,
        bool ctrl,
        bool shift,
        bool alt,
        bool win,
        string keyText,
        string label,
        out HotkeyDefinition hotkey)
    {
        hotkey = default;

        if (usePrintScreen)
        {
            hotkey = new HotkeyDefinition(HotkeyModifiers.None, 0x2C);
            return true;
        }

        var key = keyText.Trim();
        if (key.Length == 0)
        {
            ShowError($"Укажите клавишу для \"{label}\".");
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        if (ctrl)
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if (shift)
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (alt)
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (win)
        {
            modifiers |= HotkeyModifiers.Win;
        }

        if (modifiers == HotkeyModifiers.None)
        {
            ShowError($"Для \"{label}\" выберите модификатор или вариант Print Screen.");
            return false;
        }

        if (!HotkeyKeyNames.TryGetVirtualKey(key, out var virtualKey))
        {
            ShowError($"Неизвестная клавиша для \"{label}\": {key}. Укажите, например, S или F12.");
            return false;
        }

        hotkey = new HotkeyDefinition(modifiers, virtualKey);
        return true;
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}
