using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Нижняя панель оверлея в стиле Snipping Tool: захват, режимы выделения,
/// быстрая разметка и история. Флайауты рисуются внутри окна оверлея.
/// </summary>
public partial class CaptureToolbar : UserControl
{
    private bool _suppress;
    private bool _markupEnabled = true;
    private bool _captureEnabled = true;
    private bool _canUndo;
    private bool _canRedo;
    private bool _hasAnnotations;
    private SelectionMode _mode = SelectionMode.Rectangle;
    private QuickMarkupTool _tool = QuickMarkupTool.None;
    private ShapeKind _shape = ShapeKind.Rectangle;

    public CaptureToolbar()
    {
        InitializeComponent();
        UpdateModeButtons();
        UpdateToolButtons();
        UpdateHistoryButtons();
    }

    public event EventHandler<CaptureAction>? CaptureRequested;

    public event EventHandler<SelectionMode>? ModeChanged;

    public event EventHandler<QuickMarkupTool>? ToolChanged;

    public event EventHandler<ShapeKind>? ShapeChanged;

    public event EventHandler? UndoRequested;

    public event EventHandler? RedoRequested;

    public event EventHandler? ClearRequested;

    public SelectionMode Mode => _mode;

    public QuickMarkupTool Tool => _tool;

    public ShapeKind Shape => _shape;

    public bool MarkupEnabled => _markupEnabled;

    /// <summary>Флайаут открывается вниз, если панель оказалась над выделением.</summary>
    public bool FlyoutOpensBelow { get; set; }

    public bool IsFlyoutOpen => Flyout.Visibility == Visibility.Visible;

    public void SetActive(bool active)
    {
        Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        if (!active)
        {
            CloseFlyouts();
        }
    }

    public void SetCompactMode(bool compact)
    {
        CaptureLabel.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
    }

    public void SetMode(SelectionMode mode)
    {
        _mode = mode;
        UpdateModeButtons();
    }

    public void SetTool(QuickMarkupTool tool)
    {
        if (_tool != tool)
        {
            CloseFlyouts();
        }

        _tool = tool;
        UpdateToolButtons();
    }

    public void SetShape(ShapeKind shape)
    {
        _shape = shape;
    }

    public void SetMarkupEnabled(bool enabled)
    {
        _markupEnabled = enabled;

        if (!enabled)
        {
            CloseFlyouts();
        }

        UpdateToolButtons();
        UpdateHistoryButtons();
    }

    public void SetHistory(bool canUndo, bool canRedo, bool hasAnnotations)
    {
        _canUndo = canUndo;
        _canRedo = canRedo;
        _hasAnnotations = hasAnnotations;
        UpdateHistoryButtons();
    }

    public void SetCaptureEnabled(bool enabled)
    {
        _captureEnabled = enabled;
        CaptureButton.IsEnabled = enabled;
        CaptureMenuButton.IsEnabled = enabled;
    }

    internal void OpenCaptureMenuForTest()
    {
        UpdateLayout();
        OnCaptureMenuClick(this, new RoutedEventArgs());
        Flyout.UpdateLayout();
    }

    public void CloseFlyouts()
    {
        Flyout.Visibility = Visibility.Collapsed;
        FlyoutItems.Children.Clear();
    }

    private void OnCaptureClick(object sender, RoutedEventArgs e)
    {
        if (_captureEnabled)
        {
            CaptureRequested?.Invoke(this, CaptureAction.Capture);
        }
    }

    private void OnCaptureMenuClick(object sender, RoutedEventArgs e)
    {
        if (!_captureEnabled)
        {
            return;
        }

        FlyoutItems.Children.Clear();
        AddFlyoutItem("Захват", "Ctrl+Enter", () => CaptureRequested?.Invoke(this, CaptureAction.Capture));
        AddFlyoutItem("Сохранить в…", "Ctrl+S", () => CaptureRequested?.Invoke(this, CaptureAction.SaveAs));
        AddFlyoutItem("Только копировать", "Ctrl+C", () => CaptureRequested?.Invoke(this, CaptureAction.CopyOnly));
        ShowFlyout(CaptureMenuButton);
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        var mode = ReferenceEquals(sender, ModeFreeform) ? SelectionMode.Freeform
            : ReferenceEquals(sender, ModeWindow) ? SelectionMode.Window
            : ReferenceEquals(sender, ModeFullScreen) ? SelectionMode.FullScreen
            : SelectionMode.Rectangle;

        UpdateModeButtons();

        if (mode == _mode)
        {
            return;
        }

        _mode = mode;
        UpdateModeButtons();
        ModeChanged?.Invoke(this, mode);
    }

    private void OnToolClick(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        var tool = ReferenceEquals(sender, ToolHighlighter) ? QuickMarkupTool.Highlighter
            : ReferenceEquals(sender, ToolEraser) ? QuickMarkupTool.Eraser
            : QuickMarkupTool.Pen;

        ActivateTool(tool);
    }

    private void OnToolShapeClick(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        _tool = QuickMarkupTool.Shape;
        UpdateToolButtons();
        ToolChanged?.Invoke(this, _tool);

        FlyoutItems.Children.Clear();
        AddFlyoutItem("Прямоугольник", null, () => SelectShape(ShapeKind.Rectangle));
        AddFlyoutItem("Эллипс", null, () => SelectShape(ShapeKind.Ellipse));
        AddFlyoutItem("Стрелка", null, () => SelectShape(ShapeKind.Arrow));
        ShowFlyout(ToolShape);
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => UndoRequested?.Invoke(this, EventArgs.Empty);

    private void OnRedoClick(object sender, RoutedEventArgs e) => RedoRequested?.Invoke(this, EventArgs.Empty);

    private void OnClearClick(object sender, RoutedEventArgs e) => ClearRequested?.Invoke(this, EventArgs.Empty);

    private void ActivateTool(QuickMarkupTool tool)
    {
        if (!_markupEnabled)
        {
            return;
        }

        if (tool == QuickMarkupTool.None)
        {
            return;
        }

        _tool = tool;
        UpdateToolButtons();
        ToolChanged?.Invoke(this, tool);
    }

    private void SelectShape(ShapeKind shape)
    {
        _shape = shape;
        HideFlyout();
        ShapeChanged?.Invoke(this, shape);
    }

    private void AddFlyoutItem(string text, string? gesture, Action action)
    {
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var label = new TextBlock
        {
            Text = text,
            Foreground = (Brush)FindResource("OvText"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(label, 0);
        content.Children.Add(label);

        if (gesture is not null)
        {
            var shortcut = new TextBlock
            {
                Text = gesture,
                Foreground = (Brush)FindResource("OvMuted"),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(20, 0, 0, 0),
            };
            Grid.SetColumn(shortcut, 1);
            content.Children.Add(shortcut);
        }

        var button = new Button
        {
            Style = (Style)FindResource("OverlayMenuItem"),
            Content = content,
        };

        button.Click += (_, _) =>
        {
            HideFlyout();
            action();
        };

        FlyoutItems.Children.Add(button);
    }

    private void ShowFlyout(FrameworkElement anchor)
    {
        Flyout.Visibility = Visibility.Visible;
        Flyout.UpdateLayout();
        Flyout.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Flyout.Arrange(new Rect(Flyout.DesiredSize));

        var size = Flyout.DesiredSize;
        var origin = anchor.TranslatePoint(new Point(0, 0), Root);
        var maxLeft = Math.Max(0, ActualWidth - size.Width);
        var left = Math.Max(0, Math.Min(origin.X, maxLeft));

        // Отрицательный Top — норма: флайаут рисуется над панелью в координатах самой панели.
        // Направление выбирает оверлей через FlyoutOpensBelow по свободному месту на экране.
        var top = FlyoutOpensBelow
            ? origin.Y + anchor.ActualHeight + 6
            : origin.Y - size.Height - 6;

        Canvas.SetLeft(Flyout, left);
        Canvas.SetTop(Flyout, top);
    }

    private void HideFlyout() => Flyout.Visibility = Visibility.Collapsed;

    private void UpdateModeButtons()
    {
        _suppress = true;
        ModeRectangle.IsChecked = _mode == SelectionMode.Rectangle;
        ModeFreeform.IsChecked = _mode == SelectionMode.Freeform;
        ModeWindow.IsChecked = _mode == SelectionMode.Window;
        ModeFullScreen.IsChecked = _mode == SelectionMode.FullScreen;
        _suppress = false;
    }

    private void UpdateToolButtons()
    {
        _suppress = true;
        ToolPen.IsChecked = _tool == QuickMarkupTool.Pen;
        ToolHighlighter.IsChecked = _tool == QuickMarkupTool.Highlighter;
        ToolShape.IsChecked = _tool == QuickMarkupTool.Shape;
        ToolEraser.IsChecked = _tool == QuickMarkupTool.Eraser;
        ToolPen.IsEnabled = _markupEnabled;
        ToolHighlighter.IsEnabled = _markupEnabled;
        ToolShape.IsEnabled = _markupEnabled;
        ToolEraser.IsEnabled = _markupEnabled;
        _suppress = false;
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        var enabled = _markupEnabled;
        UndoButton.IsEnabled = enabled && _canUndo;
        RedoButton.IsEnabled = enabled && _canRedo;
        ClearButton.IsEnabled = enabled && _hasAnnotations;
    }
}
