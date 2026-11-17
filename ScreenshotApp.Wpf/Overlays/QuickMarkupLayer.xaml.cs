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
    private const double PenThickness = 3;
    private const double HighlighterThickness = 14;
    private const double ShapeThickness = 3;
    private const double PenBrushOpacity = 0.35;
    private const double MinPointDistance = 1.5;
    private const double MinShapeSize = 3;

    private static readonly Brush PenBrush = CreateFrozen(Color.FromRgb(0xEF, 0x44, 0x44));
    private static readonly Brush HighlighterBrush = CreateFrozen(Color.FromRgb(0xF5, 0x9E, 0x0B));

    private readonly List<MarkupItem> _items = new();
    private readonly List<HistoryEntry> _history = new();

    private int _historyIndex;
    private QuickMarkupTool _tool = QuickMarkupTool.None;
    private ShapeKind _shape = ShapeKind.Rectangle;
    private MarkupItem? _preview;
    private List<Point>? _previewPoints;
    private Point _start;
    private Rect _shapeRect;
    private bool _erasing;

    public QuickMarkupLayer()
    {
        InitializeComponent();
    }

    public event EventHandler? HistoryChanged;

    public QuickMarkupTool Tool => _tool;

    public ShapeKind Shape => _shape;

    public bool HasAnnotations => _items.Count > 0;

    public bool CanUndo => _historyIndex > 0;

    public bool CanRedo => _historyIndex < _history.Count;

    public bool IsDrawing => _preview is not null || _erasing;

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

    public void SetShape(ShapeKind shape, bool activateTool)
    {
        _shape = shape;
        if (activateTool)
        {
            SetTool(QuickMarkupTool.Shape);
        }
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
        AnnotationLayer.Children.Clear();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Undo()
    {
        if (_historyIndex == 0)
        {
            return;
        }

        var entry = _history[_historyIndex - 1];
        _historyIndex--;

        if (entry is AddEntry add)
        {
            RemoveItem(add.Item);
        }
        else if (entry is EraseEntry erase)
        {
            InsertItem(erase.Item, erase.Index);
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Redo()
    {
        if (_historyIndex >= _history.Count)
        {
            return;
        }

        var entry = _history[_historyIndex];
        _historyIndex++;

        if (entry is AddEntry add)
        {
            AddItem(add.Item);
        }
        else if (entry is EraseEntry erase)
        {
            RemoveItem(erase.Item);
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Begin(Point point)
    {
        Cancel();

        var clamped = Clamp(point);
        _start = clamped;

        switch (_tool)
        {
            case QuickMarkupTool.Pen:
            case QuickMarkupTool.Highlighter:
                BeginStroke(clamped);
                break;
            case QuickMarkupTool.Shape:
                BeginShape(clamped);
                break;
            case QuickMarkupTool.Eraser:
                _erasing = true;
                EraseAt(clamped);
                break;
        }
    }

    public void Update(Point point)
    {
        var clamped = Clamp(point);

        if (_erasing)
        {
            EraseAt(clamped);
            return;
        }

        if (_preview is null)
        {
            return;
        }

        switch (_tool)
        {
            case QuickMarkupTool.Pen:
            case QuickMarkupTool.Highlighter:
                UpdateStroke(clamped);
                break;
            case QuickMarkupTool.Shape:
                UpdateShape(clamped);
                break;
        }
    }

    public void End()
    {
        _erasing = false;

        if (_preview is null)
        {
            return;
        }

        var item = _preview;
        _preview = null;
        _previewPoints = null;

        if (_tool is QuickMarkupTool.Pen or QuickMarkupTool.Highlighter)
        {
            var polyline = (Polyline)item.Element;
            if (polyline.Points.Count < 2)
            {
                AnnotationLayer.Children.Remove(item.Element);
                return;
            }

            Commit(item with { Bounds = Inflate(BoundsOf(polyline.Points), PenThickness / 2 + 2) });
            return;
        }

        if (item.Element is Canvas container && container.Children.Count >= 2 && container.Children[0] is Line line)
        {
            if (Math.Abs(line.X2 - line.X1) < MinShapeSize && Math.Abs(line.Y2 - line.Y1) < MinShapeSize)
            {
                AnnotationLayer.Children.Remove(item.Element);
                return;
            }
        }
        else if (_shapeRect.Width < MinShapeSize || _shapeRect.Height < MinShapeSize)
        {
            AnnotationLayer.Children.Remove(item.Element);
            return;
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

        _previewPoints = null;
        _erasing = false;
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

        var rectangle = new Rectangle
        {
            Width = width * 0.32,
            Height = height * 0.22,
            Stroke = PenBrush,
            StrokeThickness = ShapeThickness,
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
        var arrow = CreateArrow(start, end, PenBrush, PenBrushOpacity, ShapeThickness);
        AnnotationLayer.Children.Add(arrow);
        Commit(new MarkupItem(arrow, Inflate(new Rect(start, end), ShapeThickness + 2)));
    }

    private void BeginStroke(Point point)
    {
        var opacity = _tool == QuickMarkupTool.Highlighter ? PenBrushOpacity : 1.0;
        var thickness = _tool == QuickMarkupTool.Highlighter ? HighlighterThickness : PenThickness;
        var brush = _tool == QuickMarkupTool.Highlighter ? HighlighterBrush : PenBrush;

        var polyline = new Polyline
        {
            Stroke = brush,
            StrokeThickness = thickness,
            Opacity = opacity,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        polyline.Points.Add(point);

        AnnotationLayer.Children.Add(polyline);

        _previewPoints = new List<Point> { point };
        _preview = new MarkupItem(polyline, new Rect(point, point));
    }

    private void UpdateStroke(Point point)
    {
        if (_preview is not { Element: Polyline polyline } || _previewPoints is null)
        {
            return;
        }

        var last = _previewPoints[^1];
        if (Math.Abs(last.X - point.X) < MinPointDistance && Math.Abs(last.Y - point.Y) < MinPointDistance)
        {
            return;
        }

        _previewPoints.Add(point);
        polyline.Points.Add(point);
        _preview = _preview with { Bounds = BoundsOf(_previewPoints) };
    }

    private void BeginShape(Point point)
    {
        FrameworkElement element;
        double padding;

        switch (_shape)
        {
            case ShapeKind.Ellipse:
                element = new Ellipse
                {
                    Stroke = PenBrush,
                    StrokeThickness = ShapeThickness,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(element, point.X);
                Canvas.SetTop(element, point.Y);
                padding = ShapeThickness;
                break;

            case ShapeKind.Arrow:
                element = CreateArrow(point, point, PenBrush, 1, ShapeThickness);
                padding = ShapeThickness + 4;
                break;

            default:
                element = new Rectangle
                {
                    Stroke = PenBrush,
                    StrokeThickness = ShapeThickness,
                    Fill = Brushes.Transparent,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(element, point.X);
                Canvas.SetTop(element, point.Y);
                padding = ShapeThickness;
                break;
        }

        AnnotationLayer.Children.Add(element);
        _shapeRect = new Rect(point, point);
        _preview = new MarkupItem(element, new Rect(point, point), padding);
    }

    private void UpdateShape(Point point)
    {
        if (_preview is null)
        {
            return;
        }

        var rect = NormalizeRect(_start, point);
        _shapeRect = rect;

        if (_preview.Element is Canvas container)
        {
            var start = _start;
            var end = point;
            var line = (Line)container.Children[0];
            var head = (Polygon)container.Children[1];

            line.X1 = start.X;
            line.Y1 = start.Y;
            line.X2 = end.X;
            line.Y2 = end.Y;
            UpdateArrowHead(head, start, end);

            _preview = _preview with { Bounds = Inflate(new Rect(start, end), _preview.Padding) };
            return;
        }

        Canvas.SetLeft(_preview.Element, rect.X);
        Canvas.SetTop(_preview.Element, rect.Y);
        _preview.Element.Width = rect.Width;
        _preview.Element.Height = rect.Height;
        _preview = _preview with { Bounds = Inflate(rect, _preview.Padding) };
    }

    private void EraseAt(Point point)
    {
        for (var index = _items.Count - 1; index >= 0; index--)
        {
            var item = _items[index];
            if (!Inflate(item.Bounds, 4 + item.Padding).Contains(point))
            {
                continue;
            }

            RemoveItem(item);
            AppendHistory(new EraseEntry(item, index));
            return;
        }
    }

    private void Commit(MarkupItem item)
    {
        AddItem(item);
        AppendHistory(new AddEntry(item));
    }

    private void AppendHistory(HistoryEntry entry)
    {
        if (_historyIndex < _history.Count)
        {
            _history.RemoveRange(_historyIndex, _history.Count - _historyIndex);
        }

        _history.Add(entry);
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

    private void InsertItem(MarkupItem item, int index)
    {
        index = Math.Clamp(index, 0, _items.Count);

        if (!_items.Contains(item))
        {
            _items.Insert(index, item);
            AnnotationLayer.Children.Insert(index, item.Element);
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

    private static Canvas CreateArrow(Point start, Point end, Brush brush, double opacity, double thickness)
    {
        var container = new Canvas { IsHitTestVisible = false, Opacity = opacity };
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

    private static Rect BoundsOf(IEnumerable<Point> points)
    {
        var left = double.MaxValue;
        var top = double.MaxValue;
        var right = double.MinValue;
        var bottom = double.MinValue;
        var any = false;

        foreach (var point in points)
        {
            any = true;
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }

        return any ? new Rect(left, top, right - left, bottom - top) : Rect.Empty;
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

    private static Brush CreateFrozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record MarkupItem(FrameworkElement Element, Rect Bounds, double Padding = 0);

    private abstract record HistoryEntry;

    private sealed record AddEntry(MarkupItem Item) : HistoryEntry;

    private sealed record EraseEntry(MarkupItem Item, int Index) : HistoryEntry;
}
