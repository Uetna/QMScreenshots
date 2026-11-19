using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Полноэкранный оверлей одного монитора в стиле Snipping Tool: затемнение, немедленное
/// выделение, белый пунктир с уголками, быстрая разметка и нижняя панель действий.
/// Координаты выделения переводятся в физические пиксели с учётом DPI монитора.
/// </summary>
public partial class RegionSelectionOverlay : Window
{
    private const int SwpShowWindow = 0x0040;
    private const int SwpNoActivate = 0x0010;
    private const int SwpFrameChanged = 0x0020;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoSize = 0x0001;
    private const int SwpAsyncWindowPos = 0x4000;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const long WsBorder = 0x00800000L;
    private const long WsDlgFrame = 0x00400000L;
    private const long WsExToolWindow = 0x00000080L;
    private const int DwmwaNcRenderingPolicy = 2;
    private const int DwmNcrpDisabled = 1;
    private const int WindowQueryIntervalMs = 60;
    private const double MinPhysicalSize = 4;
    private const double HandleTolerance = 6;
    private const double ToolbarGap = 8;
    private const double TopPanelMargin = 12;
    private const int HintDurationMilliseconds = 2500;
    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly DispatcherTimer _hintTimer;

    private Rect _selectionRect = Rect.Empty;
    private Rect _selectionBeforeDrag = Rect.Empty;
    private Point _dragStart;
    private DragKind _drag = DragKind.None;
    private SelectionHandle _activeHandle = SelectionHandle.None;
    private SelectionMode _mode = SelectionMode.Rectangle;
    private WindowInfo? _windowUnderCursor;
    private DateTime _lastWindowQueryUtc = DateTime.MinValue;
    private bool _dragged;
    private bool _finished;
    private bool _hintShown;
    private bool _active;
    private bool _toolbarSuppressed;
    private bool _markupEnabled = true;
    private bool _freeformClosed;
    private readonly List<Point> _freeformPoints = new();
    private TextBox? _textBox;
    private bool _textCommitting;
    private bool _editingExistingText;
    private PixelRect _initialSelection = PixelRect.Empty;
    private bool _toolbarUserPosition;
    private Point _toolbarDragOrigin;
    private Point _toolbarOrigin;

    public RegionSelectionOverlay(MonitorInfo monitor)
        : this(monitor, MarkupDefaults.DefaultTool, MarkupDefaults.DefaultColor, MarkupDefaults.DefaultThickness)
    {
    }

    /// <summary>
    /// Создаёт оверлей с заданными значениями разметки, восстановленными из настроек.
    /// </summary>
    public RegionSelectionOverlay(MonitorInfo monitor, QuickMarkupTool tool, Color color, double thickness)
    {
        InitializeComponent();

        Monitor = monitor ?? throw new ArgumentNullException(nameof(monitor));

        Toolbar.SetTool(tool);
        Toolbar.SetColor(color);
        Toolbar.SetThickness(thickness);

        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HintDurationMilliseconds) };
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer.Stop();
            HintBadge.Visibility = Visibility.Collapsed;
        };

        Loaded += OnLoaded;
        SizeChanged += (_, _) => OnViewSizeChanged();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(OnViewSizeChanged));
        WireToolbar();
    }

    private enum DragKind
    {
        None,
        New,
        Move,
        Resize,
        Freeform,
        Markup,
        AnnotationEdit,
        Toolbar,
    }

    public MonitorInfo Monitor { get; }

    /// <summary>Текущий инструмент разметки панели; используется для сохранения последнего выбора.</summary>
    public QuickMarkupTool MarkupTool => Toolbar.Tool;

    /// <summary>Текущий цвет разметки панели; используется для сохранения последнего выбора.</summary>
    public Color MarkupColor => Toolbar.Color;

    /// <summary>Текущая толщина разметки панели; используется для сохранения последнего выбора.</summary>
    public double MarkupThickness => Toolbar.Thickness;

    public event EventHandler<RegionSelectionResult>? Completed;

    public event EventHandler? Cancelled;

    /// <summary>Оверлей стал активным: курсор вошёл на монитор или начато взаимодействие.</summary>
    public event EventHandler? BecameActive;

    private double ViewWidth => RootGrid.ActualWidth > 0
        ? RootGrid.ActualWidth
        : ActualWidth > 0 ? ActualWidth : Monitor.Bounds.Width / ScaleX;

    private double ViewHeight => RootGrid.ActualHeight > 0
        ? RootGrid.ActualHeight
        : ActualHeight > 0 ? ActualHeight : Monitor.Bounds.Height / ScaleY;

    private double ScaleX => Monitor.ScaleX > 0 ? Monitor.ScaleX : 1;

    private double ScaleY => Monitor.ScaleY > 0 ? Monitor.ScaleY : 1;

    /// <summary>
    /// Фактическое отношение физических пикселей монитора к DIP окна. В штатном режиме
    /// совпадает с DPI монитора, но не зависит от кэша WPF при смене DPI.
    /// </summary>
    private double PixelScaleX => ViewWidth > 0 ? Monitor.Bounds.Width / ViewWidth : ScaleX;

    private double PixelScaleY => ViewHeight > 0 ? Monitor.Bounds.Height / ViewHeight : ScaleY;

    public void SetActive(bool active)
    {
        _active = active;
        UpdateToolbarVisibility();

        if (active && !_hintShown)
        {
            ShowHint(_mode switch
            {
                SelectionMode.FullScreen => "Весь экран · Enter — захват",
                _ when !_selectionRect.IsEmpty => "Enter — захват · Esc — отмена",
                _ => "Выделите фрагмент · Esc — отмена",
            });
        }
    }

    /// <summary>
    /// Задаёт готовую рамку захвата (например, контур активного окна) до показа оверлея.
    /// Координаты — физические пиксели виртуального рабочего стола.
    /// </summary>
    public void SetInitialSelection(PixelRect physicalRect)
    {
        _initialSelection = physicalRect;
    }

    private void UpdateToolbarVisibility()
    {
        var visible = _active && !_toolbarSuppressed;
        Toolbar.SetActive(visible);

        if (visible)
        {
            PositionToolbar();
        }
    }

    /// <summary>
    /// Скрывает панель на время формирования фрагмента: после отпускания мыши
    /// она снова появляется под выделением (или сверху по центру).
    /// </summary>
    private void SuppressToolbar(bool suppress)
    {
        if (_toolbarSuppressed == suppress)
        {
            return;
        }

        _toolbarSuppressed = suppress;
        UpdateToolbarVisibility();
    }

    private void OnViewSizeChanged()
    {
        if (_finished)
        {
            return;
        }

        MarkupLayer.SetBounds(ViewWidth, ViewHeight);
        Canvas.SetLeft(MarkupLayer, 0);
        Canvas.SetTop(MarkupLayer, 0);
        UpdateChrome();
    }

    private void ShowHint(string text)
    {
        _hintShown = true;
        HintText.Text = text;
        HintBadge.Visibility = Visibility.Visible;
        UpdateHintPosition();
        _hintTimer.Stop();
        _hintTimer.Start();
    }

    private void WireToolbar()
    {
        Toolbar.CaptureRequested += (_, action) => Finish(action);
        Toolbar.ModeChanged += (_, mode) => ApplyMode(mode);
        Toolbar.ToolChanged += (_, tool) =>
        {
            MarkupLayer.SetTool(tool);
            UpdateMarkupHistory();
        };
        Toolbar.ColorChanged += (_, color) => MarkupLayer.SetColor(color);
        Toolbar.ThicknessChanged += (_, thickness) => MarkupLayer.SetThickness(thickness);
        Toolbar.UndoRequested += (_, _) =>
        {
            CommitText();
            MarkupLayer.Undo();
        };
        Toolbar.RedoRequested += (_, _) =>
        {
            CommitText();
            MarkupLayer.Redo();
        };
        Toolbar.ClearRequested += (_, _) =>
        {
            CancelText();
            MarkupLayer.Clear();
        };
        MarkupLayer.HistoryChanged += (_, _) => UpdateMarkupHistory();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            ApplyWindowBounds();

            var width = ViewWidth;
            var height = ViewHeight;
            RootGrid.Measure(new Size(width, height));
            RootGrid.Arrange(new Rect(0, 0, width, height));
            RootGrid.UpdateLayout();

            MarkupLayer.SetBounds(width, height);
            Canvas.SetLeft(MarkupLayer, 0);
            Canvas.SetTop(MarkupLayer, 0);

            _selectionRect = Rect.Empty;
            _windowUnderCursor = null;

            if (!_initialSelection.IsEmpty)
            {
                _mode = SelectionMode.Rectangle;
                _selectionRect = ToLocalRect(_initialSelection);
                _initialSelection = PixelRect.Empty;
            }

            Toolbar.SetMode(_mode);
            Toolbar.SetMarkupEnabled(true);
            MarkupLayer.SetTool(Toolbar.Tool);
            MarkupLayer.SetColor(Toolbar.Color);
            MarkupLayer.SetThickness(Toolbar.Thickness);
            Toolbar.SetCompactMode(width < 720);
            UpdateMarkupHistory();

            UpdateChrome();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось инициализировать оверлей выбора области.", ex);
            Opacity = 1;
            Cancel();
            return;
        }

        Opacity = 1;
    }

    private void ApplyMode(SelectionMode mode)
    {
        if (_mode == mode)
        {
            Toolbar.SetMode(mode);
            return;
        }

        _mode = mode;
        _toolbarUserPosition = false;
        CancelText();
        MarkupLayer.Clear();
        Toolbar.SetMode(mode);

        _markupEnabled = mode != SelectionMode.Window;
        Toolbar.SetMarkupEnabled(_markupEnabled);
        MarkupLayer.SetTool(_markupEnabled ? Toolbar.Tool : QuickMarkupTool.None);

        _freeformPoints.Clear();
        _freeformClosed = false;
        _drag = DragKind.None;
        _windowUnderCursor = null;
        WindowHighlight.Visibility = Visibility.Collapsed;
        SuppressToolbar(false);

        switch (mode)
        {
            case SelectionMode.FullScreen:
                _selectionRect = new Rect(0, 0, ViewWidth, ViewHeight);
                break;

            case SelectionMode.Window:
                _selectionRect = Rect.Empty;
                EnsureWindowUnderCursor(force: true);
                break;

            default:
                _selectionRect = Rect.Empty;
                break;
        }

        UpdateChrome();

        if (mode == SelectionMode.Window)
        {
            ShowHint("Кликните по нужному окну");
        }
    }

    private void ApplyWindowBounds()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(handle, GwlStyle).ToInt64();
        style &= ~(WsCaption | WsThickFrame | WsBorder | WsDlgFrame);
        SetWindowLongPtr(handle, GwlStyle, new IntPtr(style));

        var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(exStyle | WsExToolWindow));

        var policy = DwmNcrpDisabled;
        try
        {
            DwmSetWindowAttribute(handle, DwmwaNcRenderingPolicy, ref policy, sizeof(int));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // На старых сборках DWM-атрибут недоступен — рамка всё равно уже убрана стилями.
        }

        SetWindowPos(
            handle,
            HwndTopmost,
            Monitor.Bounds.X,
            Monitor.Bounds.Y,
            Monitor.Bounds.Width,
            Monitor.Bounds.Height,
            SwpShowWindow | SwpNoActivate | SwpFrameChanged);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);

        if (_finished)
        {
            return;
        }

        var point = e.GetPosition(RootGrid);

        // Клик по полю ввода не должен ни завершать ввод, ни начинать новое выделение.
        if (_textBox is not null && IsInsideTextEditor(e.OriginalSource))
        {
            _textBox.Focus();
            return;
        }

        // За область-захват панель можно перетащить в любое место оверлея.
        if (Toolbar.Visibility == Visibility.Visible && Toolbar.IsDragGripSource(e.OriginalSource))
        {
            Focus();
            RaiseActivated();
            Toolbar.CloseFlyouts();
            BeginToolbarDrag(e.GetPosition(PanelCanvas));
            e.Handled = true;
            return;
        }

        // Проверка по источнику события, а не по IsMouseOver: панель могла появиться
        // под неподвижным курсором, и IsMouseOver ещё не успел обновиться.
        var wasOverToolbar = Toolbar.Visibility == Visibility.Visible && IsInsideToolbar(e.OriginalSource);

        Focus();
        RaiseActivated();

        if (wasOverToolbar)
        {
            return;
        }

        // Клик мимо поля ввода фиксирует набранный текст.
        CommitText();

        if (Toolbar.IsFlyoutOpen)
        {
            Toolbar.CloseFlyouts();
        }

        _dragStart = point;
        _selectionBeforeDrag = _selectionRect;
        _dragged = false;

        // Двойной клик по готовому тексту важнее ручек: он всегда открывает редактор,
        // даже если попал на ручку перемещения внутри подписи.
        if (e.ClickCount >= 2 && TryBeginExistingTextEdit(point))
        {
            e.Handled = true;
            return;
        }

        // Ручки уже выбранного элемента (в том числе поворота) имеют приоритет над
        // созданием нового текста/номера и над рисованием.
        if (TryBeginSelectedMarkupHandle(point))
        {
            e.Handled = true;
            return;
        }

        if (TryBeginTextEditing(point))
        {
            e.Handled = true;
            return;
        }

        if (TryBeginNumberSelection(point))
        {
            e.Handled = true;
            return;
        }

        if (TryBeginAnnotationEdit(point))
        {
            e.Handled = true;
            return;
        }

        if (TryBeginMarkup(point))
        {
            e.Handled = true;
            return;
        }

        switch (_mode)
        {
            case SelectionMode.Window:
                BeginWindowCapture(point);
                break;

            case SelectionMode.Freeform:
                BeginFreeform(point);
                break;

            case SelectionMode.FullScreen:
                break;

            default:
                BeginRectangle(point);
                break;
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_finished)
        {
            return;
        }

        var point = e.GetPosition(RootGrid);

        if (_drag != DragKind.None && e.LeftButton != MouseButtonState.Pressed)
        {
            AbortDrag();
            return;
        }

        switch (_drag)
        {
            case DragKind.Markup:
                MarkupLayer.Update(point, Keyboard.Modifiers);
                return;

            case DragKind.AnnotationEdit:
                MarkupLayer.UpdateEdit(point);
                return;

            case DragKind.New:
                _selectionRect = ClampToView(NormalizeRect(_dragStart, point));
                _dragged = true;
                UpdateChrome();
                return;

            case DragKind.Move:
                if (!_dragged && (point - _dragStart).Length < 3)
                {
                    return;
                }

                _dragged = true;
                _selectionRect = MoveRect(_selectionBeforeDrag, point - _dragStart);
                UpdateChrome();
                return;

            case DragKind.Resize:
                _selectionRect = ResizeRect(_selectionBeforeDrag, _activeHandle, point);
                _dragged = true;
                UpdateChrome();
                return;

            case DragKind.Freeform:
                AppendFreeformPoint(point);
                UpdateChrome();
                return;

            case DragKind.Toolbar:
                MoveToolbar(e.GetPosition(PanelCanvas));
                return;
        }

        if (_mode == SelectionMode.Window && !IsInsideToolbar(e.OriginalSource))
        {
            EnsureWindowUnderCursor(force: false);
        }

        UpdateCursor(point);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);

        if (_finished)
        {
            _drag = DragKind.None;
            return;
        }

        if (_drag == DragKind.Toolbar)
        {
            _drag = DragKind.None;
            return;
        }

        if (_drag != DragKind.None)
        {
            AbortDrag();
        }
    }

    /// <summary>
    /// Прерывает текущий жест без завершения захвата: отпускание кнопки вне окна,
    /// потеря захвата мыши, смена фокуса. Выделение остаётся в последнем корректном виде.
    /// </summary>
    private void AbortDrag()
    {
        if (_drag == DragKind.Markup)
        {
            MarkupLayer.Cancel();
            UpdateMarkupHistory();
        }
        else if (_drag == DragKind.AnnotationEdit)
        {
            MarkupLayer.CancelEdit();
        }
        else if (_drag == DragKind.Freeform)
        {
            _freeformPoints.Clear();
            _freeformClosed = false;
            _selectionRect = Rect.Empty;
        }
        else if (_drag == DragKind.New)
        {
            var physical = ToPhysicalRect(_selectionRect);
            if (physical.Width < MinPhysicalSize || physical.Height < MinPhysicalSize)
            {
                _selectionRect = _selectionBeforeDrag.IsEmpty
                    ? new Rect(0, 0, ViewWidth, ViewHeight)
                    : _selectionBeforeDrag;
            }
        }

        _drag = DragKind.None;
        _activeHandle = SelectionHandle.None;
        _dragged = false;
        SuppressToolbar(false);
        UpdateChrome();
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);

        if (_finished)
        {
            return;
        }

        var point = e.GetPosition(RootGrid);

        switch (_drag)
        {
            case DragKind.Toolbar:
                _drag = DragKind.None;
                ReleaseMouseCapture();
                e.Handled = true;
                return;

            case DragKind.Markup:
                MarkupLayer.End();
                _drag = DragKind.None;
                ReleaseMouseCapture();
                UpdateMarkupHistory();
                e.Handled = true;
                return;

            case DragKind.AnnotationEdit:
                MarkupLayer.EndEdit();
                _drag = DragKind.None;
                ReleaseMouseCapture();
                e.Handled = true;
                return;

            case DragKind.Freeform:
                EndFreeform(point);
                return;

            case DragKind.New:
                _drag = DragKind.None;
                ReleaseMouseCapture();
                FinishNewSelection();
                e.Handled = true;
                return;

            case DragKind.Move:
                _drag = DragKind.None;
                ReleaseMouseCapture();

                if (!_dragged)
                {
                    Finish(CaptureAction.Capture);
                }

                e.Handled = true;
                return;

            case DragKind.Resize:
                _drag = DragKind.None;
                ReleaseMouseCapture();
                e.Handled = true;
                return;
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        if (_finished)
        {
            return;
        }

        // Пока открыт ввод текста, клавиши принадлежат ему (Enter — принять, Esc — отменить).
        if (_textBox is not null)
        {
            return;
        }

        var control = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

        if (e.Key == Key.Escape)
        {
            if (Toolbar.IsFlyoutOpen)
            {
                Toolbar.CloseFlyouts();
            }
            else
            {
                Cancel();
            }

            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            Finish(CaptureAction.Capture);
            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.S)
        {
            Finish(CaptureAction.SaveAs);
            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.C)
        {
            Finish(CaptureAction.CopyOnly);
            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.E)
        {
            ToggleMarkup();
            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.Z)
        {
            MarkupLayer.Undo();
            e.Handled = true;
            return;
        }

        if (control && e.Key == Key.Y)
        {
            MarkupLayer.Redo();
            e.Handled = true;
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            if (NudgeSelection(e.Key, shift ? 10 : 1))
            {
                e.Handled = true;
            }
        }
    }

    protected override void OnPreviewMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonDown(e);

        if (_textBox is not null)
        {
            CancelText();
        }
        else if (Toolbar.IsFlyoutOpen)
        {
            Toolbar.CloseFlyouts();
        }
        else
        {
            Cancel();
        }

        e.Handled = true;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        RaiseActivated();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hintTimer.Stop();

        if (!_finished)
        {
            _finished = true;
            Cancelled?.Invoke(this, EventArgs.Empty);
        }

        base.OnClosed(e);
    }

    internal void ApplyTestSelection(PixelRect physicalRect)
    {
        _mode = SelectionMode.Rectangle;
        _selectionRect = ToLocalRect(physicalRect);
        _markupEnabled = true;
        _active = true;
        _toolbarSuppressed = false;

        Toolbar.SetMode(_mode);
        Toolbar.SetMarkupEnabled(true);
        MarkupLayer.SetTool(Toolbar.Tool);
        MarkupLayer.SetColor(Toolbar.Color);
        MarkupLayer.SetThickness(Toolbar.Thickness);
        Toolbar.SetActive(true);

        PrepareForRender();
    }

    internal void ApplyTestFullScreen()
    {
        _mode = SelectionMode.FullScreen;
        _selectionRect = new Rect(0, 0, ViewWidth, ViewHeight);
        _markupEnabled = true;
        _active = true;
        _toolbarSuppressed = false;

        Toolbar.SetMode(_mode);
        Toolbar.SetMarkupEnabled(true);
        MarkupLayer.SetTool(Toolbar.Tool);
        Toolbar.SetActive(true);

        PrepareForRender();
    }

    internal void ApplyTestInitial()
    {
        _mode = SelectionMode.Rectangle;
        _selectionRect = Rect.Empty;
        _windowUnderCursor = null;
        _markupEnabled = true;
        _freeformPoints.Clear();
        _freeformClosed = false;
        _active = true;
        _toolbarSuppressed = false;

        Toolbar.SetMode(_mode);
        Toolbar.SetMarkupEnabled(true);
        MarkupLayer.SetTool(Toolbar.Tool);
        MarkupLayer.SetColor(Toolbar.Color);
        MarkupLayer.SetThickness(Toolbar.Thickness);
        Toolbar.SetActive(true);

        PrepareForRender();
    }

    internal void ApplyTestThickness(double thickness)
    {
        Toolbar.SetThickness(thickness);
        MarkupLayer.SetThickness(thickness);
    }

    internal void ApplyTestStroke(QuickMarkupTool tool)
    {
        if (_selectionRect.IsEmpty)
        {
            throw new InvalidOperationException("Для штриха нужно выделение.");
        }

        Toolbar.SetTool(tool);
        MarkupLayer.SetTool(tool);

        var y = _selectionRect.Top + _selectionRect.Height * 0.5;
        var start = new Point(_selectionRect.Left + _selectionRect.Width * 0.2, y);
        var endY = tool is QuickMarkupTool.Rectangle or QuickMarkupTool.Ellipse or QuickMarkupTool.Blur
            ? y + _selectionRect.Height * 0.25
            : y;
        var end = new Point(_selectionRect.Left + _selectionRect.Width * 0.8, endY);

        if (!TryBeginMarkup(start))
        {
            throw new InvalidOperationException($"Инструмент {tool} не начал штрих.");
        }

        if (tool != QuickMarkupTool.Number)
        {
            MarkupLayer.Update(end);
        }

        MarkupLayer.End();
        _drag = DragKind.None;
        ReleaseMouseCapture();
        UpdateMarkupHistory();
    }

    internal void ApplyTestFreeform(PixelRect physicalBounds, IReadOnlyList<PixelPoint> physicalPolygon)
    {
        ArgumentNullException.ThrowIfNull(physicalPolygon);

        _mode = SelectionMode.Freeform;
        _markupEnabled = true;
        _active = true;
        _toolbarSuppressed = false;
        _selectionRect = ToLocalRect(physicalBounds);
        _freeformPoints.Clear();
        _freeformClosed = true;

        foreach (var point in physicalPolygon)
        {
            _freeformPoints.Add(new Point(
                (point.X - Monitor.Bounds.X) / PixelScaleX,
                (point.Y - Monitor.Bounds.Y) / PixelScaleY));
        }

        Toolbar.SetMode(_mode);
        Toolbar.SetMarkupEnabled(true);
        MarkupLayer.SetTool(Toolbar.Tool);
        Toolbar.SetActive(true);

        PrepareForRender();
    }

    internal void ApplyTestMarkup()
    {
        Toolbar.SetTool(QuickMarkupTool.Rectangle);
        MarkupLayer.SetTool(QuickMarkupTool.Rectangle);
        MarkupLayer.AddSampleForTest();
        UpdateMarkupHistory();
    }

    internal void ApplyTestText(string text)
    {
        if (_selectionRect.IsEmpty)
        {
            throw new InvalidOperationException("Для текста нужно выделение.");
        }

        Toolbar.SetTool(QuickMarkupTool.Text);
        MarkupLayer.SetTool(QuickMarkupTool.Text);
        BeginTextEditing(
            new Point(
                _selectionRect.Left + _selectionRect.Width * 0.15,
                _selectionRect.Top + _selectionRect.Height * 0.65));

        if (_textBox is null)
        {
            throw new InvalidOperationException("Поле ввода текста не открылось.");
        }

        _textBox.Text = text;
        CommitText();

        if (_textBox is not null)
        {
            throw new InvalidOperationException("Поле ввода текста не закрылось после фиксации.");
        }

        UpdateMarkupHistory();
    }

    internal void ApplyTestWindow(WindowInfo window)
    {
        ApplyMode(SelectionMode.Window);

        if (!SelectWindowForArea(window))
        {
            throw new InvalidOperationException("Окно не превратилось в рамку захвата области.");
        }

        if (_mode != SelectionMode.Rectangle || _selectionRect.IsEmpty)
        {
            throw new InvalidOperationException("После выбора окна оверлей не перешёл в режим области.");
        }
    }

    internal Point ToolbarPositionForTest =>
        new(Canvas.GetLeft(Toolbar), Canvas.GetTop(Toolbar));

    internal void ApplyTestToolbarDrag(Point delta)
    {
        BeginToolbarDrag(new Point(0, 0));
        MoveToolbar(delta);
        _drag = DragKind.None;
        ReleaseMouseCapture();
        UpdateChrome();
    }

    internal CapturedImage? RenderTestMarkup() =>
        MarkupLayer.RenderMarkup(Monitor, ToPhysicalRect(GetFreeformAwareSelection()));

    internal CapturedImage? RenderMarkupForTest(PixelRect region, bool addSample)
    {
        if (addSample)
        {
            MarkupLayer.AddSampleForTest();
        }

        return MarkupLayer.RenderMarkup(Monitor, region);
    }

    internal void ApplyTestFlyout()
    {
        Toolbar.OpenCaptureMenuForTest();
        UpdateChrome();
        UpdateLayout();
    }

    internal void ApplyTestToolFlyout()
    {
        Toolbar.OpenToolsMenuForTest();
        UpdateChrome();
        UpdateLayout();
    }

    internal void ApplyTestCloseFlyout()
    {
        Toolbar.CloseFlyouts();
        UpdateLayout();
    }

    internal void ApplyTestColorFlyout()
    {
        Toolbar.OpenColorMenuForTest();
        UpdateChrome();
        UpdateLayout();
    }

    internal void ApplyTestThicknessFlyout()
    {
        Toolbar.OpenThicknessMenuForTest();
        UpdateChrome();
        UpdateLayout();
    }

    internal RegionSelectionResult? BuildResultForTest(CaptureAction action) =>
        TryBuildResult(action, out var result) ? result : null;

    internal void ApplyTestHint(bool visible)
    {
        if (visible)
        {
            ShowHint(_mode == SelectionMode.FullScreen
                ? "Весь экран · Enter — захват"
                : "Выделите фрагмент · Esc — отмена");
            return;
        }

        _hintTimer.Stop();
        HintBadge.Visibility = Visibility.Collapsed;
    }

    private void PrepareForRender()
    {
        MarkupLayer.SetBounds(ViewWidth, ViewHeight);
        Canvas.SetLeft(MarkupLayer, 0);
        Canvas.SetTop(MarkupLayer, 0);
        MarkupLayer.SetClip(_selectionRect);
        MarkupLayer.Visibility = _markupEnabled && _mode != SelectionMode.Window
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateChrome();
        UpdateLayout();
    }

    private void BeginWindowCapture(Point point)
    {
        EnsureWindowUnderCursor(force: true, point);

        if (!SelectWindowForArea(_windowUnderCursor))
        {
            _drag = DragKind.None;
            ShowHint("Под курсором нет окна для захвата");
        }
    }

    /// <summary>
    /// Окно под курсором поднимается над остальными окнами и превращается в обычную
    /// рамку захвата области: дальше работают разметка, изменение размера и действия панели.
    /// </summary>
    private bool SelectWindowForArea(WindowInfo? window)
    {
        if (window is not { CanBeCaptured: true } || window.IsShellWindow)
        {
            return false;
        }

        var local = ToLocalRect(window.Bounds);
        if (local.IsEmpty)
        {
            return false;
        }

        RaiseWindowAboveOthers(window.Handle);

        // Переключаемся на «Прямоугольник»: окно больше не снимается отдельным путём,
        // а участвует в том же конвейере, что и выделенная область.
        ApplyMode(SelectionMode.Rectangle);
        _selectionRect = local;
        _windowUnderCursor = null;
        WindowHighlight.Visibility = Visibility.Collapsed;
        _active = true;
        SuppressToolbar(false);
        UpdateChrome();
        ShowHint("Окно выбрано · Enter — захват");
        return true;
    }

    private void RaiseWindowAboveOthers(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
        {
            return;
        }

        // HWND_TOP поднимает выбранное окно над остальными, не забирая фокус.
        SetWindowPos(
            handle,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpAsyncWindowPos);

        // Оверлей обязан остаться выше: выбранное окно может само быть topmost.
        var overlay = new WindowInteropHelper(this).Handle;
        if (overlay != IntPtr.Zero)
        {
            SetWindowPos(
                overlay,
                HwndTopmost,
                0,
                0,
                0,
                0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }

    private void BeginToolbarDrag(Point point)
    {
        var left = Canvas.GetLeft(Toolbar);
        var top = Canvas.GetTop(Toolbar);

        _toolbarUserPosition = true;
        _toolbarDragOrigin = point;
        _toolbarOrigin = new Point(
            double.IsNaN(left) ? ToolbarGap : left,
            double.IsNaN(top) ? TopPanelMargin : top);
        _drag = DragKind.Toolbar;
        CaptureMouse();
    }

    private void MoveToolbar(Point point)
    {
        var width = Toolbar.ActualWidth > 0 ? Toolbar.ActualWidth : Toolbar.DesiredSize.Width;
        var height = Toolbar.ActualHeight > 0 ? Toolbar.ActualHeight : Toolbar.DesiredSize.Height;

        var left = _toolbarOrigin.X + (point.X - _toolbarDragOrigin.X);
        var top = _toolbarOrigin.Y + (point.Y - _toolbarDragOrigin.Y);

        left = Math.Clamp(left, ToolbarGap, Math.Max(ToolbarGap, ViewWidth - width - ToolbarGap));
        top = Math.Clamp(top, ToolbarGap, Math.Max(ToolbarGap, ViewHeight - height - ToolbarGap));

        Canvas.SetLeft(Toolbar, left);
        Canvas.SetTop(Toolbar, top);
        Toolbar.FlyoutOpensBelow = top < height + ToolbarGap;
    }

    private void BeginFreeform(Point point)
    {
        _drag = DragKind.Freeform;
        _freeformPoints.Clear();
        _freeformClosed = false;
        _selectionRect = Rect.Empty;
        MarkupLayer.Clear();
        SuppressToolbar(true);
        AppendFreeformPoint(point);
        CaptureMouse();
        UpdateChrome();
    }

    private void AppendFreeformPoint(Point point)
    {
        var clamped = ClampPoint(point);

        if (_freeformPoints.Count > 0)
        {
            var last = _freeformPoints[^1];
            if (Math.Abs(last.X - clamped.X) < 1.5 && Math.Abs(last.Y - clamped.Y) < 1.5)
            {
                return;
            }
        }

        _freeformPoints.Add(clamped);
    }

    private void EndFreeform(Point point)
    {
        _drag = DragKind.None;
        ReleaseMouseCapture();
        AppendFreeformPoint(point);

        var bounds = BoundsOf(_freeformPoints);
        var physical = ToPhysicalRect(bounds);

        if (_freeformPoints.Count < 3 || physical.Width < MinPhysicalSize || physical.Height < MinPhysicalSize)
        {
            _freeformPoints.Clear();
            _freeformClosed = false;
            _selectionRect = Rect.Empty;
            SuppressToolbar(false);
            UpdateChrome();
            ShowHint("Нарисуйте замкнутую область");
            return;
        }

        _selectionRect = bounds;
        _freeformClosed = true;
        SuppressToolbar(false);
        UpdateChrome();
    }

    private void BeginRectangle(Point point)
    {
        var handle = HitTestHandle(point);

        if (handle is not SelectionHandle.None and not SelectionHandle.Move)
        {
            _drag = DragKind.Resize;
            _activeHandle = handle;
            CaptureMouse();
            return;
        }

        if (handle == SelectionHandle.Move && !_selectionRect.IsEmpty)
        {
            _drag = DragKind.Move;
            CaptureMouse();
            return;
        }

        _drag = DragKind.New;
        MarkupLayer.Clear();
        SuppressToolbar(true);
        _selectionRect = new Rect(point, point);
        CaptureMouse();
        UpdateChrome();
    }

    private void FinishNewSelection()
    {
        var physical = ToPhysicalRect(_selectionRect);
        var invalid = physical.Width < MinPhysicalSize || physical.Height < MinPhysicalSize;

        if (invalid)
        {
            _selectionRect = _selectionBeforeDrag;
        }

        SuppressToolbar(false);
        UpdateChrome();

        if (invalid)
        {
            ShowHint("Выделите фрагмент мышью");
        }
    }

    private bool TryBeginExistingTextEdit(Point point)
    {
        if (!_markupEnabled
            || _mode == SelectionMode.Window
            || MarkupLayer.Tool != QuickMarkupTool.Text
            || _selectionRect.IsEmpty
            || !_selectionRect.Contains(point))
        {
            return false;
        }

        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        if (!MarkupLayer.TryBeginTextEdit(point, out var text, out var bounds))
        {
            return false;
        }

        BeginTextEditing(
            new Point(bounds.X, bounds.Y),
            text,
            isExisting: true);
        return true;
    }

    private bool TryBeginTextEditing(Point point)
    {
        if (!_markupEnabled || _mode == SelectionMode.Window || MarkupLayer.Tool != QuickMarkupTool.Text)
        {
            return false;
        }

        if (_selectionRect.IsEmpty || !_selectionRect.Contains(point))
        {
            return false;
        }

        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        if (MarkupLayer.HasTextAt(point))
        {
            // Одиночный клик выделяет готовый текст и даёт ручки перемещения/поворота.
            if (MarkupLayer.TrySelectTextAt(point))
            {
                _drag = DragKind.AnnotationEdit;
                CaptureMouse();
                return true;
            }

            return false;
        }

        BeginTextEditing(point);
        return true;
    }

    private bool TryBeginSelectedMarkupHandle(Point point)
    {
        if (!_markupEnabled
            || _mode == SelectionMode.Window
            || MarkupLayer.Tool is QuickMarkupTool.None or QuickMarkupTool.Eraser
            || _selectionRect.IsEmpty
            || !_selectionRect.Contains(point))
        {
            return false;
        }

        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        if (!MarkupLayer.TryBeginSelectedHandleEdit(point))
        {
            return false;
        }

        _drag = DragKind.AnnotationEdit;
        CaptureMouse();
        return true;
    }

    private bool TryBeginNumberSelection(Point point)
    {
        if (!_markupEnabled
            || _mode == SelectionMode.Window
            || MarkupLayer.Tool != QuickMarkupTool.Number
            || _selectionRect.IsEmpty
            || !_selectionRect.Contains(point))
        {
            return false;
        }

        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        if (!MarkupLayer.TrySelectNumberAt(point))
        {
            return false;
        }

        _drag = DragKind.AnnotationEdit;
        CaptureMouse();
        return true;
    }

    private void BeginTextEditing(Point point, string initialText = "", bool isExisting = false)
    {
        CancelText();
        _editingExistingText = isExisting;

        var brush = new SolidColorBrush(MarkupLayer.Color);
        brush.Freeze();

        var box = new TextBox
        {
            MinWidth = 140,
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = brush,
            CaretBrush = brush,
            Background = new SolidColorBrush(Color.FromArgb(0x46, 0, 0, 0)),
            BorderBrush = brush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            AcceptsReturn = false,
        };

        Canvas.SetLeft(box, Math.Clamp(point.X, 0, Math.Max(0, ViewWidth - 140)));
        Canvas.SetTop(box, Math.Clamp(point.Y, 0, Math.Max(0, ViewHeight - 32)));
        TextEditLayer.Children.Add(box);
        _textBox = box;

        box.KeyDown += OnTextEditorKeyDown;
        box.LostFocus += OnTextEditorLostFocus;

        if (!string.IsNullOrEmpty(initialText))
        {
            box.Text = initialText;
            box.SelectAll();
        }

        box.Focus();
        Keyboard.Focus(box);
    }

    private void OnTextEditorKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitText();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            CancelText();
            e.Handled = true;
        }
    }

    private void OnTextEditorLostFocus(object sender, RoutedEventArgs e)
    {
        if (!_textCommitting)
        {
            CommitText();
        }
    }

    private void CommitText()
    {
        if (_textBox is null || _textCommitting)
        {
            return;
        }

        _textCommitting = true;

        try
        {
            var box = _textBox;
            _textBox = null;
            var wasExisting = _editingExistingText;
            _editingExistingText = false;

            box.KeyDown -= OnTextEditorKeyDown;
            box.LostFocus -= OnTextEditorLostFocus;

            var text = box.Text;
            var left = Canvas.GetLeft(box);
            var top = Canvas.GetTop(box);
            TextEditLayer.Children.Remove(box);

            if (wasExisting)
            {
                MarkupLayer.CommitTextEdit(text);
            }
            else if (!string.IsNullOrWhiteSpace(text))
            {
                MarkupLayer.AddText(
                    new Point(double.IsNaN(left) ? 0 : left, double.IsNaN(top) ? 0 : top),
                    text);
                UpdateMarkupHistory();
            }
        }
        finally
        {
            _textCommitting = false;
        }

        Focus();
        UpdateChrome();
    }

    private void CancelText()
    {
        if (_textBox is null)
        {
            return;
        }

        _textCommitting = true;

        try
        {
            var box = _textBox;
            _textBox = null;
            box.KeyDown -= OnTextEditorKeyDown;
            box.LostFocus -= OnTextEditorLostFocus;
            TextEditLayer.Children.Remove(box);

            if (_editingExistingText)
            {
                _editingExistingText = false;
                MarkupLayer.CancelTextEdit();
            }
        }
        finally
        {
            _textCommitting = false;
        }
    }

    private bool IsInsideTextEditor(object? source)
    {
        var current = source as DependencyObject;

        while (current is not null)
        {
            if (current is TextBox)
            {
                return true;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private bool TryBeginAnnotationEdit(Point point)
    {
        if (!_markupEnabled || _mode == SelectionMode.Window)
        {
            return false;
        }

        if (MarkupLayer.Tool is QuickMarkupTool.None or QuickMarkupTool.Number
            or QuickMarkupTool.Eraser or QuickMarkupTool.Text)
        {
            return false;
        }

        if (_selectionRect.IsEmpty || !_selectionRect.Contains(point))
        {
            return false;
        }

        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        if (!MarkupLayer.TryBeginEdit(point))
        {
            return false;
        }

        _drag = DragKind.AnnotationEdit;
        CaptureMouse();
        return true;
    }

    private bool TryBeginMarkup(Point point)
    {
        if (!_markupEnabled || _mode == SelectionMode.Window || MarkupLayer.Tool == QuickMarkupTool.None)
        {
            return false;
        }

        if (_selectionRect.IsEmpty || !_selectionRect.Contains(point))
        {
            return false;
        }

        // Маркеры изменения размера важнее рисования: иначе активный инструмент
        // не даст изменить границы фрагмента.
        if (_mode == SelectionMode.Rectangle
            && HitTestHandle(point) is not SelectionHandle.None and not SelectionHandle.Move)
        {
            return false;
        }

        _drag = DragKind.Markup;
        MarkupLayer.Begin(point, Keyboard.Modifiers);
        CaptureMouse();
        return true;
    }

    private void ToggleMarkup()
    {
        if (_mode == SelectionMode.Window)
        {
            ShowHint("Быстрая разметка недоступна для захвата окна");
            return;
        }

        _markupEnabled = !_markupEnabled;
        MarkupLayer.Cancel();
        MarkupLayer.SetTool(_markupEnabled ? Toolbar.Tool : QuickMarkupTool.None);
        Toolbar.SetMarkupEnabled(_markupEnabled);
        UpdateChrome();
    }

    private bool NudgeSelection(Key key, double amount)
    {
        if (_mode != SelectionMode.Rectangle || _selectionRect.IsEmpty)
        {
            return false;
        }

        var (dx, dy) = key switch
        {
            Key.Left => (-amount, 0.0),
            Key.Right => (amount, 0.0),
            Key.Up => (0.0, -amount),
            Key.Down => (0.0, amount),
            _ => (0.0, 0.0),
        };

        _selectionRect = MoveRect(_selectionRect, new Vector(dx, dy));
        UpdateChrome();
        return true;
    }

    private void EnsureWindowUnderCursor(bool force, Point? dipPoint = null)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastWindowQueryUtc).TotalMilliseconds < WindowQueryIntervalMs)
        {
            return;
        }

        _lastWindowQueryUtc = now;

        int physicalX;
        int physicalY;

        if (dipPoint is { } point)
        {
            (physicalX, physicalY) = ToPhysicalPoint(point);
        }
        else
        {
            var cursor = GetCursorPosition();
            physicalX = cursor.X;
            physicalY = cursor.Y;
        }

        var window = WindowEnumerator.GetWindowAt(physicalX, physicalY);

        if (window is null || !window.CanBeCaptured || window.IsShellWindow)
        {
            if (_mode == SelectionMode.Window)
            {
                _windowUnderCursor = null;
                WindowHighlight.Visibility = Visibility.Collapsed;
            }

            return;
        }

        _windowUnderCursor = window;

        if (_mode != SelectionMode.Window)
        {
            return;
        }

        var local = ToLocalRect(window.Bounds);
        if (local.IsEmpty)
        {
            _windowUnderCursor = null;
            WindowHighlight.Visibility = Visibility.Collapsed;
            return;
        }

        _selectionRect = local;

        Canvas.SetLeft(WindowHighlight, local.X);
        Canvas.SetTop(WindowHighlight, local.Y);
        WindowHighlight.Width = local.Width;
        WindowHighlight.Height = local.Height;
        WindowHighlight.Visibility = Visibility.Visible;

        UpdateChrome();
    }

    private void UpdateChrome()
    {
        var viewWidth = ViewWidth;
        var viewHeight = ViewHeight;

        if (viewWidth <= 0 || viewHeight <= 0)
        {
            return;
        }

        var full = new RectangleGeometry(new Rect(0, 0, viewWidth, viewHeight));
        var hole = BuildSelectionGeometry();

        DimPath.Data = hole is null
            ? full
            : new CombinedGeometry(GeometryCombineMode.Exclude, full, hole);

        var showOutline = hole is not null && _mode is SelectionMode.Rectangle or SelectionMode.Freeform;
        SelectionOutline.Data = hole;
        SelectionOutline.Visibility = showOutline ? Visibility.Visible : Visibility.Collapsed;

        var showHandles = _mode == SelectionMode.Rectangle && !_selectionRect.IsEmpty;
        UpdateHandleVisibility(showHandles);

        if (showHandles)
        {
            PositionHandles(_selectionRect);
        }

        MarkupLayer.Visibility = _markupEnabled && _mode != SelectionMode.Window
            ? Visibility.Visible
            : Visibility.Collapsed;
        MarkupLayer.SetClip(_selectionRect);

        UpdateSizeBadge();
        UpdateHintPosition();
        PositionToolbar();
        Toolbar.SetCaptureEnabled(CanCapture());
    }

    private bool CanCapture()
    {
        if (_mode == SelectionMode.Window)
        {
            return _windowUnderCursor is { CanBeCaptured: true };
        }

        if (_mode == SelectionMode.Freeform)
        {
            if (!_freeformClosed || _freeformPoints.Count < 3)
            {
                return false;
            }

            var freeform = ToPhysicalRect(BoundsOf(_freeformPoints));
            return freeform.Width >= MinPhysicalSize && freeform.Height >= MinPhysicalSize;
        }

        if (_mode == SelectionMode.FullScreen)
        {
            return true;
        }

        var rect = ToPhysicalRect(_selectionRect);
        return rect.Width >= MinPhysicalSize && rect.Height >= MinPhysicalSize;
    }

    private Geometry? BuildSelectionGeometry()
    {
        if (_mode == SelectionMode.Freeform)
        {
            if (_freeformPoints.Count < 2)
            {
                return null;
            }

            var figure = new PathFigure
            {
                StartPoint = _freeformPoints[0],
                IsClosed = _freeformClosed,
                IsFilled = _freeformPoints.Count >= 3,
            };

            for (var index = 1; index < _freeformPoints.Count; index++)
            {
                figure.Segments.Add(new LineSegment(_freeformPoints[index], true));
            }

            var geometry = new PathGeometry();
            geometry.Figures.Add(figure);
            geometry.Freeze();
            return geometry;
        }

        if (_selectionRect.IsEmpty || _selectionRect.Width <= 0 || _selectionRect.Height <= 0)
        {
            return null;
        }

        return new RectangleGeometry(_selectionRect);
    }

    private void UpdateHandleVisibility(bool visible)
    {
        var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        CornerTopLeft.Visibility = visibility;
        CornerTopRight.Visibility = visibility;
        CornerBottomLeft.Visibility = visibility;
        CornerBottomRight.Visibility = visibility;
        EdgeLeft.Visibility = visibility;
        EdgeTop.Visibility = visibility;
        EdgeRight.Visibility = visibility;
        EdgeBottom.Visibility = visibility;
    }

    private void PositionHandles(Rect rect)
    {
        Place(CornerTopLeft, rect.Left, rect.Top);
        Place(CornerTopRight, rect.Right, rect.Top);
        Place(CornerBottomLeft, rect.Left, rect.Bottom);
        Place(CornerBottomRight, rect.Right, rect.Bottom);

        Place(EdgeLeft, rect.Left, rect.Top + rect.Height / 2);
        Place(EdgeTop, rect.Left + rect.Width / 2, rect.Top);
        Place(EdgeRight, rect.Right, rect.Top + rect.Height / 2);
        Place(EdgeBottom, rect.Left + rect.Width / 2, rect.Bottom);
    }

    private static void Place(FrameworkElement element, double x, double y)
    {
        Canvas.SetLeft(element, x - element.Width / 2);
        Canvas.SetTop(element, y - element.Height / 2);
    }

    private void UpdateSizeBadge()
    {
        var rect = GetFreeformAwareSelection();
        if (rect.IsEmpty || rect.Width < 1 || rect.Height < 1)
        {
            SizeBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var physical = ToPhysicalRect(rect);
        if (physical.IsEmpty)
        {
            SizeBadge.Visibility = Visibility.Collapsed;
            return;
        }

        SizeText.Text = $"{physical.Width} × {physical.Height} px";
        SizeBadge.Visibility = Visibility.Visible;
        SizeBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var badgeWidth = SizeBadge.DesiredSize.Width;
        var badgeHeight = SizeBadge.DesiredSize.Height;
        double left;
        double top;

        if (_mode == SelectionMode.Freeform && _freeformPoints.Count > 0)
        {
            // В произвольной форме угол bounding box часто лежит вне контура:
            // ставим плашку в центроид вершин.
            var sumX = 0.0;
            var sumY = 0.0;

            foreach (var point in _freeformPoints)
            {
                sumX += point.X;
                sumY += point.Y;
            }

            left = sumX / _freeformPoints.Count - badgeWidth / 2;
            top = sumY / _freeformPoints.Count - badgeHeight / 2;
        }
        else
        {
            left = rect.Left + 6;
            top = rect.Top + 6;

            if (top + badgeHeight > ViewHeight)
            {
                top = rect.Bottom - badgeHeight - 6;
            }
        }

        left = Math.Clamp(left, 0, Math.Max(0, ViewWidth - badgeWidth));
        top = Math.Clamp(top, 0, Math.Max(0, ViewHeight - badgeHeight));

        Canvas.SetLeft(SizeBadge, left);
        Canvas.SetTop(SizeBadge, top);
    }

    private void UpdateHintPosition()
    {
        HintBadge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = HintBadge.DesiredSize.Width;
        var height = HintBadge.DesiredSize.Height;
        var left = Math.Max(8, (ViewWidth - width) / 2);
        var top = Math.Max(8, ViewHeight - height - 24);
        Canvas.SetLeft(HintBadge, left);
        Canvas.SetTop(HintBadge, top);
    }

    private void PositionToolbar()
    {
        if (Toolbar.Visibility != Visibility.Visible)
        {
            return;
        }

        Toolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = Toolbar.DesiredSize;
        var viewWidth = ViewWidth;
        var viewHeight = ViewHeight;

        // После ручного перетаскивания панель не возвращается к выделению:
        // сохраняем её позицию и только не даём выйти за пределы оверлея.
        if (_toolbarUserPosition)
        {
            var currentLeft = Canvas.GetLeft(Toolbar);
            var currentTop = Canvas.GetTop(Toolbar);
            currentLeft = double.IsNaN(currentLeft) ? ToolbarGap : currentLeft;
            currentTop = double.IsNaN(currentTop) ? TopPanelMargin : currentTop;

            currentLeft = Math.Clamp(currentLeft, ToolbarGap, Math.Max(ToolbarGap, viewWidth - size.Width - ToolbarGap));
            currentTop = Math.Clamp(currentTop, ToolbarGap, Math.Max(ToolbarGap, viewHeight - size.Height - ToolbarGap));

            Toolbar.FlyoutOpensBelow = currentTop < size.Height + ToolbarGap;
            Canvas.SetLeft(Toolbar, currentLeft);
            Canvas.SetTop(Toolbar, currentTop);
            return;
        }

        var topCenter = _mode is SelectionMode.FullScreen or SelectionMode.Window
            || _selectionRect.IsEmpty;

        if (topCenter)
        {
            var centered = Math.Clamp(
                (viewWidth - size.Width) / 2,
                ToolbarGap,
                Math.Max(ToolbarGap, viewWidth - size.Width - ToolbarGap));

            Toolbar.FlyoutOpensBelow = true;
            Canvas.SetLeft(Toolbar, centered);
            Canvas.SetTop(Toolbar, TopPanelMargin);
            return;
        }

        var left = Math.Clamp(
            _selectionRect.Left,
            ToolbarGap,
            Math.Max(ToolbarGap, viewWidth - size.Width - ToolbarGap));

        var below = _selectionRect.Bottom + ToolbarGap;
        double top;
        var flyoutBelow = false;

        if (below + size.Height <= viewHeight - ToolbarGap)
        {
            top = below;
        }
        else if (_selectionRect.Top - size.Height - ToolbarGap >= ToolbarGap)
        {
            top = _selectionRect.Top - size.Height - ToolbarGap;
            flyoutBelow = true;
        }
        else
        {
            top = Math.Max(ToolbarGap, viewHeight - size.Height - ToolbarGap);
            flyoutBelow = true;
        }

        Toolbar.FlyoutOpensBelow = flyoutBelow;
        Canvas.SetLeft(Toolbar, left);
        Canvas.SetTop(Toolbar, top);
    }

    private bool IsInsideToolbar(object? source)
    {
        var current = source as DependencyObject;

        while (current is not null)
        {
            if (ReferenceEquals(current, Toolbar))
            {
                return true;
            }

            current = current is Visual
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void UpdateCursor(Point point)
    {
        if (_markupEnabled
            && _mode != SelectionMode.Window
            && MarkupLayer.TryGetHandleCursor(point, out var handleCursor))
        {
            Cursor = handleCursor;
            return;
        }

        if (_mode != SelectionMode.Window
            && MarkupLayer.Tool == QuickMarkupTool.Text
            && _selectionRect.Contains(point))
        {
            Cursor = Cursors.IBeam;
            return;
        }

        if (_mode != SelectionMode.Rectangle
            || (MarkupLayer.Tool != QuickMarkupTool.None && _selectionRect.Contains(point)))
        {
            Cursor = Cursors.Cross;
            return;
        }

        var handle = HitTestHandle(point);
        Cursor = handle switch
        {
            SelectionHandle.Move => Cursors.SizeAll,
            SelectionHandle.Left or SelectionHandle.Right => Cursors.SizeWE,
            SelectionHandle.Top or SelectionHandle.Bottom => Cursors.SizeNS,
            SelectionHandle.TopLeft or SelectionHandle.BottomRight => Cursors.SizeNWSE,
            SelectionHandle.TopRight or SelectionHandle.BottomLeft => Cursors.SizeNESW,
            _ => Cursors.Cross,
        };
    }

    private SelectionHandle HitTestHandle(Point point)
    {
        if (_selectionRect.IsEmpty)
        {
            return SelectionHandle.None;
        }

        var rect = _selectionRect;
        var nearLeft = Math.Abs(point.X - rect.Left) <= HandleTolerance;
        var nearRight = Math.Abs(point.X - rect.Right) <= HandleTolerance;
        var nearTop = Math.Abs(point.Y - rect.Top) <= HandleTolerance;
        var nearBottom = Math.Abs(point.Y - rect.Bottom) <= HandleTolerance;
        var insideX = point.X >= rect.Left - HandleTolerance && point.X <= rect.Right + HandleTolerance;
        var insideY = point.Y >= rect.Top - HandleTolerance && point.Y <= rect.Bottom + HandleTolerance;

        if (nearLeft && nearTop)
        {
            return SelectionHandle.TopLeft;
        }

        if (nearRight && nearTop)
        {
            return SelectionHandle.TopRight;
        }

        if (nearLeft && nearBottom)
        {
            return SelectionHandle.BottomLeft;
        }

        if (nearRight && nearBottom)
        {
            return SelectionHandle.BottomRight;
        }

        if (nearLeft && insideY)
        {
            return SelectionHandle.Left;
        }

        if (nearRight && insideY)
        {
            return SelectionHandle.Right;
        }

        if (nearTop && insideX)
        {
            return SelectionHandle.Top;
        }

        if (nearBottom && insideX)
        {
            return SelectionHandle.Bottom;
        }

        return rect.Contains(point) ? SelectionHandle.Move : SelectionHandle.None;
    }

    private Rect ResizeRect(Rect rect, SelectionHandle handle, Point point)
    {
        var left = rect.Left;
        var top = rect.Top;
        var right = rect.Right;
        var bottom = rect.Bottom;

        if (handle is SelectionHandle.Left or SelectionHandle.TopLeft or SelectionHandle.BottomLeft)
        {
            left = point.X;
        }

        if (handle is SelectionHandle.Right or SelectionHandle.TopRight or SelectionHandle.BottomRight)
        {
            right = point.X;
        }

        if (handle is SelectionHandle.Top or SelectionHandle.TopLeft or SelectionHandle.TopRight)
        {
            top = point.Y;
        }

        if (handle is SelectionHandle.Bottom or SelectionHandle.BottomLeft or SelectionHandle.BottomRight)
        {
            bottom = point.Y;
        }

        left = Math.Clamp(left, 0, ViewWidth);
        right = Math.Clamp(right, 0, ViewWidth);
        top = Math.Clamp(top, 0, ViewHeight);
        bottom = Math.Clamp(bottom, 0, ViewHeight);

        return NormalizeRect(new Point(left, top), new Point(right, bottom));
    }

    private Rect MoveRect(Rect rect, Vector delta)
    {
        var x = Math.Clamp(rect.X + delta.X, 0, Math.Max(0, ViewWidth - rect.Width));
        var y = Math.Clamp(rect.Y + delta.Y, 0, Math.Max(0, ViewHeight - rect.Height));
        return new Rect(x, y, rect.Width, rect.Height);
    }

    private Rect GetFreeformAwareSelection()
    {
        if (_mode == SelectionMode.Freeform && _freeformPoints.Count >= 3)
        {
            return BoundsOf(_freeformPoints);
        }

        return _selectionRect;
    }

    private void Finish(CaptureAction action)
    {
        if (_finished)
        {
            return;
        }

        if (_mode == SelectionMode.Window)
        {
            if (_windowUnderCursor is not { CanBeCaptured: true })
            {
                EnsureWindowUnderCursor(force: true);
            }

            if (!SelectWindowForArea(_windowUnderCursor))
            {
                ShowHint("Под курсором нет окна для захвата");
                return;
            }
        }

        CommitText();

        if (!TryBuildResult(action, out var result))
        {
            ShowHint(_mode switch
            {
                SelectionMode.Freeform => "Нарисуйте замкнутую область",
                _ => "Выделение слишком мало",
            });
            return;
        }

        _finished = true;
        ReleaseMouseCapture();
        Completed?.Invoke(this, result);
    }

    private bool TryBuildResult(CaptureAction action, out RegionSelectionResult result)
    {
        result = null!;

        IReadOnlyList<PixelPoint>? polygon = null;
        PixelRect region;

        if (_mode == SelectionMode.Freeform)
        {
            if (!_freeformClosed || _freeformPoints.Count < 3)
            {
                return false;
            }

            var bounds = BoundsOf(_freeformPoints);
            region = ToPhysicalRect(bounds);

            if (region.Width < MinPhysicalSize || region.Height < MinPhysicalSize)
            {
                return false;
            }

            polygon = BuildLocalPolygon(_freeformPoints, region);
        }
        else if (_mode == SelectionMode.FullScreen)
        {
            region = ToPhysicalRect(new Rect(0, 0, ViewWidth, ViewHeight));
        }
        else
        {
            region = ToPhysicalRect(_selectionRect);
        }

        if (region.IsEmpty || region.Width < MinPhysicalSize || region.Height < MinPhysicalSize)
        {
            return false;
        }

        var markup = _markupEnabled && _mode != SelectionMode.Window
            ? MarkupLayer.RenderMarkup(Monitor, region)
            : null;

        var blurRegions = _markupEnabled && _mode != SelectionMode.Window
            ? BuildBlurRegions(region)
            : null;

        result = new RegionSelectionResult(
            Monitor,
            region,
            action,
            polygon,
            markup,
            blurRegions);
        return true;
    }

    /// <summary>
    /// Переводит области размытия из DIP в пиксели, локальные для снимка.
    /// </summary>
    private IReadOnlyList<PixelRect>? BuildBlurRegions(PixelRect region)
    {
        var areas = MarkupLayer.GetBlurRegions();
        if (areas.Count == 0)
        {
            return null;
        }

        var local = new PixelRect(0, 0, region.Width, region.Height);
        var regions = new List<PixelRect>(areas.Count);

        foreach (var area in areas)
        {
            var physical = ToPhysicalRect(area);
            if (physical.IsEmpty)
            {
                continue;
            }

            var clipped = physical.Offset(-region.X, -region.Y).Intersect(local);
            if (clipped.Width >= 2 && clipped.Height >= 2)
            {
                regions.Add(clipped);
            }
        }

        return regions.Count > 0 ? regions : null;
    }

    private IReadOnlyList<PixelPoint> BuildLocalPolygon(IReadOnlyList<Point> points, PixelRect region)
    {
        var polygon = new List<PixelPoint>(points.Count);

        foreach (var point in points)
        {
            var physicalX = Monitor.Bounds.X + (int)Math.Round(point.X * PixelScaleX);
            var physicalY = Monitor.Bounds.Y + (int)Math.Round(point.Y * PixelScaleY);
            polygon.Add(new PixelPoint(physicalX - region.X, physicalY - region.Y));
        }

        return polygon;
    }

    private void Cancel()
    {
        if (_finished)
        {
            return;
        }

        CancelText();
        _finished = true;
        _hintTimer.Stop();
        ReleaseMouseCapture();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseActivated()
    {
        if (_finished)
        {
            return;
        }

        BecameActive?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateMarkupHistory()
    {
        Toolbar.SetHistory(MarkupLayer.CanUndo, MarkupLayer.CanRedo, MarkupLayer.HasAnnotations);
    }

    private (int X, int Y) ToPhysicalPoint(Point dipPosition)
    {
        return (
            Monitor.Bounds.X + (int)Math.Round(dipPosition.X * PixelScaleX),
            Monitor.Bounds.Y + (int)Math.Round(dipPosition.Y * PixelScaleY));
    }

    private PixelRect ToPhysicalRect(Rect dipRect)
    {
        if (dipRect.IsEmpty || dipRect.Width <= 0 || dipRect.Height <= 0)
        {
            return PixelRect.Empty;
        }

        var left = Monitor.Bounds.X + (int)Math.Round(dipRect.Left * PixelScaleX);
        var top = Monitor.Bounds.Y + (int)Math.Round(dipRect.Top * PixelScaleY);
        var right = Monitor.Bounds.X + (int)Math.Round(dipRect.Right * PixelScaleX);
        var bottom = Monitor.Bounds.Y + (int)Math.Round(dipRect.Bottom * PixelScaleY);

        return PixelRect.FromEdges(left, top, right, bottom).Intersect(Monitor.Bounds);
    }

    private Rect ToLocalRect(PixelRect physical)
    {
        if (physical.IsEmpty)
        {
            return Rect.Empty;
        }

        var rect = new Rect(
            (physical.X - Monitor.Bounds.X) / PixelScaleX,
            (physical.Y - Monitor.Bounds.Y) / PixelScaleY,
            physical.Width / PixelScaleX,
            physical.Height / PixelScaleY);

        return Rect.Intersect(rect, new Rect(0, 0, ViewWidth, ViewHeight));
    }

    private Rect ClampToView(Rect rect) =>
        Rect.Intersect(rect, new Rect(0, 0, ViewWidth, ViewHeight));

    private Point ClampPoint(Point point) =>
        new(Math.Clamp(point.X, 0, ViewWidth), Math.Clamp(point.Y, 0, ViewHeight));

    private static Rect NormalizeRect(Point first, Point second)
    {
        var x = Math.Min(first.X, second.X);
        var y = Math.Min(first.Y, second.Y);
        return new Rect(x, y, Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));
    }

    private static Rect BoundsOf(IReadOnlyList<Point> points)
    {
        if (points.Count == 0)
        {
            return Rect.Empty;
        }

        var left = points[0].X;
        var top = points[0].Y;
        var right = left;
        var bottom = top;

        foreach (var point in points)
        {
            left = Math.Min(left, point.X);
            top = Math.Min(top, point.Y);
            right = Math.Max(right, point.X);
            bottom = Math.Max(bottom, point.Y);
        }

        return new Rect(left, top, right - left, bottom - top);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out Point32 point);

    private static Point32 GetCursorPosition() => GetCursorPos(out var point) ? point : default;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        int flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
