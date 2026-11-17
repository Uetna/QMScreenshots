using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Wpf.Services;

namespace ScreenshotApp.Wpf.Editor;

/// <summary>
/// Холст аннотаций поверх снимка. Все координаты — в физических пикселях изображения.
/// </summary>
public partial class AnnotationCanvas : UserControl
{
    private const double MinShapeSize = 3;

    private readonly List<FrameworkElement> _undoStack = new();
    private readonly List<FrameworkElement> _redoStack = new();

    private CapturedImage? _image;
    private BitmapSource? _backgroundSource;
    private ToolKind _tool = ToolKind.Rectangle;
    private Brush _toolBrush = Brushes.Red;
    private double _toolThickness = 4;

    private bool _isDrawing;
    private Point _startPoint;
    private FrameworkElement? _preview;
    private Shape? _previewShape;
    private Polyline? _penPreview;
    private TextBox? _activeTextBox;
    private bool _isTextCommitting;

    public AnnotationCanvas()
    {
        InitializeComponent();

        AnnotationLayer.MouseLeftButtonDown += OnMouseLeftButtonDown;
        AnnotationLayer.MouseMove += OnMouseMove;
        AnnotationLayer.MouseLeftButtonUp += OnMouseLeftButtonUp;
    }

    public event EventHandler? HistoryChanged;

    public bool CanUndo => _undoStack.Count > 0;

    public bool CanRedo => _redoStack.Count > 0;

    public ToolKind Tool
    {
        get => _tool;
        set
        {
            if (_tool == value)
            {
                return;
            }

            CommitActiveText();
            _tool = value;
        }
    }

    public Brush ToolBrush
    {
        get => _toolBrush;
        set => _toolBrush = value ?? Brushes.Red;
    }

    public double ToolThickness
    {
        get => _toolThickness;
        set => _toolThickness = Math.Clamp(value, 1, 24);
    }

    public void LoadImage(CapturedImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        _image = image;
        _backgroundSource = ImageConversion.ToBitmapSource(image);

        Width = image.Width;
        Height = image.Height;
        RootGrid.Width = image.Width;
        RootGrid.Height = image.Height;
        AnnotationLayer.Width = image.Width;
        AnnotationLayer.Height = image.Height;

        BackgroundImage.Source = _backgroundSource;
        ClearAnnotations();
    }

    public void ClearAnnotations()
    {
        CommitActiveText();
        _preview = null;
        _previewShape = null;
        _penPreview = null;
        _isDrawing = false;

        _undoStack.Clear();
        _redoStack.Clear();
        AnnotationLayer.Children.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        CommitActiveText();

        if (_undoStack.Count == 0)
        {
            return;
        }

        var element = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        AnnotationLayer.Children.Remove(element);
        _redoStack.Add(element);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        CommitActiveText();

        if (_redoStack.Count == 0)
        {
            return;
        }

        var element = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);

        if (!AnnotationLayer.Children.Contains(element))
        {
            AnnotationLayer.Children.Add(element);
        }

        _undoStack.Add(element);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public CapturedImage RenderImage()
    {
        if (_image is null || _backgroundSource is null)
        {
            throw new InvalidOperationException("Снимок не загружен в редактор.");
        }

        CommitActiveText();

        if (AnnotationLayer.Children.Count == 0)
        {
            // Без аннотаций исходный кадр уже является результатом: не тратим полный рендер и копию.
            return _image;
        }

        UpdateLayout();
        AnnotationLayer.UpdateLayout();

        var width = _image.Width;
        var height = _image.Height;

        var background = new DrawingVisual();
        using (var context = background.RenderOpen())
        {
            context.DrawImage(_backgroundSource, new Rect(0, 0, width, height));
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(background);

        if (AnnotationLayer.Children.Count > 0)
        {
            bitmap.Render(AnnotationLayer);
        }

        bitmap.Freeze();
        return ImageConversion.ToCapturedImage(bitmap, _image.DpiX, _image.DpiY, _image.HasTransparency);
    }

    internal int AnnotationCount => AnnotationLayer.Children.Count;

    internal void AddSampleAnnotationsForTest()
    {
        if (_image is null)
        {
            return;
        }

        var width = _image.Width;
        var height = _image.Height;

        var rectangle = new Rectangle
        {
            Stroke = ToolBrush,
            StrokeThickness = ToolThickness,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            Tag = ToolKind.Rectangle,
        };

        Canvas.SetLeft(rectangle, width * 0.08);
        Canvas.SetTop(rectangle, height * 0.12);
        rectangle.Width = width * 0.28;
        rectangle.Height = height * 0.24;
        AnnotationLayer.Children.Add(rectangle);
        Commit(rectangle);

        var start = new Point(width * 0.32, height * 0.72);
        var end = new Point(width * 0.58, height * 0.42);
        var container = new Canvas { IsHitTestVisible = false, Tag = ToolKind.Arrow };
        var line = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = end.X,
            Y2 = end.Y,
            Stroke = ToolBrush,
            StrokeThickness = ToolThickness,
        };
        var head = new Polygon { Fill = ToolBrush, Stroke = ToolBrush, StrokeThickness = 1 };
        UpdateArrowHead(head, start, end);
        container.Children.Add(line);
        container.Children.Add(head);
        AnnotationLayer.Children.Add(container);
        Commit(container);

        AddStep(new Point(width * 0.5, height * 0.22));

        var label = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 2, 4, 2),
            IsHitTestVisible = false,
            Tag = ToolKind.Text,
            Child = new TextBlock
            {
                Text = "Пример текста",
                Foreground = ToolBrush,
                FontSize = 24,
                FontWeight = FontWeights.SemiBold,
            },
        };

        Canvas.SetLeft(label, width * 0.08);
        Canvas.SetTop(label, height * 0.42);
        AnnotationLayer.Children.Add(label);
        Commit(label);

        var blur = CreateBlurElement(new Rect(width * 0.6, height * 0.66, width * 0.26, height * 0.18));
        if (blur is not null)
        {
            AnnotationLayer.Children.Add(blur);
            Commit(blur);
        }
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_image is null)
        {
            return;
        }

        if (_activeTextBox is not null)
        {
            CommitActiveText();
            e.Handled = true;
            return;
        }

        var point = ClampToImage(e.GetPosition(AnnotationLayer));

        switch (Tool)
        {
            case ToolKind.Text:
                BeginText(point);
                break;
            case ToolKind.Step:
                AddStep(point);
                break;
            default:
                BeginShape(point);
                break;
        }

        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDrawing || _preview is null)
        {
            return;
        }

        var point = ClampToImage(e.GetPosition(AnnotationLayer));

        switch (Tool)
        {
            case ToolKind.Rectangle:
            case ToolKind.Ellipse:
            case ToolKind.Blur:
                UpdateBoxPreview(point);
                break;
            case ToolKind.Arrow:
                UpdateArrowPreview(point);
                break;
            case ToolKind.Pen:
                UpdatePenPreview(point);
                break;
        }
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDrawing || _preview is null)
        {
            return;
        }

        var point = ClampToImage(e.GetPosition(AnnotationLayer));
        _isDrawing = false;
        AnnotationLayer.ReleaseMouseCapture();

        switch (Tool)
        {
            case ToolKind.Rectangle:
            case ToolKind.Ellipse:
                FinalizeBox();
                break;
            case ToolKind.Blur:
                FinalizeBlur();
                break;
            case ToolKind.Arrow:
                FinalizeArrow(point);
                break;
            case ToolKind.Pen:
                FinalizePen();
                break;
        }

        _preview = null;
        _previewShape = null;
        _penPreview = null;
        e.Handled = true;
    }

    private void BeginShape(Point point)
    {
        _isDrawing = true;
        _startPoint = point;

        switch (Tool)
        {
            case ToolKind.Rectangle:
            {
                var rectangle = new Rectangle
                {
                    Stroke = ToolBrush,
                    StrokeThickness = ToolThickness,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false,
                    RadiusX = 2,
                    RadiusY = 2,
                    Tag = ToolKind.Rectangle,
                };
                Canvas.SetLeft(rectangle, point.X);
                Canvas.SetTop(rectangle, point.Y);
                AnnotationLayer.Children.Add(rectangle);
                _preview = rectangle;
                _previewShape = rectangle;
                break;
            }

            case ToolKind.Ellipse:
            {
                var ellipse = new Ellipse
                {
                    Stroke = ToolBrush,
                    StrokeThickness = ToolThickness,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false,
                    Tag = ToolKind.Ellipse,
                };
                Canvas.SetLeft(ellipse, point.X);
                Canvas.SetTop(ellipse, point.Y);
                AnnotationLayer.Children.Add(ellipse);
                _preview = ellipse;
                _previewShape = ellipse;
                break;
            }

            case ToolKind.Arrow:
            {
                var container = new Canvas { IsHitTestVisible = false, Tag = ToolKind.Arrow };
                var line = new Line
                {
                    Stroke = ToolBrush,
                    StrokeThickness = ToolThickness,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };
                var head = new Polygon
                {
                    Fill = ToolBrush,
                    Stroke = ToolBrush,
                    StrokeThickness = 1,
                };
                container.Children.Add(line);
                container.Children.Add(head);
                AnnotationLayer.Children.Add(container);
                _preview = container;
                break;
            }

            case ToolKind.Pen:
            {
                var polyline = new Polyline
                {
                    Stroke = ToolBrush,
                    StrokeThickness = ToolThickness,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false,
                    Tag = ToolKind.Pen,
                };
                polyline.Points.Add(point);
                AnnotationLayer.Children.Add(polyline);
                _preview = polyline;
                _penPreview = polyline;
                break;
            }

            case ToolKind.Blur:
            {
                var rectangle = new Rectangle
                {
                    Stroke = new SolidColorBrush(Color.FromRgb(59, 130, 246)),
                    StrokeThickness = 1.5,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Fill = new SolidColorBrush(Color.FromArgb(30, 59, 130, 246)),
                    IsHitTestVisible = false,
                    Tag = ToolKind.Blur,
                };
                Canvas.SetLeft(rectangle, point.X);
                Canvas.SetTop(rectangle, point.Y);
                AnnotationLayer.Children.Add(rectangle);
                _preview = rectangle;
                _previewShape = rectangle;
                break;
            }
        }

        AnnotationLayer.CaptureMouse();
    }

    private void UpdateBoxPreview(Point point)
    {
        if (_previewShape is null)
        {
            return;
        }

        var rect = NormalizeRect(_startPoint, point);
        Canvas.SetLeft(_previewShape, rect.X);
        Canvas.SetTop(_previewShape, rect.Y);
        _previewShape.Width = rect.Width;
        _previewShape.Height = rect.Height;
    }

    private void UpdateArrowPreview(Point point)
    {
        if (_preview is not Canvas container || container.Children.Count < 2)
        {
            return;
        }

        if (container.Children[0] is not Line line || container.Children[1] is not Polygon head)
        {
            return;
        }

        line.X1 = _startPoint.X;
        line.Y1 = _startPoint.Y;
        line.X2 = point.X;
        line.Y2 = point.Y;

        UpdateArrowHead(head, _startPoint, point);
    }

    private void UpdatePenPreview(Point point)
    {
        if (_penPreview is null)
        {
            return;
        }

        if (_penPreview.Points.Count > 0)
        {
            var last = _penPreview.Points[^1];
            if (Math.Abs(last.X - point.X) < 1.5 && Math.Abs(last.Y - point.Y) < 1.5)
            {
                return;
            }
        }

        _penPreview.Points.Add(point);
    }

    private void FinalizeBox()
    {
        if (_previewShape is null || _preview is null)
        {
            return;
        }

        if (_previewShape.Width < MinShapeSize || _previewShape.Height < MinShapeSize)
        {
            AnnotationLayer.Children.Remove(_preview);
            return;
        }

        Commit(_preview);
    }

    private void FinalizeBlur()
    {
        if (_previewShape is null || _preview is null || _image is null)
        {
            return;
        }

        var rect = new Rect(
            Canvas.GetLeft(_previewShape),
            Canvas.GetTop(_previewShape),
            _previewShape.Width,
            _previewShape.Height);

        AnnotationLayer.Children.Remove(_preview);
        _preview = null;
        _previewShape = null;

        if (rect.Width < 6 || rect.Height < 6)
        {
            return;
        }

        var blur = CreateBlurElement(rect);
        if (blur is not null)
        {
            AnnotationLayer.Children.Add(blur);
            Commit(blur);
        }
    }

    private void FinalizeArrow(Point point)
    {
        if (_preview is not Canvas container)
        {
            return;
        }

        var distance = (point - _startPoint).Length;
        if (distance < 8)
        {
            AnnotationLayer.Children.Remove(container);
            return;
        }

        Commit(container);
    }

    private void FinalizePen()
    {
        if (_penPreview is null || _preview is null)
        {
            return;
        }

        if (_penPreview.Points.Count < 2)
        {
            AnnotationLayer.Children.Remove(_preview);
            return;
        }

        Commit(_preview);
    }

    private void BeginText(Point point)
    {
        var box = new TextBox
        {
            MinWidth = 140,
            FontSize = 24,
            FontWeight = FontWeights.SemiBold,
            Foreground = ToolBrush,
            CaretBrush = ToolBrush,
            Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
            BorderBrush = ToolBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            AcceptsReturn = false,
        };

        Canvas.SetLeft(box, Math.Min(point.X, Math.Max(0, (_image?.Width ?? 0) - 160)));
        Canvas.SetTop(box, Math.Min(point.Y, Math.Max(0, (_image?.Height ?? 0) - 36)));
        AnnotationLayer.Children.Add(box);
        _activeTextBox = box;

        box.KeyDown += OnTextBoxKeyDown;
        box.LostFocus += OnTextBoxLostFocus;
        box.Focus();
    }

    private void OnTextBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitActiveText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelActiveText();
            e.Handled = true;
        }
    }

    private void OnTextBoxLostFocus(object sender, RoutedEventArgs e)
    {
        if (!_isTextCommitting)
        {
            CommitActiveText();
        }
    }

    private void CommitActiveText()
    {
        if (_activeTextBox is null || _isTextCommitting)
        {
            return;
        }

        _isTextCommitting = true;

        try
        {
            var box = _activeTextBox;
            _activeTextBox = null;

            box.KeyDown -= OnTextBoxKeyDown;
            box.LostFocus -= OnTextBoxLostFocus;

            var text = box.Text?.Trim();
            var left = Canvas.GetLeft(box);
            var top = Canvas.GetTop(box);
            AnnotationLayer.Children.Remove(box);

            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var label = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(4, 2, 4, 2),
                IsHitTestVisible = false,
                Tag = ToolKind.Text,
                Child = new TextBlock
                {
                    Text = text,
                    Foreground = ToolBrush,
                    FontSize = 24,
                    FontWeight = FontWeights.SemiBold,
                },
            };

            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            AnnotationLayer.Children.Add(label);
            Commit(label);
        }
        finally
        {
            _isTextCommitting = false;
        }
    }

    private void CancelActiveText()
    {
        if (_activeTextBox is null)
        {
            return;
        }

        _isTextCommitting = true;

        try
        {
            var box = _activeTextBox;
            _activeTextBox = null;
            box.KeyDown -= OnTextBoxKeyDown;
            box.LostFocus -= OnTextBoxLostFocus;
            AnnotationLayer.Children.Remove(box);
        }
        finally
        {
            _isTextCommitting = false;
        }
    }

    private void AddStep(Point point)
    {
        var size = 26 + ToolThickness * 2;
        var number = _undoStack.Count(element => element.Tag is ToolKind.Step) + 1;

        var grid = new Grid
        {
            Width = size,
            Height = size,
            IsHitTestVisible = false,
            Tag = ToolKind.Step,
        };

        grid.Children.Add(new Ellipse
        {
            Fill = ToolBrush,
            Stroke = Brushes.White,
            StrokeThickness = 1.5,
        });

        grid.Children.Add(new TextBlock
        {
            Text = number.ToString(),
            Foreground = Brushes.White,
            FontSize = size * 0.48,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Center,
        });

        Canvas.SetLeft(grid, point.X - size / 2);
        Canvas.SetTop(grid, point.Y - size / 2);
        AnnotationLayer.Children.Add(grid);
        Commit(grid);
    }

    private FrameworkElement? CreateBlurElement(Rect rect)
    {
        if (_backgroundSource is null || _image is null)
        {
            return null;
        }

        var x = Math.Clamp((int)Math.Floor(rect.X), 0, _image.Width - 1);
        var y = Math.Clamp((int)Math.Floor(rect.Y), 0, _image.Height - 1);
        var width = Math.Clamp((int)Math.Ceiling(rect.Width), 1, _image.Width - x);
        var height = Math.Clamp((int)Math.Ceiling(rect.Height), 1, _image.Height - y);

        const int padding = 24;
        var paddedX = Math.Max(0, x - padding);
        var paddedY = Math.Max(0, y - padding);
        var paddedRight = Math.Min(_image.Width, x + width + padding);
        var paddedBottom = Math.Min(_image.Height, y + height + padding);
        var paddedWidth = paddedRight - paddedX;
        var paddedHeight = paddedBottom - paddedY;

        if (paddedWidth <= 0 || paddedHeight <= 0)
        {
            return null;
        }

        var crop = new CroppedBitmap(_backgroundSource, new Int32Rect(paddedX, paddedY, paddedWidth, paddedHeight));
        crop.Freeze();

        var image = new Image
        {
            Source = crop,
            Width = paddedWidth,
            Height = paddedHeight,
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            Effect = new BlurEffect
            {
                Radius = 12,
                KernelType = KernelType.Gaussian,
                RenderingBias = RenderingBias.Performance,
            },
        };

        var inner = new Canvas
        {
            Width = paddedWidth,
            Height = paddedHeight,
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(image, paddedX - x);
        Canvas.SetTop(image, paddedY - y);
        inner.Children.Add(image);

        var host = new Border
        {
            Width = width,
            Height = height,
            Clip = new RectangleGeometry(new Rect(0, 0, width, height)),
            Background = Brushes.Transparent,
            IsHitTestVisible = false,
            Tag = ToolKind.Blur,
            Child = inner,
        };

        Canvas.SetLeft(host, x);
        Canvas.SetTop(host, y);
        return host;
    }

    private static void UpdateArrowHead(Polygon head, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);

        if (length < 0.001)
        {
            head.Points.Clear();
            return;
        }

        var ux = dx / length;
        var uy = dy / length;
        var headLength = Math.Clamp(length * 0.28, 12, 34);
        var headWidth = headLength * 0.62;

        var baseX = end.X - ux * headLength;
        var baseY = end.Y - uy * headLength;
        var perpendicularX = -uy;
        var perpendicularY = ux;

        head.Points.Clear();
        head.Points.Add(new Point(end.X, end.Y));
        head.Points.Add(new Point(baseX + perpendicularX * headWidth / 2, baseY + perpendicularY * headWidth / 2));
        head.Points.Add(new Point(baseX - perpendicularX * headWidth / 2, baseY - perpendicularY * headWidth / 2));
    }

    private void Commit(FrameworkElement element)
    {
        _undoStack.Add(element);
        _redoStack.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private Point ClampToImage(Point point)
    {
        var width = _image?.Width ?? 0;
        var height = _image?.Height ?? 0;
        return new Point(Math.Clamp(point.X, 0, width), Math.Clamp(point.Y, 0, height));
    }

    private static Rect NormalizeRect(Point first, Point second)
    {
        var x = Math.Min(first.X, second.X);
        var y = Math.Min(first.Y, second.Y);
        return new Rect(x, y, Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
    }
}
