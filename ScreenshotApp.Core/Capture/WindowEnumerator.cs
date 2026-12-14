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

    public static IReadOnlyList<WindowInfo> Snapshot()
    {
        var windows = new List<WindowInfo>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out var process);
            if (process != Environment.ProcessId && IsWindowVisible(handle) && !IsIconic(handle)
                && (DwmGetCloaked(handle, 14, out var cloaked, sizeof(int)) != 0 || cloaked == 0)
                && GetWindowInfo(handle) is { CanBeCaptured: true } window)
            {
                windows.Add(window);
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }

    public static WindowInfo? GetWindowAt(IEnumerable<WindowInfo> windows, int x, int y) =>
        windows.FirstOrDefault(w => w.CanBeCaptured && w.Bounds.Contains(x, y));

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

    private delegate bool EnumWindowsCallback(IntPtr handle, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr handle);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr handle);

    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
    private static extern int DwmGetCloaked(IntPtr handle, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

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
