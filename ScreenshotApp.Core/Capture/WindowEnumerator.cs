using System.Runtime.InteropServices;
using System.Text;

namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Информация об окне Windows в физических пикселях.
/// </summary>
public sealed record WindowInfo(
    IntPtr Handle,
    string Title,
    string ClassName,
    PixelRect Bounds,
    uint ProcessId,
    bool IsVisible,
    bool IsMinimized)
{
    public bool IsShellWindow =>
        ClassName is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    public bool CanBeCaptured => Handle != IntPtr.Zero && IsVisible && !IsMinimized && !Bounds.IsEmpty;

    public override string ToString() => $"{Title} [{ClassName}] {Bounds}";
}

/// <summary>
/// Работа с окнами верхнего уровня: активное окно, окно под курсором, границы окна.
/// </summary>
public static class WindowEnumerator
{
    private const uint GaRoot = 2;
    private const uint GwHwndNext = 2;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int GwlStyle = -16;
    private const long WsVisible = 0x10000000L;
    private const long WsMinimize = 0x20000000L;

    public static WindowInfo? GetForegroundWindowInfo() => GetWindowInfo(GetForegroundWindow());

    public static WindowInfo? GetWindowInfo(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd))
        {
            return null;
        }

        var root = GetAncestor(hwnd, GaRoot);
        if (root != IntPtr.Zero)
        {
            hwnd = root;
        }

        var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
        var bounds = GetWindowBounds(hwnd);
        var title = GetWindowTitle(hwnd);
        var className = GetWindowClassName(hwnd);
        GetWindowThreadProcessId(hwnd, out var processId);

        return new WindowInfo(
            hwnd,
            title,
            className,
            bounds,
            processId,
            (style & WsVisible) != 0,
            (style & WsMinimize) != 0);
    }

    /// <summary>
    /// Возвращает первое стороннее окно под указанной точкой, пропуская окна текущего процесса
    /// (например, собственный оверлей).
    /// </summary>
    public static WindowInfo? GetWindowAt(int x, int y, uint? excludeProcessId = null)
    {
        var point = new Point32(x, y);
        var hwnd = GetAncestor(WindowFromPoint(point), GaRoot);
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        var excluded = excludeProcessId ?? (uint)Environment.ProcessId;
        var guard = 0;

        while (hwnd != IntPtr.Zero && guard++ < 64)
        {
            var info = GetWindowInfo(hwnd);
            if (info is null)
            {
                break;
            }

            if (info.ProcessId != excluded && info.IsVisible && !info.IsMinimized)
            {
                return info;
            }

            hwnd = GetWindow(hwnd, GwHwndNext);
        }

        return null;
    }

    public static PixelRect GetWindowBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var rect, Marshal.SizeOf<Rect>()) == 0)
        {
            var fromDwm = ToPixelRect(rect);
            if (!fromDwm.IsEmpty)
            {
                return fromDwm;
            }
        }

        return GetWindowRect(hwnd, out var fallback) ? ToPixelRect(fallback) : PixelRect.Empty;
    }

    public static int GetWindowDpi(IntPtr hwnd)
    {
        try
        {
            var dpi = GetDpiForWindow(hwnd);
            if (dpi > 0)
            {
                return dpi;
            }
        }
        catch
        {
            // user32 может не содержать GetDpiForWindow на старых сборках.
        }

        return 96;
    }

    private static string GetWindowTitle(IntPtr hwnd)
    {
        var length = GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(length + 1);
        GetWindowText(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var builder = new StringBuilder(256);
        GetClassName(hwnd, builder, builder.Capacity);
        return builder.ToString();
    }

    private static PixelRect ToPixelRect(Rect rect) =>
        new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public Point32(int x, int y)
        {
            X = x;
            Y = y;
        }

        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(Point32 point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect rect, int size);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern int GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
}
