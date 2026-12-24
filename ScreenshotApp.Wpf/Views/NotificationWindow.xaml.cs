using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ScreenshotApp.Wpf.Views;

/// <summary>
/// Всплывающее уведомление сверху по центру экрана с автоматическим скрытием.
/// </summary>
public partial class NotificationWindow : Window
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExNoActivate = 0x08000000L;
    private const double TopInset = 8;
    private static readonly TimeSpan DisplayDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FadeInDuration = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan FadeOutDuration = TimeSpan.FromMilliseconds(180);

    private readonly DispatcherTimer _hideTimer;
    private bool _hiding;

    public NotificationWindow()
    {
        InitializeComponent();

        _hideTimer = new DispatcherTimer { Interval = DisplayDuration };
        _hideTimer.Tick += OnHideTimerTick;

        Closed += (_, _) => _hideTimer.Stop();
        MouseLeftButtonDown += OnMouseLeftButtonDown;
    }

    public void Present(string message)
    {
        MessageText.Text = message;
        _hiding = false;

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();
        PlaceTopCenter();
        _hideTimer.Stop();
        _hideTimer.Start();
        BeginShowAnimation();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(exStyle | WsExToolWindow | WsExNoActivate));
    }

    private void PlaceTopCenter()
    {
        var area = SystemParameters.WorkArea;
        var width = ActualWidth > 0 ? ActualWidth : DesiredSize.Width;
        Left = area.Left + Math.Max(0, (area.Width - width) / 2);
        Top = area.Top + TopInset;
    }

    private void BeginShowAnimation()
    {
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, FadeInDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        });

        SlideTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(-24, 0, FadeInDuration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private void OnHideTimerTick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();
        BeginHideAnimation();
    }

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _hideTimer.Stop();
        BeginHideAnimation();
    }

    private void BeginHideAnimation()
    {
        if (_hiding)
        {
            return;
        }

        _hiding = true;

        var fadeOut = new DoubleAnimation(Card.Opacity, 0, FadeOutDuration)
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
        };
        fadeOut.Completed += (_, _) =>
        {
            if (IsLoaded)
            {
                Close();
            }
        };

        Card.BeginAnimation(OpacityProperty, fadeOut);
        SlideTransform.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0, -16, FadeOutDuration)
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
            });
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr value);
}
