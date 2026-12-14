using System.IO;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Imaging;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Settings;

namespace ScreenshotApp.Wpf;

/// <summary>
/// Скрытые команды для диагностики и проверки захвата.
/// </summary>
internal static class CliRunner
{
    public static bool TryRun(string[] args, out int exitCode)
    {
        exitCode = 0;

        if (args.Length == 0 || !args[0].StartsWith("--", StringComparison.Ordinal))
        {
            return false;
        }

        var command = args[0].ToLowerInvariant();

        try
        {
            exitCode = command switch
            {
                "--capture-monitor" => CaptureMonitor(args),
                "--capture-window" => CaptureForegroundWindow(args),
                "--monitor-info" => DumpMonitorInfo(args),
                "--capture-region" => CaptureRegion(args),
                "--self-test" => RunSelfTest(args),
                "--test-menu" => MenuCaptureTest.Run(args[1]),
                _ => Fail($"Неизвестная команда: {args[0]}"),
            };
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Ошибка выполнения команды {command}.", ex);
            var resultPath = args.Length > 1 ? args[1] + ".result.txt" : null;
            if (!string.IsNullOrEmpty(resultPath))
            {
                TryWrite(resultPath, "ERROR " + ex);
            }

            exitCode = 1;
        }

        return true;
    }

    private static int RunSelfTest(string[] args)
    {
        var directory = args.Length > 1
            ? Path.GetFullPath(args[1])
            : Path.Combine(Path.GetTempPath(), "ScreenshotApp.SelfTest");

        return UiSelfTest.Run(directory, !args.Contains("--skip-clipboard"));
    }

    private static int CaptureMonitor(string[] args)
    {
        if (args.Length < 2)
        {
            return Fail("Использование: --capture-monitor <файл.png> [индекс монитора]");
        }

        var path = Path.GetFullPath(args[1]);
        var index = args.Length > 2 && int.TryParse(args[2], out var parsed) ? parsed : 0;

        var monitors = MonitorEnumerator.Enumerate();
        var monitor = monitors[Math.Clamp(index, 0, monitors.Count - 1)];

        using var service = new WindowsGraphicsCaptureService();
        var image = service.CaptureMonitorAsync(monitor).GetAwaiter().GetResult();

        new ScreenshotExporter().Save(image, path, ScreenshotFormat.Png, 100);
        TryWrite(path + ".result.txt", $"OK {image.Width}x{image.Height} dpi={image.DpiX}x{image.DpiY} scale={monitor.ScaleX:0.##} monitor={monitor.Bounds} device={monitor.DeviceName}");
        return 0;
    }

    private static int CaptureForegroundWindow(string[] args)
    {
        if (args.Length < 2)
        {
            return Fail("Использование: --capture-window <файл.png>");
        }

        var path = Path.GetFullPath(args[1]);
        var window = WindowEnumerator.GetForegroundWindowInfo()
            ?? throw new InvalidOperationException("Активное окно не найдено.");

        using var service = new WindowsGraphicsCaptureService();
        var image = service.CaptureWindowAsync(window.Handle).GetAwaiter().GetResult();

        new ScreenshotExporter().Save(image, path, ScreenshotFormat.Png, 100);
        TryWrite(path + ".result.txt", $"OK {image.Width}x{image.Height} dpi={image.DpiX} window={window.Title} bounds={window.Bounds}");
        return 0;
    }

    private static int CaptureRegion(string[] args)
    {
        if (args.Length < 6)
        {
            return Fail("Использование: --capture-region <файл.png> <x> <y> <ширина> <высота> [индекс монитора]");
        }

        var path = Path.GetFullPath(args[1]);
        var rect = new PixelRect(
            int.Parse(args[2]),
            int.Parse(args[3]),
            int.Parse(args[4]),
            int.Parse(args[5]));

        var index = args.Length > 6 && int.TryParse(args[6], out var parsed) ? parsed : 0;
        var monitors = MonitorEnumerator.Enumerate();
        var monitor = monitors[Math.Clamp(index, 0, monitors.Count - 1)];

        using var service = new WindowsGraphicsCaptureService();
        var manager = new CaptureSessionManager(service);
        var image = manager.CaptureRegionAsync(monitor, rect).GetAwaiter().GetResult();

        new ScreenshotExporter().Save(image, path, ScreenshotFormat.Png, 100);
        TryWrite(path + ".result.txt", $"OK {image.Width}x{image.Height} dpi={image.DpiX} rect={rect} monitor={monitor.Bounds}");
        return 0;
    }

    private static int DumpMonitorInfo(string[] args)
    {
        var monitors = MonitorEnumerator.Enumerate();
        var lines = new List<string> { $"virtual={MonitorEnumerator.GetVirtualScreenBounds()}" };

        for (var i = 0; i < monitors.Count; i++)
        {
            lines.Add($"monitor{i}={monitors[i]}");
        }

        if (args.Length > 1)
        {
            TryWrite(Path.GetFullPath(args[1]), string.Join(Environment.NewLine, lines));
        }

        return 0;
    }

    private static int Fail(string message)
    {
        AppLogger.Warn(message);
        return 2;
    }

    private static void TryWrite(string path, string text)
    {
        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, text);
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Не удалось записать файл результата: {path}", ex);
        }
    }
}
