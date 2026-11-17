using System.Runtime.InteropServices;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Перечисление мониторов через <c>EnumDisplayMonitors</c> с учётом DPI.
/// </summary>
public static class MonitorEnumerator
{
    private const uint MonitorInfoPrimary = 0x00000001;
    private const int MdtEffectiveDpi = 0;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    public static IReadOnlyList<MonitorInfo> Enumerate()
    {
        var monitors = new List<MonitorInfo>();

        bool Callback(IntPtr hMonitor, IntPtr hdc, ref Rect rect, IntPtr data)
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>(), DeviceName = string.Empty };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                var dpi = GetEffectiveDpi(hMonitor);
                monitors.Add(new MonitorInfo(
                    hMonitor,
                    info.DeviceName,
                    ToPixelRect(info.Monitor),
                    dpi.X,
                    dpi.Y,
                    (info.Flags & MonitorInfoPrimary) != 0));
            }

            return true;
        }

        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Callback, IntPtr.Zero);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось перечислить мониторы.", ex);
        }

        if (monitors.Count == 0)
        {
            // Резервное описание единственного экрана, если Win32 вернул пустой список.
            var bounds = GetVirtualScreenBounds();
            var dpi = GetSystemDpi();
            monitors.Add(new MonitorInfo(IntPtr.Zero, @"\\.\DISPLAY1", bounds, dpi.X, dpi.Y, true));
        }

        return monitors;
    }

    public static MonitorInfo GetPrimary()
    {
        var monitors = Enumerate();
        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    public static MonitorInfo GetNearest(int x, int y)
    {
        var handle = MonitorFromPoint(new Point32(x, y), MonitorDefaultToNearest);
        return Enumerate().FirstOrDefault(m => m.Handle == handle) ?? GetPrimary();
    }

    public static (int X, int Y) GetCursorPosition()
    {
        return GetCursorPos(out var point) ? (point.X, point.Y) : (0, 0);
    }

    public static MonitorInfo GetNearestToCursor()
    {
        var (x, y) = GetCursorPosition();
        return GetNearest(x, y);
    }

    public static PixelRect GetVirtualScreenBounds()
    {
        var x = GetSystemMetrics(SmXVirtualScreen);
        var y = GetSystemMetrics(SmYVirtualScreen);
        var width = GetSystemMetrics(SmCxVirtualScreen);
        var height = GetSystemMetrics(SmCyVirtualScreen);

        if (width <= 0 || height <= 0)
        {
            return new PixelRect(0, 0, 1920, 1080);
        }

        return new PixelRect(x, y, width, height);
    }

    private static (int X, int Y) GetEffectiveDpi(IntPtr monitor)
    {
        try
        {
            if (GetDpiForMonitor(monitor, MdtEffectiveDpi, out var dpiX, out var dpiY) == 0 && dpiX > 0 && dpiY > 0)
            {
                return ((int)dpiX, (int)dpiY);
            }
        }
        catch
        {
            // shcore.dll недоступен — используем системное DPI.
        }

        return GetSystemDpi();
    }

    private static (int X, int Y) GetSystemDpi()
    {
        try
        {
            var hdc = GetDC(IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                try
                {
                    var dpi = GetDeviceCaps(hdc, 88);
                    if (dpi > 0)
                    {
                        return (dpi, dpi);
                    }
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, hdc);
                }
            }
        }
        catch
        {
            // Игнорируем и используем 96 DPI.
        }

        return (96, 96);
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

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect WorkArea;
        public uint Flags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, ref Rect rect, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clipRect, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoEx monitorInfo);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr MonitorFromPoint(Point32 point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetCursorPos(out Point32 point);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern int GetDeviceCaps(IntPtr hdc, int index);
}
