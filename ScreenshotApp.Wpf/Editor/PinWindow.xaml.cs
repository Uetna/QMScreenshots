using System.Windows;
using System.Windows.Input;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Wpf.Services;

namespace ScreenshotApp.Wpf.Editor;

/// <summary>
/// Закреплённый поверх окон снимок: перетаскивание, копирование, сохранение, закрытие.
/// </summary>
public partial class PinWindow : Window
{
    private readonly CapturedImage _image;
    private readonly ScreenshotCoordinator _coordinator;
    private readonly Action<string> _notify;

    public PinWindow(CapturedImage image, ScreenshotCoordinator coordinator, Action<string> notify)
    {
        InitializeComponent();

        _image = image ?? throw new ArgumentNullException(nameof(image));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _notify = notify;

        var bitmap = ImageConversion.ToBitmapSource(image);
        PreviewImage.Source = bitmap;

        var workArea = SystemParameters.WorkArea;
        var scale = Math.Min(1.0, Math.Min(
            workArea.Width * 0.72 / image.Width,
            workArea.Height * 0.72 / image.Height));

        PreviewImage.Width = image.Width * scale;
        PreviewImage.Height = image.Height * scale;

        Loaded += (_, _) => Activate();
    }

    private void OnImageMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // DragMove может завершиться исключением при отпускании кнопки до вызова.
        }

        e.Handled = true;
    }

    private async void OnCopyClick(object sender, RoutedEventArgs e)
    {
        var (copied, error) = await _coordinator.CopyToClipboardAsync(_image);
        if (copied)
        {
            _notify("Снимок скопирован в буфер обмена.");
        }
        else if (!string.IsNullOrWhiteSpace(error))
        {
            MessageBox.Show(error, "QM Screenshots", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _coordinator.SaveImage(_image);
            _notify($"Снимок сохранён: {System.IO.Path.GetFileName(path)}");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось сохранить закреплённый снимок.", ex);
            MessageBox.Show("Не удалось сохранить снимок: " + ex.Message, "QM Screenshots", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }
}
