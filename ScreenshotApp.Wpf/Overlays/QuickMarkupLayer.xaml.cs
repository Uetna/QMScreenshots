using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Слой быстрой разметки оверлея. Координаты — DIP монитора; слой не перехватывает мышь,
/// оверлей передаёт ему жесты через <see cref="Begin"/>/<see cref="Update"/>/<see cref="End"/>.
/// </summary>
public partial class QuickMarkupLayer : UserControl
{
    private const double MinShapeSize = 3;
    private const double NumberDiameter = 22;
    private const double DefaultThickness = 3;
    private const double MinThickness = 1;
    private const double MaxThickness = 20;

    private static readonly Color DefaultColor = Color.FromRgb(0xEF, 0x44, 0x44);

    private readonly List<MarkupItem> _items = new();
    private readonly List<MarkupItem> _history = new();

    private int _historyIndex;
    private int _nextNumber = 1;
    private QuickMarkupTool _tool;
    private Color _color = DefaultColor;
    private double _thickness = DefaultThickness;
    private MarkupItem? _preview;
    private Point _start;
    private Rect _shapeRect;

    public QuickMarkupLayer()
    {
        InitializeComponent();

        _tool = QuickMarkupTool.Rectangle;
    }

    public event EventHandler? HistoryChanged;

    public QuickMarkupTool Tool => _tool;

    public Color Color => _color;

    public double Thickness => _thickness;

    public bool HasAnnotations => _items.Count > 0;

    public bool CanUndo => _historyIndex > 0;

    public bool CanRedo => _historyIndex < _history.Count;

    public bool IsDrawing => _preview is not null;

    public void SetBounds(double width, double height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        AnnotationLayer.Width = Width;
        AnnotationLayer.Height = Height;
    }

    public void SetTool(QuickMarkupTool tool)
    {
        if (IsDrawing)
        {
            Cancel();
        }

        _tool = tool;
    }

    public void SetColor(Color color)
    {
        _color = color;
    }

    public void SetThickness(double thickness)
    {
        _thickness = Math.Clamp(thickness, MinThickness, MaxThickness);
    }

    public void SetClip(Rect rect)
    {
        Clip = rect.IsEmpty || rect.Width <= 0 || rect.Height <= 0
            ? null
            : new RectangleGeometry(rect);
    }

    public void Clear()
    {
        Cancel();
        _items.Clear();
        _history.Clear();
        _historyIndex = 0;
        _nextNumber = 1;
        AnnotationLayer.Children.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (_historyIndex == 0)
        {
            return;
        }

        var item = _history[_historyIndex - 1];
        _historyIndex--;
        RemoveItem(item);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (_historyIndex >= _history.Count)
        {
            return;
        }

        var item = _history[_historyIndex];
        _historyIndex++;
        AddItem(item);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Begin(Point point)
    {
        Cancel();

        var clamped = Clamp(point);
        _start = clamped;
        _shapeRect = new Rect(clamped, clamped);

        switch (_tool)
        {
            case QuickMarkupTool.Line:
                BeginLine(clamped);
                break;
            case QuickMarkupTool.Rectangle:
            case QuickMarkupTool.Ellipse:
                BeginBox(clamped);
                break;
            case QuickMarkupTool.Arrow:
                BeginArrow(clamped);
                break;
            case QuickMarkupTool.Number:
                PlaceNumber(clamped);
                break;
        }
    }

    public void Update(Point point)
    {
        if (_preview is null)
        {
            return;
        }

        var clamped = Clamp(point);

        switch (_tool)
        {
            case QuickMarkupTool.Line:
                UpdateLine(clamped);
                break;
            case QuickMarkupTool.Rectangle:
            case QuickMarkupTool.Ellipse:
                UpdateBox(clamped);
                break;
            case QuickMarkupTool.Arrow:
                UpdateArrow(clamped);
                break;
        }
    }

    public void End()
    {
        if (_preview is null)
        {
            return;
        }

        var item = _preview;
        _preview = null;

        if (_tool is QuickMarkupTool.Line or QuickMarkupTool.Arrow)
        {
            if (Math.Abs(_shapeRect.Width) < MinShapeSize && Math.Abs(_shapeRect.Height) < MinShapeSize)
            {
                AnnotationLayer.Children.Remove(item.Element);
                return;
            }
        }
        else if (_tool is QuickMarkupTool.Rectangle or QuickMarkupTool.Ellipse)
        {
            if (_shapeRect.Width < MinShapeSize || _shapeRect.Height < MinShapeSize)
            {
                AnnotationLayer.Children.Remove(item.Element);
                return;
            }
        }

        Commit(item);
    }

    public void Cancel()
    {
        if (_preview is not null)
        {
            AnnotationLayer.Children.Remove(_preview.Element);
            _preview = null;
        }
    }

    /// <summary>
    /// Рендерит слой в физические пиксели и обрезает по выделению.
    /// Возвращает <c>null</c>, если разметки нет.
    /// </summary>
    public CapturedImage? RenderMarkup(MonitorInfo monitor, PixelRect selection)
    {
        ArgumentNullException.ThrowIfNull(monitor);

        if (!HasAnnotations || selection.IsEmpty)
        {
            return null;
        }

        var width = Width > 0 ? Width : monitor.Bounds.Width / monitor.ScaleX;
        var height = Height > 0 ? Height : monitor.Bounds.Height / monitor.ScaleY;

        // Принудительный проход раскладки: элементы, добавленные перед захватом,
        // иначе останутся с нулевым RenderSize и не попадут в RenderTargetBitmap.
        AnnotationLayer.Measure(new Size(width, height));
        AnnotationLayer.Arrange(new Rect(0, 0, width, height));
        AnnotationLayer.UpdateLayout();

        // Размер рендера берём из физических границ монитора, а DPI — из отношения
        // «физические пиксели / DIP слоя», чтобы не потерять крайний пиксель при округлении.
        var pixelWidth = Math.Max(1, monitor.Bounds.Width);
        var pixelHeight = Math.Max(1, monitor.Bounds.Height);
        var dpiX = pixelWidth / width * 96.0;
        var dpiY = pixelHeight / height * 96.0;

        var full = QuickMarkupRenderer.RenderToCapturedImage(
            AnnotationLayer,
            pixelWidth,
            pixelHeight,
            dpiX,
            dpiY);

        var local = new PixelRect(
            selection.X - monitor.Bounds.X,
            selection.Y - monitor.Bounds.Y,
            selection.Width,
            selection.Height);

        return BitmapCropper.Crop(full, local);
    }

    internal void AddSampleForTest()
    {
        if (AnnotationLayer.ActualWidth <= 0 && Width > 0)
        {
            AnnotationLayer.Measure(new Size(Width, Height));
            AnnotationLayer.Arrange(new Rect(0, 0, Width, Height));
        }

        var width = Math.Max(AnnotationLayer.ActualWidth, Width);
        var height = Math.Max(AnnotationLayer.ActualHeight, Height);
        var brush = CreateFrozenBrush(_color);

        var rectangle = new Rectangle
        {
            Width = width * 0.32,
            Height = height * 0.22,
            Stroke = brush,
            StrokeThickness = _thickness,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(rectangle, width * 0.18);
        Canvas.SetTop(rectangle, height * 0.2);
        var rectangleItem = new MarkupItem(
            rectangle,
            new Rect(width * 0.18, height * 0.2, width * 0.32, height * 0.22));
        AnnotationLayer.Children.Add(rectangle);
        Commit(rectangleItem);

        var start = new Point(width * 0.25, height * 0.75);
        var end = new Point(width * 0.65, height * 0.55);
        var arrow = CreateArrow(start, end, brush, _thickness);
        AnnotationLayer.Children.Add(arrow);
        Commit(new MarkupItem(arrow, Inflate(new Rect(start, end), _thickness + 2)));

        var numberPoint = new Point(width * 0.75, height * 0.35);
        PlaceNumber(numberPoint);
    }

    private void BeginLine(Point point)
    {
        var line = new Line
        {
            X1 = point.X,
            Y1 = point.Y,
            X2 = point.X,
            Y2 = point.Y,
            Stroke = CreateFrozenBrush(_color),
            StrokeThickness = _thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };

        AnnotationLayer.Children.Add(line);
        _preview = new MarkupItem(line, new Rect(point, point), _thickness + 2);
    }

    private void UpdateLine(Point point)
    {
        if (_preview?.Element is not Line line)
        {
            return;
        }

        line.X2 = point.X;
        line.Y2 = point.Y;
        _shapeRect = NormalizeRect(_start, point);
        _preview = _preview with { Bounds = Inflate(_shapeRect, _preview.Padding) };
    }

    private void BeginBox(Point point)
    {
        System.Windows.Shapes.Shape shape = _tool == QuickMarkupTool.Ellipse
            ? new Ellipse()
            : new Rectangle();

        shape.Stroke = CreateFrozenBrush(_color);
        shape.StrokeThickness = _thickness;
        shape.Fill = Brushes.Transparent;
        shape.IsHitTestVisible = false;

        Canvas.SetLeft(shape, point.X);
        Canvas.SetTop(shape, point.Y);

        AnnotationLayer.Children.Add(shape);
        _preview = new MarkupItem(shape, new Rect(point, point), _thickness + 2);
    }

    private void UpdateBox(Point point)
    {
        if (_preview is null)
        {
            return;
        }

        var rect = NormalizeRect(_start, point);
        _shapeRect = rect;
        Canvas.SetLeft(_preview.Element, rect.X);
        Canvas.SetTop(_preview.Element, rect.Y);
        _preview.Element.Width = rect.Width;
        _preview.Element.Height = rect.Height;
        _preview = _preview with { Bounds = Inflate(rect, _preview.Padding) };
    }

    private void BeginArrow(Point point)
    {
        var arrow = CreateArrow(point, point, CreateFrozenBrush(_color), _thickness);
        AnnotationLayer.Children.Add(arrow);
        _preview = new MarkupItem(arrow, new Rect(point, point), _thickness + 6);
    }

    private void UpdateArrow(Point point)
    {
        if (_preview?.Element is not Canvas container || container.Children.Count < 2)
        {
            return;
        }

        var line = (Line)container.Children[0];
        var head = (Polygon)container.Children[1];

        line.X2 = point.X;
        line.Y2 = point.Y;
        UpdateArrowHead(head, _start, point);

        _shapeRect = NormalizeRect(_start, point);
        _preview = _preview with { Bounds = Inflate(_shapeRect, _preview.Padding) };
    }

    private void PlaceNumber(Point point)
    {
        var brush = CreateFrozenBrush(_color);
        var badge = new Grid
        {
            Width = NumberDiameter,
            Height = NumberDiameter,
            IsHitTestVisible = false,
        };

        badge.Children.Add(new Ellipse
        {
            Fill = brush,
            Stroke = Brushes.White,
            StrokeThickness = 1,
        });

        badge.Children.Add(new TextBlock
        {
            Text = _nextNumber.ToString(CultureInfo.InvariantCulture),
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var rect = new Rect(
            point.X - NumberDiameter / 2,
            point.Y - NumberDiameter / 2,
            NumberDiameter,
            NumberDiameter);

        Canvas.SetLeft(badge, rect.X);
        Canvas.SetTop(badge, rect.Y);
        AnnotationLayer.Children.Add(badge);
        _nextNumber++;
        _shapeRect = rect;
        Commit(new MarkupItem(badge, rect));
    }

    private void Commit(MarkupItem item)
    {
        AddItem(item);
        AppendHistory(item);
    }

    private void AppendHistory(MarkupItem item)
    {
        if (_historyIndex < _history.Count)
        {
            _history.RemoveRange(_historyIndex, _history.Count - _historyIndex);
        }

        _history.Add(item);
        _historyIndex = _history.Count;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void AddItem(MarkupItem item)
    {
        if (!_items.Contains(item))
        {
            _items.Add(item);
        }

        if (!AnnotationLayer.Children.Contains(item.Element))
        {
            AnnotationLayer.Children.Add(item.Element);
        }
    }

    private void RemoveItem(MarkupItem item)
    {
        _items.Remove(item);
        AnnotationLayer.Children.Remove(item.Element);
    }

    private Point Clamp(Point point)
    {
        var width = Width > 0 ? Width : double.PositiveInfinity;
        var height = Height > 0 ? Height : double.PositiveInfinity;
        return new Point(Math.Clamp(point.X, 0, width), Math.Clamp(point.Y, 0, height));
    }

    private static Canvas CreateArrow(Point start, Point end, Brush brush, double thickness)
    {
        var container = new Canvas { IsHitTestVisible = false };
        var line = new Line
        {
            X1 = start.X,
            Y1 = start.Y,
            X2 = end.X,
            Y2 = end.Y,
            Stroke = brush,
            StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        var head = new Polygon
        {
            Fill = brush,
            Stroke = brush,
            StrokeThickness = 1,
        };

        UpdateArrowHead(head, start, end);
        container.Children.Add(line);
        container.Children.Add(head);
        return container;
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

        head.Points.Clear();
        head.Points.Add(new Point(end.X, end.Y));
        head.Points.Add(new Point(baseX - uy * headWidth / 2, baseY + ux * headWidth / 2));
        head.Points.Add(new Point(baseX + uy * headWidth / 2, baseY - ux * headWidth / 2));
    }

    private static Rect NormalizeRect(Point first, Point second)
    {
        var x = Math.Min(first.X, second.X);
        var y = Math.Min(first.Y, second.Y);
        return new Rect(x, y, Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
    }

    private static Rect Inflate(Rect rect, double value)
    {
        if (rect.IsEmpty)
        {
            return rect;
        }

        rect.Inflate(value, value);
        return rect;
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record MarkupItem(FrameworkElement Element, Rect Bounds, double Padding = 0);
}
