using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Нижняя панель оверлея в стиле Snipping Tool: захват, режимы выделения,
/// инструменты разметки, цвет, толщина и история. Флайауты рисуются внутри окна оверлея.
/// </summary>
public partial class CaptureToolbar : UserControl
{
    private static readonly QuickMarkupTool[] ToolOrder =
    {
        QuickMarkupTool.Line,
        QuickMarkupTool.Rectangle,
        QuickMarkupTool.Ellipse,
        QuickMarkupTool.Arrow,
        QuickMarkupTool.Number,
    };

    private static readonly (Color Color, string Name)[] Palette =
    {
        (Color.FromRgb(0xEF, 0x44, 0x44), "Красный"),
        (Color.FromRgb(0xF9, 0x73, 0x16), "Оранжевый"),
        (Color.FromRgb(0xEA, 0xB3, 0x08), "Жёлтый"),
        (Color.FromRgb(0x22, 0xC5, 0x5E), "Зелёный"),
        (Color.FromRgb(0x06, 0xB6, 0xD4), "Бирюзовый"),
        (Color.FromRgb(0x3B, 0x82, 0xF6), "Синий"),
        (Color.FromRgb(0xA8, 0x55, 0xF7), "Фиолетовый"),
        (Color.FromRgb(0xFF, 0xFF, 0xFF), "Белый"),
        (Color.FromRgb(0x11, 0x11, 0x11), "Чёрный"),
    };


    private bool _suppress;
    private bool _markupEnabled = true;
    private bool _captureEnabled = true;
    private bool _canUndo;
    private bool _canRedo;
    private bool _hasAnnotations;
    private SelectionMode _mode = SelectionMode.Rectangle;
    private QuickMarkupTool _tool = QuickMarkupTool.Rectangle;
    private Color _color = Color.FromRgb(0xEF, 0x44, 0x44);
    private double _thickness = 3;

    public CaptureToolbar()
    {
        InitializeComponent();
        UpdateModeButtons();
        UpdateToolButtons();
        UpdateColorVisual();
        UpdateThicknessVisual();
        UpdateHistoryButtons();
    }

    public event EventHandler<CaptureAction>? CaptureRequested;

    public event EventHandler<SelectionMode>? ModeChanged;

    public event EventHandler<QuickMarkupTool>? ToolChanged;

    public event EventHandler<Color>? ColorChanged;

    public event EventHandler<double>? ThicknessChanged;

    public event EventHandler? UndoRequested;

    public event EventHandler? RedoRequested;

    public event EventHandler? ClearRequested;

    public SelectionMode Mode => _mode;

    public QuickMarkupTool Tool => _tool;

    public Color Color => _color;

    public double Thickness => _thickness;

    public bool MarkupEnabled => _markupEnabled;

    /// <summary>Флайаут открывается вниз, если панель оказалась над выделением.</summary>
    public bool FlyoutOpensBelow { get; set; }

    public bool IsFlyoutOpen => Flyout.Visibility == Visibility.Visible;

    /// <summary>
    /// Проверяет, что нажатие пришлось на область-захват для перемещения панели.
    /// </summary>
    public bool IsDragGripSource(object? source)
    {
        var current = source as DependencyObject;

        while (current is not null && !ReferenceEquals(current, this))
        {
            if (ReferenceEquals(current, DragGrip))
            {
                return true;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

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

    public void SetColor(Color color)
    {
        _color = color;
        UpdateColorVisual();
    }

    public void SetThickness(double thickness)
    {
        _thickness = Math.Clamp(thickness, 1, 24);
        UpdateThicknessVisual();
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

    public void CloseFlyouts()
    {
        Flyout.Visibility = Visibility.Collapsed;
        FlyoutItems.Children.Clear();
    }

    internal void OpenCaptureMenuForTest()
    {
        UpdateLayout();
        OnCaptureMenuClick(this, new RoutedEventArgs());
        Flyout.UpdateLayout();
    }

    internal void OpenToolsMenuForTest()
    {
        UpdateLayout();
        OnToolPickerClick(this, new RoutedEventArgs());
        Flyout.UpdateLayout();
    }

    internal void OpenColorMenuForTest()
    {
        UpdateLayout();
        OnColorClick(this, new RoutedEventArgs());
        Flyout.UpdateLayout();
    }

    internal void OpenThicknessMenuForTest()
    {
        UpdateLayout();
        OnThicknessClick(this, new RoutedEventArgs());
        Flyout.UpdateLayout();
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

    private void OnQuickToolClick(object sender, RoutedEventArgs e)
    {
        if (_suppress)
        {
            return;
        }

        var tool = ReferenceEquals(sender, ToolPenButton) ? QuickMarkupTool.Pen
            : ReferenceEquals(sender, ToolHighlighterButton) ? QuickMarkupTool.Highlighter
            : ReferenceEquals(sender, ToolTextButton) ? QuickMarkupTool.Text
            : ReferenceEquals(sender, ToolBlurButton) ? QuickMarkupTool.Blur
            : QuickMarkupTool.Eraser;

        ApplyTool(tool);
    }

    private void OnToolPickerClick(object sender, RoutedEventArgs e)
    {
        if (!_markupEnabled)
        {
            return;
        }

        FlyoutItems.Children.Clear();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var tool in ToolOrder)
        {
            var button = new ToggleButton
            {
                Style = (Style)FindResource("OverlayToggle"),
                IsChecked = _tool == tool,
                ToolTip = GetToolName(tool),
                Content = CreateToolIcon(tool),
            };

            var selected = tool;
            button.Click += (_, _) =>
            {
                HideFlyout();
                ApplyTool(selected);
            };

            row.Children.Add(button);
        }

        FlyoutItems.Children.Add(row);
        ShowFlyout(ToolPickerButton);
    }

    private void OnColorClick(object sender, RoutedEventArgs e)
    {
        if (!_markupEnabled)
        {
            return;
        }

        FlyoutItems.Children.Clear();

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (color, name) in Palette)
        {
            var selected = ColorsEqual(color, _color);
            var swatch = new Grid { Width = 18, Height = 18 };
            swatch.Children.Add(new Ellipse
            {
                Width = 18,
                Height = 18,
                Stroke = selected ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
                StrokeThickness = selected ? 2 : 1,
            });
            swatch.Children.Add(new Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = new SolidColorBrush(color),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var button = new Button
            {
                Style = (Style)FindResource("OverlayIconButton"),
                Width = 30,
                Height = 30,
                Content = swatch,
                ToolTip = name,
            };

            var chosen = color;
            button.Click += (_, _) =>
            {
                HideFlyout();
                ApplyColor(chosen);
            };

            row.Children.Add(button);
        }

        FlyoutItems.Children.Add(row);
        ShowFlyout(ColorButton);
    }

    private void OnThicknessClick(object sender, RoutedEventArgs e)
    {
        if (!_markupEnabled)
        {
            return;
        }

        FlyoutItems.Children.Clear();

        var panel = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(6, 4, 6, 2),
        };

        panel.Children.Add(new TextBlock
        {
            Text = "Толщина",
            Foreground = (Brush)FindResource("OvMuted"),
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 6),
        });

        var valueText = new TextBlock
        {
            Text = _thickness.ToString("0"),
            Foreground = (Brush)FindResource("OvText"),
            FontSize = 13,
            Width = 28,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };

        var accent = new SolidColorBrush(_color);
        accent.Freeze();

        var slider = new Slider
        {
            Style = (Style)FindResource("WinUiSlider"),
            Background = accent,
            Minimum = 1,
            Maximum = 24,
            Value = _thickness,
            Width = 150,
            IsSnapToTickEnabled = true,
            TickFrequency = 1,
            IsMoveToPointEnabled = true,
            VerticalAlignment = VerticalAlignment.Center,
        };

        slider.ValueChanged += (_, args) =>
        {
            var value = (int)Math.Round(args.NewValue);
            valueText.Text = value.ToString("0");

            if (Math.Abs(_thickness - value) > 0.01)
            {
                ApplyThickness(value);
            }
        };

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        row.Children.Add(slider);
        row.Children.Add(valueText);

        panel.Children.Add(row);
        FlyoutItems.Children.Add(panel);
        ShowFlyout(ThicknessButton);
    }

    private void OnUndoClick(object sender, RoutedEventArgs e) => UndoRequested?.Invoke(this, EventArgs.Empty);

    private void OnRedoClick(object sender, RoutedEventArgs e) => RedoRequested?.Invoke(this, EventArgs.Empty);

    private void OnClearClick(object sender, RoutedEventArgs e) => ClearRequested?.Invoke(this, EventArgs.Empty);

    private void ApplyTool(QuickMarkupTool tool)
    {
        if (!_markupEnabled)
        {
            return;
        }

        _tool = tool;
        UpdateToolButtons();
        ToolChanged?.Invoke(this, tool);
    }

    private void ApplyColor(Color color)
    {
        _color = color;
        UpdateColorVisual();
        ColorChanged?.Invoke(this, color);
    }

    private void ApplyThickness(double thickness)
    {
        _thickness = Math.Clamp(thickness, 1, 24);
        UpdateThicknessVisual();
        ThicknessChanged?.Invoke(this, _thickness);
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

        // После закрытия и повторного открытия DesiredSize может остаться от прошлого
        // содержимого. Явно инвалидируем и прогоняем раскладку, затем берём ActualWidth/Height.
        Flyout.InvalidateMeasure();
        FlyoutItems.InvalidateMeasure();
        FlyoutLayer.UpdateLayout();

        var size = new Size(Flyout.ActualWidth, Flyout.ActualHeight);

        if (size.Width <= 0 || size.Height <= 0)
        {
            Flyout.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            size = Flyout.DesiredSize;
        }

        var origin = anchor.TranslatePoint(new Point(0, 0), Root);
        var maxLeft = Math.Max(0, ActualWidth - size.Width);
        var left = origin.X + anchor.ActualWidth / 2 - size.Width / 2;
        left = Math.Clamp(left, 0, maxLeft);

        // Отрицательный Top — норма: флайаут рисуется над панелью в координатах самой панели.
        // Направление выбирает оверлей через FlyoutOpensBelow по свободному месту на экране.
        var top = FlyoutOpensBelow
            ? origin.Y + anchor.ActualHeight + 6
            : origin.Y - size.Height - 6;

        Canvas.SetLeft(Flyout, left);
        Canvas.SetTop(Flyout, top);
        FlyoutLayer.UpdateLayout();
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
        ToolPickerButton.IsEnabled = _markupEnabled;
        ToolPenButton.IsEnabled = _markupEnabled;
        ToolHighlighterButton.IsEnabled = _markupEnabled;
        ToolEraserButton.IsEnabled = _markupEnabled;
        ToolTextButton.IsEnabled = _markupEnabled;
        ToolBlurButton.IsEnabled = _markupEnabled;
        ColorButton.IsEnabled = _markupEnabled;
        ThicknessButton.IsEnabled = _markupEnabled;
        ToolPenButton.IsChecked = _tool == QuickMarkupTool.Pen;
        ToolHighlighterButton.IsChecked = _tool == QuickMarkupTool.Highlighter;
        ToolEraserButton.IsChecked = _tool == QuickMarkupTool.Eraser;
        ToolTextButton.IsChecked = _tool == QuickMarkupTool.Text;
        ToolBlurButton.IsChecked = _tool == QuickMarkupTool.Blur;
        ToolIconHost.Content = CreateToolIcon(_tool);
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        var enabled = _markupEnabled;
        UndoButton.IsEnabled = enabled && _canUndo;
        RedoButton.IsEnabled = enabled && _canRedo;
        ClearButton.IsEnabled = enabled && _hasAnnotations;
    }

    private void UpdateColorVisual()
    {
        var brush = new SolidColorBrush(_color);
        brush.Freeze();
        ColorSwatch.Fill = brush;

        if (ThicknessPreview is not null)
        {
            ThicknessPreview.Background = brush;
        }
    }

    private void UpdateThicknessVisual()
    {
        var height = Math.Clamp(_thickness, 1, 14);
        ThicknessPreview.Height = height;
        ThicknessPreview.CornerRadius = new CornerRadius(height / 2);
    }

    private FrameworkElement CreateToolIcon(QuickMarkupTool tool)
    {
        if (tool == QuickMarkupTool.Number)
        {
            var grid = new Grid { Width = 16, Height = 16 };
            grid.Children.Add(new Ellipse
            {
                Stroke = (Brush)FindResource("OvText"),
                StrokeThickness = 1.4,
                Fill = Brushes.Transparent,
            });
            grid.Children.Add(new TextBlock
            {
                Text = "1",
                Foreground = (Brush)FindResource("OvText"),
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
            return grid;
        }

        var path = new Path
        {
            Style = (Style)FindResource("OverlayIconPath"),
            Data = (Geometry)FindResource(GetToolIconKey(tool)),
        };
        return path;
    }

    private static string GetToolIconKey(QuickMarkupTool tool) => tool switch
    {
        QuickMarkupTool.Line => "IconLine",
        QuickMarkupTool.Ellipse => "IconEllipse",
        QuickMarkupTool.Arrow => "IconArrow",
        QuickMarkupTool.Pen => "IconPen",
        QuickMarkupTool.Highlighter => "IconHighlighter",
        QuickMarkupTool.Eraser => "IconEraser",
        QuickMarkupTool.Text => "IconText",
        QuickMarkupTool.Blur => "IconBlur",
        _ => "IconRectangle",
    };

    private static string GetToolName(QuickMarkupTool tool) => tool switch
    {
        QuickMarkupTool.Line => "Линия",
        QuickMarkupTool.Ellipse => "Овал",
        QuickMarkupTool.Arrow => "Стрелка",
        QuickMarkupTool.Number => "Порядковый номер",
        QuickMarkupTool.Pen => "Перо",
        QuickMarkupTool.Highlighter => "Маркер",
        QuickMarkupTool.Eraser => "Ластик",
        QuickMarkupTool.Text => "Текст",
        QuickMarkupTool.Blur => "Размытие",
        _ => "Прямоугольник",
    };

    private static bool ColorsEqual(Color left, Color right) =>
        left.R == right.R && left.G == right.G && left.B == right.B;
}
