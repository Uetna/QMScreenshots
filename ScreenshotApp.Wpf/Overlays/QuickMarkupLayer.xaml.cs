using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Слой быстрой разметки оверлея. Координаты — DIP монитора; слой не перехватывает мышь,
/// оверлей передаёт ему жесты через <see cref="Begin"/>/<see cref="Update"/>/<see cref="End"/>
/// и редактирование через <see cref="TryBeginEdit"/>/<see cref="UpdateEdit"/>/<see cref="EndEdit"/>.
/// </summary>
public partial class QuickMarkupLayer : UserControl
{
    private const double MinPointDistance = 1.5;
    private const double MinShapeSize = 3;
    private const double NumberDiameter = 27;
    private const double NumberFontSize = 14.4;
    private const double DefaultThickness = 3;
    private const double MinThickness = 1;
    private const double MaxThickness = 24;
    private const double HighlighterOpacity = 0.35;
    private const double HandleSize = 9;
    private const double HandleHitRadius = 10;
    private const double HandleVisualSize = 18;
    private const double HandleIconSize = 16;
    private const double HandleClusterGap = 3;
    private const double HandleBottomGap = 6;
    private const double TextFontSize = 20;
    private const double BlurBorderThickness = 1.5;

    private static readonly Color DefaultColor = Color.FromRgb(0xEF, 0x44, 0x44);
    private static readonly Color BlurAccent = Color.FromRgb(0x3B, 0x82, 0xF6);
    private static readonly Brush HandleStroke = CreateFrozenBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
    private static readonly Geometry MoveHandleGeometry = CreateFrozenGeometry(
        "M18 11h-5V6h3l-4-4l-4 4h3v5H6V8l-4 4l4 4v-3h5v5H8l4 4l4-4h-3v-5h5v3l4-4l-4-4z");
    private static readonly Geometry RotateHandleGeometry = CreateFrozenGeometry(
        "M19.07 4.93c-.45-.45-.95-.86-1.48-1.22a9.6 9.6 0 0 0-1.7-.92c-.6-.25-1.24-.45-1.88-.58c-1.32-.27-2.71-.27-4.03 0c-.64.13-1.27.33-1.88.58a9.96 9.96 0 0 0-4.4 3.62a9.6 9.6 0 0 0-.92 1.7c-.25.6-.45 1.24-.58 1.88c-.13.66-.2 1.34-.2 2.01s.07 1.35.2 2.01c.13.64.33 1.27.58 1.88a9.96 9.96 0 0 0 3.62 4.4c.53.36 1.1.67 1.7.92s1.24.45 1.88.58c.66.13 1.34.2 2.01.2s1.35-.07 2.01-.2c.64-.13 1.27-.33 1.88-.58a9.96 9.96 0 0 0 4.4-3.62c.36-.53.67-1.1.92-1.7s.45-1.24.58-1.88c.13-.66.2-1.34.2-2.01h-2a7.85 7.85 0 0 1-.63 3.11c-.2.48-.45.93-.74 1.36c-.28.42-.61.82-.98 1.19c-.36.36-.76.69-1.18.98c-.43.29-.88.54-1.36.74s-.99.36-1.5.47a8 8 0 0 1-4.73-.47c-.48-.2-.93-.45-1.36-.74c-.42-.29-.82-.62-1.18-.98s-.69-.76-.98-1.19a8 8 0 0 1-.74-1.36c-.2-.48-.36-.99-.47-1.5A8 8 0 0 1 3.97 12a7.85 7.85 0 0 1 .63-3.11c.2-.48.45-.93.74-1.36c.29-.42.62-.82.98-1.18s.76-.69 1.18-.98c.43-.29.88-.54 1.36-.74s.99-.36 1.5-.47a8 8 0 0 1 4.73.47c.48.2.93.45 1.36.74c.42.29.82.62 1.18.98c.17.17.32.34.48.52L15.98 9h6V3l-2.45 2.45c-.15-.18-.31-.36-.48-.52Z");

    private readonly List<MarkupItem> _items = new();
    private readonly List<HistoryEntry> _history = new();

    private int _historyIndex;
    private int _nextNumber = 1;
    private QuickMarkupTool _tool = QuickMarkupTool.Rectangle;
    private Color _color = DefaultColor;
    private double _thickness = DefaultThickness;
    private MarkupItem? _preview;
    private List<Point>? _previewPoints;
    private Point _start;
    private Rect _shapeRect;
    private bool _erasing;
    private MarkupItem? _selected;
    private EditMode _editMode;
    private int _handleIndex;
    private Point _lastEditPoint;
    private ModifierKeys _drawModifiers;
    private MarkupItem? _textEditItem;
    private double _rotationStartAngle;
    private double _rotationInitialAngle;

    public QuickMarkupLayer()
    {
        InitializeComponent();
    }

    private enum EditMode
    {
        None,
        Move,
        Handle,
        Rotate,
    }

    private enum HandleKind
    {
        Resize,
        Rotate,
        Move,
    }

    private readonly record struct MarkupHandle(Point Position, HandleKind Kind, int Index);

    public event EventHandler? HistoryChanged;

    public QuickMarkupTool Tool => _tool;

    public Color Color => _color;

    public double Thickness => _thickness;

    public bool HasAnnotations => _items.Count > 0;

    public bool CanUndo => _historyIndex > 0;

    public bool CanRedo => _historyIndex < _history.Count;

    public bool IsDrawing => _preview is not null || _erasing;

    public bool HasSelection => _selected is not null;

    public void SetBounds(double width, double height)
    {
        Width = Math.Max(0, width);
        Height = Math.Max(0, height);
        Root.Width = Width;
        Root.Height = Height;
        AnnotationLayer.Width = Width;
        AnnotationLayer.Height = Height;
        HandleLayer.Width = Width;
        HandleLayer.Height = Height;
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

        if (_selected is { } selected && IsEditable(selected))
        {
            ApplyColor(selected, color);
        }
    }

    public void SetThickness(double thickness)
    {
        _thickness = Math.Clamp(thickness, MinThickness, MaxThickness);

        if (_selected is { } selected && IsEditable(selected))
        {
            ApplyThickness(selected, _thickness);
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
        ClearSelection();
        _items.Clear();
        _history.Clear();
        _historyIndex = 0;
        _nextNumber = 1;
        _textEditItem = null;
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
        else if (entry is TextEditEntry textEdit)
        {
            ApplyTextEdit(textEdit, textEdit.OldText, textEdit.OldWidth, textEdit.OldHeight);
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
        else if (entry is TextEditEntry textEdit)
        {
            ApplyTextEdit(textEdit, textEdit.NewText, textEdit.NewWidth, textEdit.NewHeight);
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyTextEdit(TextEditEntry entry, string text, double width, double height)
    {
        if (entry.Item.Element is not Border { Child: TextBlock block } border)
        {
            return;
        }

        block.Text = text;
        border.Width = width;
        border.Height = height;
        UpdateItemBounds(entry.Item);

        if (ReferenceEquals(_selected, entry.Item))
        {
            ShowHandles();
        }
    }

    public void Begin(Point point, ModifierKeys modifiers = ModifierKeys.None)
    {
        Cancel();

        _drawModifiers = modifiers;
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
            case QuickMarkupTool.Pen:
            case QuickMarkupTool.Highlighter:
                BeginStroke(clamped);
                break;
            case QuickMarkupTool.Blur:
                BeginBlur(clamped);
                break;
            case QuickMarkupTool.Eraser:
                _erasing = true;
                EraseAt(clamped);
                break;
        }
    }

    public void Update(Point point, ModifierKeys modifiers = ModifierKeys.None)
    {
        _drawModifiers = modifiers;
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
            case QuickMarkupTool.Line:
                UpdateLine(clamped);
                break;
            case QuickMarkupTool.Rectangle:
            case QuickMarkupTool.Ellipse:
            case QuickMarkupTool.Blur:
                UpdateBox(clamped);
                break;
            case QuickMarkupTool.Arrow:
                UpdateArrow(clamped);
                break;
            case QuickMarkupTool.Pen:
            case QuickMarkupTool.Highlighter:
                UpdateStroke(clamped);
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

        switch (_tool)
        {
            case QuickMarkupTool.Pen:
            case QuickMarkupTool.Highlighter:
                if (item.Element is not Polyline polyline || polyline.Points.Count < 2)
                {
                    AnnotationLayer.Children.Remove(item.Element);
                    return;
                }

                item.Bounds = Inflate(BoundsOf(polyline.Points), EffectiveThickness() / 2 + 2);
                Commit(item);
                return;

            case QuickMarkupTool.Line:
            case QuickMarkupTool.Arrow:
                if (Math.Abs(_shapeRect.Width) < MinShapeSize && Math.Abs(_shapeRect.Height) < MinShapeSize)
                {
                    AnnotationLayer.Children.Remove(item.Element);
                    return;
                }

                Commit(item);
                return;

            default:
                if (_shapeRect.Width < MinShapeSize || _shapeRect.Height < MinShapeSize)
                {
                    AnnotationLayer.Children.Remove(item.Element);
                    return;
                }

                Commit(item);
                return;
        }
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
    /// Пытается схватить ручку уже выбранного элемента (без его тела).
    /// Нужен для текста/номера, которые выбираются отдельными инструментами.
    /// </summary>
    public bool TryBeginSelectedHandleEdit(Point point) =>
        _selected is { } selected && TryBeginItemEdit(selected, point, includeBody: false);

    /// <summary>Подбирает курсор для ручки выбранного элемента.</summary>
    public bool TryGetHandleCursor(Point point, out Cursor cursor)
    {
        cursor = Cursors.Arrow;

        if (_selected is not { } selected
            || _tool is QuickMarkupTool.None or QuickMarkupTool.Eraser)
        {
            return false;
        }

        foreach (var handle in GetHandles(selected))
        {
            if (Distance(point, handle.Position) > HandleHitRadius)
            {
                continue;
            }

            cursor = handle.Kind == HandleKind.Rotate ? Cursors.Hand : Cursors.SizeAll;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Пытается начать редактирование уже нарисованного элемента: ручка выбранного
    /// элемента или его тело. Возвращает <c>false</c>, если точка не попала в элемент.
    /// </summary>
    public bool TryBeginEdit(Point point)
    {
        if (_selected is { } selected && TryBeginItemEdit(selected, point, includeBody: true))
        {
            return true;
        }

        for (var index = _items.Count - 1; index >= 0; index--)
        {
            var item = _items[index];
            if (!CanSelect(item) || !item.Bounds.Contains(point))
            {
                continue;
            }

            SelectItem(item);
            _editMode = EditMode.Move;
            _lastEditPoint = point;
            return true;
        }

        return false;
    }

    private bool TryBeginItemEdit(MarkupItem item, Point point, bool includeBody)
    {
        foreach (var handle in GetHandles(item))
        {
            if (Distance(point, handle.Position) > HandleHitRadius)
            {
                continue;
            }

            _lastEditPoint = point;

            switch (handle.Kind)
            {
                case HandleKind.Rotate:
                    _editMode = EditMode.Rotate;
                    BeginRotation(item, point);
                    break;

                case HandleKind.Move:
                    _editMode = EditMode.Move;
                    break;

                default:
                    _editMode = EditMode.Handle;
                    _handleIndex = handle.Index;
                    break;
            }

            return true;
        }

        if (includeBody && item.Bounds.Contains(point))
        {
            _editMode = EditMode.Move;
            _lastEditPoint = point;
            return true;
        }

        return false;
    }

    public void UpdateEdit(Point point)
    {
        if (_selected is null || _editMode == EditMode.None)
        {
            return;
        }

        var clamped = Clamp(point);

        if (_editMode == EditMode.Move)
        {
            var delta = clamped - _lastEditPoint;
            if (Math.Abs(delta.X) < 0.01 && Math.Abs(delta.Y) < 0.01)
            {
                return;
            }

            MoveItem(_selected, delta);
            _lastEditPoint = clamped;
        }
        else if (_editMode == EditMode.Rotate)
        {
            var center = GetRotationCenterScreen(_selected);
            var angle = Math.Atan2(clamped.Y - center.Y, clamped.X - center.X) * 180.0 / Math.PI;
            ApplyRotation(_selected, _rotationInitialAngle + angle - _rotationStartAngle);
        }
        else
        {
            ResizeItem(_selected, _handleIndex, clamped);
        }

        UpdateItemBounds(_selected);
        ShowHandles();
    }

    public void EndEdit()
    {
        _editMode = EditMode.None;
    }

    public void CancelEdit()
    {
        _editMode = EditMode.None;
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

        // Пунктирные контуры размытия — только подсказка в оверлее. Настоящее размытие
        // применяется к снимку в координаторе, поэтому в слой они не запекаются.
        var hiddenBlur = HideBlurPreviews();

        try
        {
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
        finally
        {
            foreach (var element in hiddenBlur)
            {
                element.Visibility = Visibility.Visible;
            }
        }
    }

    private List<UIElement> HideBlurPreviews()
    {
        var hidden = new List<UIElement>();

        if (_preview is { Kind: MarkupItemKind.Blur } preview
            && preview.Element.Visibility == Visibility.Visible)
        {
            preview.Element.Visibility = Visibility.Collapsed;
            hidden.Add(preview.Element);
        }

        foreach (var item in _items)
        {
            if (item.Kind == MarkupItemKind.Blur && item.Element.Visibility == Visibility.Visible)
            {
                item.Element.Visibility = Visibility.Collapsed;
                hidden.Add(item.Element);
            }
        }

        return hidden;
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

        var numberPoint = new Point(width * 0.75, height * 0.35);
        PlaceNumber(numberPoint);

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
        AnnotationLayer.Children.Add(rectangle);
        Commit(new MarkupItem(
            rectangle,
            new Rect(width * 0.18, height * 0.2, width * 0.32, height * 0.22),
            _thickness + 2,
            MarkupItemKind.Rectangle));

        var start = new Point(width * 0.25, height * 0.75);
        var end = new Point(width * 0.65, height * 0.55);
        var arrow = CreateArrow(start, end, brush, _thickness);
        AnnotationLayer.Children.Add(arrow);
        Commit(new MarkupItem(
            arrow,
            Inflate(new Rect(start, end), _thickness + 6),
            _thickness + 6,
            MarkupItemKind.Arrow));

        AddText(new Point(width * 0.08, height * 0.5), "Пример текста");

        var blurRect = new Rect(width * 0.58, height * 0.68, width * 0.22, height * 0.14);
        var blur = new Rectangle
        {
            Stroke = CreateFrozenBrush(BlurAccent),
            StrokeThickness = BlurBorderThickness,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = CreateFrozenBrush(Color.FromArgb(0x1E, 0x3B, 0x82, 0xF6)),
            IsHitTestVisible = false,
        };

        blur.Width = blurRect.Width;
        blur.Height = blurRect.Height;
        Canvas.SetLeft(blur, blurRect.X);
        Canvas.SetTop(blur, blurRect.Y);
        AnnotationLayer.Children.Add(blur);
        Commit(new MarkupItem(blur, blurRect, 2, MarkupItemKind.Blur));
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
        _preview = new MarkupItem(line, new Rect(point, point), _thickness + 2, MarkupItemKind.Line);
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
        _preview.Bounds = Inflate(_shapeRect, _preview.Padding);
    }

    private void BeginBox(Point point)
    {
        Shape shape = _tool == QuickMarkupTool.Ellipse
            ? new Ellipse()
            : new Rectangle();

        shape.Stroke = CreateFrozenBrush(_color);
        shape.StrokeThickness = _thickness;
        shape.Fill = Brushes.Transparent;
        shape.IsHitTestVisible = false;

        Canvas.SetLeft(shape, point.X);
        Canvas.SetTop(shape, point.Y);
        AnnotationLayer.Children.Add(shape);

        var kind = _tool == QuickMarkupTool.Ellipse ? MarkupItemKind.Ellipse : MarkupItemKind.Rectangle;
        _preview = new MarkupItem(shape, new Rect(point, point), _thickness + 2, kind);
    }

    private void UpdateBox(Point point)
    {
        if (_preview is null)
        {
            return;
        }

        var rect = _tool is QuickMarkupTool.Rectangle or QuickMarkupTool.Ellipse
            ? BuildConstrainedRect(_start, point, _drawModifiers)
            : NormalizeRect(_start, point);
        _shapeRect = rect;
        SetBox(_preview, rect);
        _preview.Bounds = Inflate(rect, _preview.Padding);
    }

    /// <summary>
    /// Ограничения при рисовании прямоугольника/овала:
    /// Ctrl — равные стороны от угла (квадрат/круг), Shift — симметрично от первой точки
    /// (она становится центром), Ctrl+Shift — равные стороны вокруг первой точки.
    /// </summary>
    internal static Rect BuildConstrainedRect(Point start, Point point, ModifierKeys modifiers)
    {
        var control = (modifiers & ModifierKeys.Control) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;
        var dx = point.X - start.X;
        var dy = point.Y - start.Y;

        if (control && shift)
        {
            var radius = Math.Sqrt(dx * dx + dy * dy);
            return new Rect(start.X - radius, start.Y - radius, radius * 2, radius * 2);
        }

        if (control)
        {
            var size = Math.Max(Math.Abs(dx), Math.Abs(dy));
            return new Rect(
                dx < 0 ? start.X - size : start.X,
                dy < 0 ? start.Y - size : start.Y,
                size,
                size);
        }

        if (shift)
        {
            return new Rect(
                start.X - Math.Abs(dx),
                start.Y - Math.Abs(dy),
                Math.Abs(dx) * 2,
                Math.Abs(dy) * 2);
        }

        return NormalizeRect(start, point);
    }

    private void BeginBlur(Point point)
    {
        // На экране показываем только контур области: сам снимок ещё не сделан,
        // поэтому настоящее размытие применяется при композитинге после захвата.
        var rectangle = new Rectangle
        {
            Stroke = CreateFrozenBrush(BlurAccent),
            StrokeThickness = BlurBorderThickness,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = CreateFrozenBrush(Color.FromArgb(0x1E, 0x3B, 0x82, 0xF6)),
            IsHitTestVisible = false,
        };

        Canvas.SetLeft(rectangle, point.X);
        Canvas.SetTop(rectangle, point.Y);
        AnnotationLayer.Children.Add(rectangle);
        _preview = new MarkupItem(rectangle, new Rect(point, point), 2, MarkupItemKind.Blur);
    }

    /// <summary>
    /// Добавляет текст в слой. Вызывается оверлеем после ввода в <see cref="System.Windows.Controls.TextBox"/>.
    /// </summary>
    public void AddText(Point position, string text)
    {
        text = text?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return;
        }

        var brush = CreateFrozenBrush(_color);
        var label = new Border
        {
            Background = CreateFrozenBrush(Color.FromArgb(0x46, 0, 0, 0)),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(4, 2, 4, 2),
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = text,
                Foreground = brush,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = TextFontSize,
                FontWeight = FontWeights.SemiBold,
            },
        };

        label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = label.DesiredSize;
        var width = Width > 0 && !double.IsNaN(Width) ? Width : double.PositiveInfinity;
        var height = Height > 0 && !double.IsNaN(Height) ? Height : double.PositiveInfinity;
        var x = Math.Clamp(position.X, 0, Math.Max(0, width - size.Width));
        var y = Math.Clamp(position.Y, 0, Math.Max(0, height - size.Height));

        label.Width = size.Width;
        label.Height = size.Height;
        Canvas.SetLeft(label, x);
        Canvas.SetTop(label, y);
        AnnotationLayer.Children.Add(label);
        Commit(new MarkupItem(label, new Rect(x, y, size.Width, size.Height), 2, MarkupItemKind.Text));
    }

    public bool HasTextAt(Point point) => FindTopmost(MarkupItemKind.Text, point) is not null;

    /// <summary>Выделяет существующий текст для перемещения; возвращает false, если текста нет.</summary>
    public bool TrySelectTextAt(Point point) => TrySelectItem(MarkupItemKind.Text, point);

    /// <summary>Выделяет существующий номер для перемещения.</summary>
    public bool TrySelectNumberAt(Point point) => TrySelectItem(MarkupItemKind.Number, point);

    /// <summary>
    /// Готовит редактирование существующего текста: отдаёт его строку и прямоугольник,
    /// чтобы оверлей открыл поле ввода на месте объекта.
    /// </summary>
    public bool TryBeginTextEdit(Point point, out string text, out Rect bounds)
    {
        text = string.Empty;
        bounds = Rect.Empty;

        if (FindTopmost(MarkupItemKind.Text, point) is not { Element: Border { Child: TextBlock block } border } item)
        {
            return false;
        }

        _textEditItem = item;
        SelectItem(item);
        text = block.Text;
        bounds = GetBox(item);
        return true;
    }

    /// <summary>Фиксирует изменённый текст в том же объекте и добавляет шаг истории.</summary>
    public void CommitTextEdit(string text)
    {
        if (_textEditItem is not { Element: Border { Child: TextBlock block } border } item)
        {
            return;
        }

        _textEditItem = null;
        var trimmed = text?.Trim() ?? string.Empty;

        // Пустая строка не удаляет объект: проще отменить правку, чем потерять подпись.
        if (trimmed.Length == 0 || string.Equals(trimmed, block.Text, StringComparison.Ordinal))
        {
            return;
        }

        var oldText = block.Text;
        var oldWidth = border.Width;
        var oldHeight = border.Height;

        // Снимаем явные размеры, иначе Measure вернёт старую ширину/высоту.
        border.Width = double.NaN;
        border.Height = double.NaN;
        block.Text = trimmed;
        border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        border.Width = Math.Max(1, border.DesiredSize.Width);
        border.Height = Math.Max(1, border.DesiredSize.Height);
        UpdateItemBounds(item);

        AppendHistory(new TextEditEntry(
            item,
            oldText,
            trimmed,
            oldWidth,
            oldHeight,
            border.Width,
            border.Height));

        if (ReferenceEquals(_selected, item))
        {
            ShowHandles();
        }
    }

    public void CancelTextEdit() => _textEditItem = null;

    private MarkupItem? FindTopmost(MarkupItemKind kind, Point point)
    {
        for (var index = _items.Count - 1; index >= 0; index--)
        {
            var item = _items[index];
            if (item.Kind == kind && item.Bounds.Contains(point))
            {
                return item;
            }
        }

        return null;
    }

    private bool TrySelectItem(MarkupItemKind kind, Point point)
    {
        if (FindTopmost(kind, point) is not { } item)
        {
            return false;
        }

        SelectItem(item);
        _editMode = EditMode.Move;
        _lastEditPoint = point;
        return true;
    }

    /// <summary>
    /// Области размытия в DIP слоя: по ним координатор применяет размытие к снимку.
    /// </summary>
    public IReadOnlyList<Rect> GetBlurRegions()
    {
        var regions = new List<Rect>();

        foreach (var item in _items)
        {
            if (item.Kind == MarkupItemKind.Blur)
            {
                regions.Add(GetBox(item));
            }
        }

        return regions;
    }

    internal static Rect BuildConstrainedRectForTest(Point start, Point point, ModifierKeys modifiers) =>
        BuildConstrainedRect(start, point, modifiers);

    internal IReadOnlyList<string> SelectedHandleKindsForTest
    {
        get
        {
            if (_selected is null)
            {
                return Array.Empty<string>();
            }

            var kinds = new List<string>();
            foreach (var handle in GetHandles(_selected))
            {
                kinds.Add(handle.Kind.ToString());
            }

            return kinds;
        }
    }

    internal double SelectedRotationForTest => _selected?.Rotation ?? double.NaN;

    internal Point? SelectedHandlePositionForTest(string kind)
    {
        if (_selected is null)
        {
            return null;
        }

        foreach (var handle in GetHandles(_selected))
        {
            if (string.Equals(handle.Kind.ToString(), kind, StringComparison.Ordinal))
            {
                return handle.Position;
            }
        }

        return null;
    }

    internal void RotateSelectedForTest(double angle)
    {
        if (_selected is null)
        {
            throw new InvalidOperationException("Нет выбранного элемента для поворота.");
        }

        ApplyRotation(_selected, angle);
        UpdateItemBounds(_selected);
        ShowHandles();
    }

    private void BeginArrow(Point point)
    {
        var arrow = CreateArrow(point, point, CreateFrozenBrush(_color), _thickness);
        AnnotationLayer.Children.Add(arrow);
        _preview = new MarkupItem(arrow, new Rect(point, point), _thickness + 8, MarkupItemKind.Arrow);
    }

    private void UpdateArrow(Point point)
    {
        if (_preview?.Element is not Canvas container || container.Children.Count < 2)
        {
            return;
        }

        var line = (Line)container.Children[0];
        var head = (Polygon)container.Children[1];
        UpdateArrowGeometry(line, head, _start, point);

        _shapeRect = NormalizeRect(_start, point);
        _preview.Bounds = Inflate(_shapeRect, _preview.Padding);
    }

    private void BeginStroke(Point point)
    {
        var isHighlighter = _tool == QuickMarkupTool.Highlighter;
        var thickness = isHighlighter ? HighlighterThickness() : _thickness;

        var polyline = new Polyline
        {
            Stroke = CreateFrozenBrush(_color),
            StrokeThickness = thickness,
            Opacity = isHighlighter ? HighlighterOpacity : 1,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false,
        };
        polyline.Points.Add(point);
        AnnotationLayer.Children.Add(polyline);

        _previewPoints = new List<Point> { point };
        var kind = isHighlighter ? MarkupItemKind.Highlighter : MarkupItemKind.Pen;
        _preview = new MarkupItem(polyline, new Rect(point, point), thickness / 2 + 2, kind);
    }

    private void UpdateStroke(Point point)
    {
        if (_preview?.Element is not Polyline polyline || _previewPoints is null)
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
        _preview.Bounds = BoundsOf(_previewPoints);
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
            StrokeThickness = 1.2,
        });

        badge.Children.Add(new TextBlock
        {
            Text = _nextNumber.ToString(CultureInfo.InvariantCulture),
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = NumberFontSize,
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
        Commit(new MarkupItem(badge, rect, 2, MarkupItemKind.Number));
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

        if (IsEditable(item))
        {
            SelectItem(item);
        }
        else
        {
            ClearSelection();
        }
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

        if (ReferenceEquals(_selected, item))
        {
            ClearSelection();
        }
    }

    private static bool IsEditable(MarkupItem item) =>
        item.Kind is MarkupItemKind.Line or MarkupItemKind.Rectangle
            or MarkupItemKind.Ellipse or MarkupItemKind.Arrow or MarkupItemKind.Blur;

    private static bool IsResizable(MarkupItem item) =>
        item.Kind is MarkupItemKind.Line or MarkupItemKind.Rectangle
            or MarkupItemKind.Ellipse or MarkupItemKind.Arrow or MarkupItemKind.Blur;

    private static bool IsRotatable(MarkupItem item) =>
        item.Kind is MarkupItemKind.Line or MarkupItemKind.Rectangle
            or MarkupItemKind.Ellipse or MarkupItemKind.Arrow
            or MarkupItemKind.Pen or MarkupItemKind.Highlighter or MarkupItemKind.Text;

    private static bool HasMoveHandle(MarkupItem item) =>
        item.Kind is MarkupItemKind.Text or MarkupItemKind.Number;

    private bool CanSelect(MarkupItem item) => item.Kind switch
    {
        MarkupItemKind.Text => _tool == QuickMarkupTool.Text,
        MarkupItemKind.Number => _tool == QuickMarkupTool.Number,
        MarkupItemKind.Pen or MarkupItemKind.Highlighter => _tool is QuickMarkupTool.Pen
            or QuickMarkupTool.Highlighter or QuickMarkupTool.Line
            or QuickMarkupTool.Rectangle or QuickMarkupTool.Ellipse
            or QuickMarkupTool.Arrow or QuickMarkupTool.Blur,
        _ => IsEditable(item),
    };

    private void SelectItem(MarkupItem item)
    {
        _selected = item;
        _editMode = EditMode.None;
        ShowHandles();
    }

    private void ClearSelection()
    {
        _selected = null;
        _editMode = EditMode.None;
        HandleLayer.Children.Clear();
    }

    private void ShowHandles()
    {
        HandleLayer.Children.Clear();

        if (_selected is null)
        {
            return;
        }

        var handles = GetHandles(_selected);

        foreach (var handle in handles)
        {
            FrameworkElement visual = handle.Kind switch
            {
                HandleKind.Rotate => CreateRotateHandleVisual(),
                HandleKind.Move => CreateMoveHandleVisual(),
                _ => CreateResizeHandleVisual(),
            };

            Canvas.SetLeft(visual, handle.Position.X - visual.Width / 2);
            Canvas.SetTop(visual, handle.Position.Y - visual.Height / 2);
            HandleLayer.Children.Add(visual);
        }
    }

    private static FrameworkElement CreateResizeHandleVisual() =>
        new Ellipse
        {
            Width = HandleSize,
            Height = HandleSize,
            Fill = Brushes.White,
            Stroke = HandleStroke,
            StrokeThickness = 1,
            IsHitTestVisible = false,
        };

    private static FrameworkElement CreateRotateHandleVisual() =>
        CreateActionHandleVisual(RotateHandleGeometry);

    private static FrameworkElement CreateMoveHandleVisual() =>
        CreateActionHandleVisual(MoveHandleGeometry);

    private static FrameworkElement CreateActionHandleVisual(Geometry icon)
    {
        var grid = new Grid
        {
            Width = HandleVisualSize,
            Height = HandleVisualSize,
            IsHitTestVisible = false,
        };

        grid.Children.Add(new Ellipse
        {
            Fill = CreateFrozenBrush(Color.FromArgb(0xE6, 0x0F, 0x11, 0x15)),
            Stroke = CreateFrozenBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)),
            StrokeThickness = 0.6,
        });

        grid.Children.Add(new Path
        {
            Data = icon,
            Fill = Brushes.White,
            Width = HandleIconSize,
            Height = HandleIconSize,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });

        return grid;
    }

    private List<MarkupHandle> GetHandles(MarkupItem item)
    {
        var handles = new List<MarkupHandle>();
        var box = GetBaseBox(item);
        var center = CenterOf(box);

        if (IsResizable(item))
        {
            if (item.Kind is MarkupItemKind.Line or MarkupItemKind.Arrow)
            {
                var (start, end) = GetEndpoints(item);
                handles.Add(new MarkupHandle(RotatePoint(start, center, item.Rotation), HandleKind.Resize, 0));
                handles.Add(new MarkupHandle(RotatePoint(end, center, item.Rotation), HandleKind.Resize, 1));
            }
            else
            {
                var midX = box.Left + box.Width / 2;
                var midY = box.Top + box.Height / 2;
                var points = new[]
                {
                    new Point(box.Left, box.Top),
                    new Point(midX, box.Top),
                    new Point(box.Right, box.Top),
                    new Point(box.Right, midY),
                    new Point(box.Right, box.Bottom),
                    new Point(midX, box.Bottom),
                    new Point(box.Left, box.Bottom),
                    new Point(box.Left, midY),
                };

                for (var index = 0; index < points.Length; index++)
                {
                    handles.Add(new MarkupHandle(
                        RotatePoint(points[index], center, item.Rotation),
                        HandleKind.Resize,
                        index));
                }
            }
        }

        // Действия привязаны к локальному нижнему левому углу элемента:
        // при перемещении и повороте они остаются рядом с его начальной точкой.
        var startAnchor = RotatePoint(new Point(box.Left, box.Bottom), center, item.Rotation);
        var nextAnchor = RotatePoint(
            new Point(box.Left + HandleVisualSize + HandleClusterGap, box.Bottom),
            center,
            item.Rotation);

        var clip = GetHandleBounds();
        var offsetY = HandleBottomGap + HandleVisualSize / 2;
        var belowBottom = startAnchor.Y + offsetY + HandleVisualSize / 2 > clip.Bottom;
        var firstY = startAnchor.Y + (belowBottom ? -offsetY : offsetY);
        var secondY = nextAnchor.Y + (belowBottom ? -offsetY : offsetY);

        if (HasMoveHandle(item))
        {
            handles.Add(new MarkupHandle(
                ClampHandle(new Point(startAnchor.X, firstY)),
                HandleKind.Move,
                -2));
        }

        if (IsRotatable(item))
        {
            var anchor = HasMoveHandle(item)
                ? new Point(nextAnchor.X, secondY)
                : new Point(startAnchor.X, firstY);

            handles.Add(new MarkupHandle(
                ClampHandle(anchor),
                HandleKind.Rotate,
                -1));
        }

        return handles;
    }

    private Rect GetHandleBounds() =>
        Clip is RectangleGeometry geometry && !geometry.Rect.IsEmpty
            ? geometry.Rect
            : new Rect(0, 0, Width, Height);

    private Point ClampHandle(Point point)
    {
        var bounds = GetHandleBounds();
        var margin = HandleVisualSize / 2;

        return new Point(
            Math.Clamp(point.X, bounds.Left + margin, Math.Max(bounds.Left + margin, bounds.Right - margin)),
            Math.Clamp(point.Y, bounds.Top + margin, Math.Max(bounds.Top + margin, bounds.Bottom - margin)));
    }

    private Rect GetBaseBox(MarkupItem item)
    {
        if (item.Kind is MarkupItemKind.Line or MarkupItemKind.Arrow)
        {
            var (start, end) = GetEndpoints(item);
            return new Rect(start, end);
        }

        if (item.Kind is MarkupItemKind.Pen or MarkupItemKind.Highlighter
            && item.Element is Polyline polyline)
        {
            return BoundsOf(polyline.Points);
        }

        return GetBox(item);
    }

    private void BeginRotation(MarkupItem item, Point point)
    {
        var center = GetRotationCenterScreen(item);
        _rotationInitialAngle = item.Rotation;
        _rotationStartAngle = Math.Atan2(point.Y - center.Y, point.X - center.X) * 180.0 / Math.PI;
    }

    private void ApplyRotation(MarkupItem item, double angle)
    {
        item.Rotation = NormalizeAngle(angle);

        if (Math.Abs(item.Rotation) < 0.001)
        {
            item.Element.RenderTransform = Transform.Identity;
            return;
        }

        var center = GetRotationCenterLocal(item);
        item.Element.RenderTransform = new RotateTransform(item.Rotation, center.X, center.Y);
    }

    private Point GetRotationCenterLocal(MarkupItem item)
    {
        if (item.Kind is MarkupItemKind.Line or MarkupItemKind.Arrow)
        {
            var (start, end) = GetEndpoints(item);
            return new Point((start.X + end.X) / 2, (start.Y + end.Y) / 2);
        }

        if (item.Kind is MarkupItemKind.Pen or MarkupItemKind.Highlighter
            && item.Element is Polyline polyline)
        {
            return CenterOf(BoundsOf(polyline.Points));
        }

        return new Point(item.Element.Width / 2, item.Element.Height / 2);
    }

    private Point GetRotationCenterScreen(MarkupItem item) => CenterOf(GetBaseBox(item));

    private static Point CenterOf(Rect rect) =>
        new(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);

    private static Point RotatePoint(Point point, Point center, double angle)
    {
        if (Math.Abs(angle) < 0.001)
        {
            return point;
        }

        var radians = angle * Math.PI / 180.0;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var dx = point.X - center.X;
        var dy = point.Y - center.Y;
        return new Point(center.X + dx * cos - dy * sin, center.Y + dx * sin + dy * cos);
    }

    private static Rect RotateBounds(Rect rect, Point center, double angle)
    {
        if (Math.Abs(angle) < 0.001 || rect.IsEmpty)
        {
            return rect;
        }

        var topLeft = RotatePoint(new Point(rect.Left, rect.Top), center, angle);
        var topRight = RotatePoint(new Point(rect.Right, rect.Top), center, angle);
        var bottomRight = RotatePoint(new Point(rect.Right, rect.Bottom), center, angle);
        var bottomLeft = RotatePoint(new Point(rect.Left, rect.Bottom), center, angle);

        var left = Math.Min(Math.Min(topLeft.X, topRight.X), Math.Min(bottomLeft.X, bottomRight.X));
        var top = Math.Min(Math.Min(topLeft.Y, topRight.Y), Math.Min(bottomLeft.Y, bottomRight.Y));
        var right = Math.Max(Math.Max(topLeft.X, topRight.X), Math.Max(bottomLeft.X, bottomRight.X));
        var bottom = Math.Max(Math.Max(topLeft.Y, topRight.Y), Math.Max(bottomLeft.Y, bottomRight.Y));

        return new Rect(left, top, right - left, bottom - top);
    }

    private static double NormalizeAngle(double angle)
    {
        angle %= 360;
        return angle < 0 ? angle + 360 : angle;
    }

    private void MoveItem(MarkupItem item, Vector delta)
    {
        if (item.Kind is MarkupItemKind.Line or MarkupItemKind.Arrow)
        {
            var (start, end) = GetEndpoints(item);
            SetEndpoints(item, Clamp(start + delta), Clamp(end + delta));
            return;
        }

        if (item.Kind is MarkupItemKind.Pen or MarkupItemKind.Highlighter
            && item.Element is Polyline polyline)
        {
            for (var index = 0; index < polyline.Points.Count; index++)
            {
                polyline.Points[index] = Clamp(polyline.Points[index] + delta);
            }

            return;
        }

        var rect = GetBox(item);
        var x = Math.Clamp(rect.X + delta.X, 0, Math.Max(0, Width - rect.Width));
        var y = Math.Clamp(rect.Y + delta.Y, 0, Math.Max(0, Height - rect.Height));
        SetBox(item, new Rect(x, y, rect.Width, rect.Height));
    }

    private void ResizeItem(MarkupItem item, int handleIndex, Point point)
    {
        var center = GetRotationCenterScreen(item);
        var localPoint = RotatePoint(point, center, -item.Rotation);

        if (item.Kind is MarkupItemKind.Line or MarkupItemKind.Arrow)
        {
            var (start, end) = GetEndpoints(item);

            if (handleIndex == 0)
            {
                start = localPoint;
            }
            else
            {
                end = localPoint;
            }

            SetEndpoints(item, start, end);
            return;
        }

        var rect = GetBox(item);
        var left = rect.Left;
        var top = rect.Top;
        var right = rect.Right;
        var bottom = rect.Bottom;

        switch (handleIndex)
        {
            case 0:
                left = localPoint.X;
                top = localPoint.Y;
                break;
            case 1:
                top = localPoint.Y;
                break;
            case 2:
                right = localPoint.X;
                top = localPoint.Y;
                break;
            case 3:
                right = localPoint.X;
                break;
            case 4:
                right = localPoint.X;
                bottom = localPoint.Y;
                break;
            case 5:
                bottom = localPoint.Y;
                break;
            case 6:
                left = localPoint.X;
                bottom = localPoint.Y;
                break;
            default:
                left = localPoint.X;
                break;
        }

        var normalized = NormalizeRect(new Point(left, top), new Point(right, bottom));
        normalized.Width = Math.Max(2, normalized.Width);
        normalized.Height = Math.Max(2, normalized.Height);
        SetBox(item, normalized);
    }

    private void UpdateItemBounds(MarkupItem item)
    {
        var baseBox = GetBaseBox(item);
        var padded = Inflate(baseBox, item.Padding);

        if (Math.Abs(item.Rotation) > 0.001)
        {
            ApplyRotation(item, item.Rotation);
            var center = GetRotationCenterScreen(item);
            item.Bounds = RotateBounds(padded, center, item.Rotation);
        }
        else
        {
            item.Bounds = padded;
        }
    }

    /// <summary>
    /// Красит уже нарисованный элемент: линия/фигура — обводка, стрелка — линия и остриё.
    /// </summary>
    private static void ApplyColor(MarkupItem item, Color color)
    {
        var brush = CreateFrozenBrush(color);

        switch (item.Kind)
        {
            case MarkupItemKind.Line:
                ((Line)item.Element).Stroke = brush;
                break;

            case MarkupItemKind.Rectangle:
            case MarkupItemKind.Ellipse:
                ((Shape)item.Element).Stroke = brush;
                break;

            case MarkupItemKind.Arrow:
                var container = (Canvas)item.Element;
                ((Line)container.Children[0]).Stroke = brush;
                ((Polygon)container.Children[1]).Fill = brush;
                break;
        }
    }

    /// <summary>
    /// Меняет толщину уже нарисованного элемента; у стрелки пересчитывается остриё.
    /// </summary>
    private void ApplyThickness(MarkupItem item, double thickness)
    {
        switch (item.Kind)
        {
            case MarkupItemKind.Line:
                ((Line)item.Element).StrokeThickness = thickness;
                break;

            case MarkupItemKind.Rectangle:
            case MarkupItemKind.Ellipse:
                ((Shape)item.Element).StrokeThickness = thickness;
                break;

            case MarkupItemKind.Arrow:
                var container = (Canvas)item.Element;
                ((Line)container.Children[0]).StrokeThickness = thickness;
                var (start, end) = GetEndpoints(item);
                SetEndpoints(item, start, end);
                break;
        }

        item.Padding = PaddingFor(item.Kind, thickness);
        UpdateItemBounds(item);

        if (ReferenceEquals(_selected, item))
        {
            ShowHandles();
        }
    }

    private static double PaddingFor(MarkupItemKind kind, double thickness) => kind switch
    {
        MarkupItemKind.Arrow => thickness + 8,
        MarkupItemKind.Pen or MarkupItemKind.Highlighter => thickness / 2 + 2,
        MarkupItemKind.Blur or MarkupItemKind.Text => 2,
        MarkupItemKind.Number => 2,
        _ => thickness + 2,
    };

    private (Point Start, Point End) GetEndpoints(MarkupItem item)
    {
        if (item.Kind == MarkupItemKind.Line)
        {
            var line = (Line)item.Element;
            return (new Point(line.X1, line.Y1), new Point(line.X2, line.Y2));
        }

        var container = (Canvas)item.Element;
        var arrowLine = (Line)container.Children[0];
        var head = (Polygon)container.Children[1];
        var tip = head.Points.Count > 0
            ? head.Points[0]
            : new Point(arrowLine.X2, arrowLine.Y2);

        return (new Point(arrowLine.X1, arrowLine.Y1), tip);
    }

    private void SetEndpoints(MarkupItem item, Point start, Point end)
    {
        if (item.Kind == MarkupItemKind.Line)
        {
            var line = (Line)item.Element;
            line.X1 = start.X;
            line.Y1 = start.Y;
            line.X2 = end.X;
            line.Y2 = end.Y;
        }
        else
        {
            var container = (Canvas)item.Element;
            var line = (Line)container.Children[0];
            var head = (Polygon)container.Children[1];
            UpdateArrowGeometry(line, head, start, end);
        }

        item.Bounds = Inflate(new Rect(start, end), item.Padding);
    }

    private static Rect GetBox(MarkupItem item)
    {
        var element = item.Element;
        return new Rect(
            Canvas.GetLeft(element),
            Canvas.GetTop(element),
            element.Width,
            element.Height);
    }

    private static void SetBox(MarkupItem item, Rect rect)
    {
        Canvas.SetLeft(item.Element, rect.X);
        Canvas.SetTop(item.Element, rect.Y);
        item.Element.Width = rect.Width;
        item.Element.Height = rect.Height;
    }

    private Point Clamp(Point point)
    {
        var width = Width > 0 ? Width : double.PositiveInfinity;
        var height = Height > 0 ? Height : double.PositiveInfinity;
        return new Point(Math.Clamp(point.X, 0, width), Math.Clamp(point.Y, 0, height));
    }

    private double EffectiveThickness() =>
        _tool == QuickMarkupTool.Highlighter ? HighlighterThickness() : _thickness;

    private double HighlighterThickness() =>
        Math.Clamp(_thickness * 3, 8, 36);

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
            StrokeEndLineCap = PenLineCap.Flat,
        };
        var head = new Polygon
        {
            Fill = brush,
            Stroke = null,
            StrokeThickness = 0,
        };

        UpdateArrowGeometry(line, head, start, end);
        container.Children.Add(line);
        container.Children.Add(head);
        return container;
    }

    /// <summary>
    /// Строит остриё стрелки: линия заканчивается у основания треугольника,
    /// сам треугольник — только заливка, поэтому кончик острый, без скругления.
    /// </summary>
    private static void UpdateArrowGeometry(Line line, Polygon head, Point start, Point end)
    {
        var dx = end.X - start.X;
        var dy = end.Y - start.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);

        if (length < 0.001)
        {
            line.X2 = start.X;
            line.Y2 = start.Y;
            head.Points.Clear();
            return;
        }

        var ux = dx / length;
        var uy = dy / length;

        // Остриё пропорционально толщине линии: толще линия — крупнее треугольник.
        var thickness = Math.Clamp(line.StrokeThickness, 1, 24);
        var proportional = Math.Clamp(thickness * 4.5, 12, 72);
        var headLength = Math.Min(proportional, Math.Max(8, length * 0.8));
        var headWidth = headLength * 0.62;

        var baseX = end.X - ux * headLength;
        var baseY = end.Y - uy * headLength;

        line.X1 = start.X;
        line.Y1 = start.Y;
        line.X2 = baseX;
        line.Y2 = baseY;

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

    private static double Distance(Point first, Point second)
    {
        var dx = first.X - second.X;
        var dy = first.Y - second.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Geometry CreateFrozenGeometry(string data)
    {
        // Geometry.Parse возвращает уже замороженный StreamGeometry; для смены
        // правила заливки нужна изменяемая копия.
        var geometry = Geometry.Parse(data).Clone();

        // SVG по умолчанию использует nonzero; иначе кольцо иконки поворота
        // вычитается even-odd правилом и остаётся только наконечник.
        switch (geometry)
        {
            case StreamGeometry stream:
                stream.FillRule = FillRule.Nonzero;
                break;

            case PathGeometry path:
                path.FillRule = FillRule.Nonzero;
                break;
        }

        geometry.Freeze();
        return geometry;
    }

    private sealed class MarkupItem
    {
        public MarkupItem(FrameworkElement element, Rect bounds, double padding, MarkupItemKind kind)
        {
            Element = element;
            Bounds = bounds;
            Padding = padding;
            Kind = kind;
        }

        public FrameworkElement Element { get; }

        public Rect Bounds { get; set; }

        public double Padding { get; set; }

        public double Rotation { get; set; }

        public MarkupItemKind Kind { get; }
    }

    private abstract record HistoryEntry;

    private sealed record AddEntry(MarkupItem Item) : HistoryEntry;

    private sealed record EraseEntry(MarkupItem Item, int Index) : HistoryEntry;

    private sealed record TextEditEntry(
        MarkupItem Item,
        string OldText,
        string NewText,
        double OldWidth,
        double OldHeight,
        double NewWidth,
        double NewHeight) : HistoryEntry;
}
