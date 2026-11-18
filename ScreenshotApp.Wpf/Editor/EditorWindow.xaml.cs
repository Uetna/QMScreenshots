using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Wpf.Services;

namespace ScreenshotApp.Wpf.Editor;

/// <summary>
/// Мини-редактор снимка с аннотациями и действиями после захвата.
/// </summary>
public partial class EditorWindow : Window
{
    private readonly ScreenshotCoordinator _coordinator;
    private readonly Action<string> _notify;
    private readonly CapturedImage _sourceImage;
    private string? _savedPath;

    public EditorWindow(
        CapturedImage image,
        string title,
        ScreenshotCoordinator coordinator,
        Action<string> notify,
        bool copyOnOpen)
    {
        InitializeComponent();

        _sourceImage = image ?? throw new ArgumentNullException(nameof(image));
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _notify = notify;

        Canvas.LoadImage(image);
        Canvas.HistoryChanged += (_, _) => UpdateHistoryButtons();
        Canvas.Tool = ToolKind.Rectangle;
        RectangleTool.IsChecked = true;

        Title = string.IsNullOrWhiteSpace(title) ? "QM Screenshots — редактор" : $"QM Screenshots — {title}";
        InfoText.Text = $"{image.Width} × {image.Height} px · DPI {image.DpiX}";
        ResizeToImage(image);
        UpdateHistoryButtons();

        Loaded += async (_, _) =>
        {
            Canvas.Focus();
            if (copyOnOpen)
            {
                await TryCopyAsync(showSuccess: false);
            }
        };
    }

    internal CapturedImage RenderForSelfTest()
    {
        Canvas.AddSampleAnnotationsForTest();

        var before = Canvas.AnnotationCount;

        Canvas.Undo();
        if (Canvas.AnnotationCount != before - 1)
        {
            throw new InvalidOperationException("Undo не удалил аннотацию.");
        }

        Canvas.Redo();
        if (Canvas.AnnotationCount != before)
        {
            throw new InvalidOperationException("Redo не восстановил аннотацию.");
        }

        return Canvas.RenderImage();
    }

    private void ResizeToImage(CapturedImage image)
    {
        var workArea = SystemParameters.WorkArea;
        var maxWidth = Math.Max(720, workArea.Width * 0.94);
        var maxHeight = Math.Max(480, workArea.Height * 0.92);
        const double chromeHeight = 190;
        const double horizontalPadding = 48;

        var scale = Math.Min(1.0, Math.Min(
            Math.Max(1, maxWidth - horizontalPadding) / image.Width,
            Math.Max(1, maxHeight - chromeHeight) / image.Height));

        MaxWidth = workArea.Width;
        MaxHeight = workArea.Height;
        Width = Math.Max(760, image.Width * scale + horizontalPadding);
        Height = Math.Max(520, image.Height * scale + chromeHeight);
    }

    private void UpdateHistoryButtons()
    {
        UndoButton.IsEnabled = Canvas.CanUndo;
        RedoButton.IsEnabled = Canvas.CanRedo;
    }

    private void OnToolChecked(object sender, RoutedEventArgs e)
    {
        if (Canvas is null)
        {
            return;
        }

        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<ToolKind>(tag, out var tool))
        {
            Canvas.Tool = tool;
        }
    }

    private void OnColorChecked(object sender, RoutedEventArgs e)
    {
        if (Canvas is null)
        {
            return;
        }

        if (sender is RadioButton { Background: { } background })
        {
            Canvas.ToolBrush = background;
        }
    }

    private void OnThicknessChecked(object sender, RoutedEventArgs e)
    {
        if (Canvas is null)
        {
            return;
        }

        if (sender is RadioButton { Tag: string tag } && double.TryParse(tag, out var thickness))
        {
            Canvas.ToolThickness = thickness;
        }
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => Canvas.Undo();

    private void OnRedoClick(object sender, RoutedEventArgs e) => Canvas.Redo();

    private void OnCopyClick(object sender, RoutedEventArgs e) => _ = TryCopyAsync(showSuccess: true);

    private void OnSaveClick(object sender, RoutedEventArgs e) => SaveCurrent();

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        var path = SaveCurrent();
        ShellService.SelectFile(path);
    }

    private void OnPinClick(object sender, RoutedEventArgs e)
    {
        var image = Canvas.RenderImage();
        var pin = new PinWindow(image, _coordinator, _notify);
        pin.Show();
        Close();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            base.OnPreviewKeyDown(e);
            return;
        }

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (control && e.Key == Key.Z && !shift)
        {
            Canvas.Undo();
            e.Handled = true;
        }
        else if (control && (e.Key == Key.Y || (e.Key == Key.Z && shift)))
        {
            Canvas.Redo();
            e.Handled = true;
        }
        else if (control && e.Key == Key.C)
        {
            _ = TryCopyAsync(showSuccess: true);
            e.Handled = true;
        }
        else if (control && e.Key == Key.S)
        {
            SaveCurrent();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    private async Task TryCopyAsync(bool showSuccess)
    {
        try
        {
            var image = Canvas.RenderImage();
            var (copied, error) = await _coordinator.CopyToClipboardAsync(image);

            if (copied)
            {
                if (showSuccess)
                {
                    _notify("Снимок скопирован в буфер обмена.");
                }
            }
            else if (!string.IsNullOrWhiteSpace(error))
            {
                MessageBox.Show(error, "QM Screenshots", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось подготовить снимок для буфера обмена.", ex);
            MessageBox.Show("Не удалось скопировать снимок: " + ex.Message, "QM Screenshots", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private string SaveCurrent()
    {
        var image = Canvas.RenderImage();
        _savedPath = _coordinator.SaveImage(image, _savedPath);
        InfoText.Text = $"{image.Width} × {image.Height} px · DPI {image.DpiX} · {Path.GetFileName(_savedPath)}";
        _notify($"Снимок сохранён: {Path.GetFileName(_savedPath)}");
        return _savedPath;
    }
}
