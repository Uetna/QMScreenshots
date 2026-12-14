using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenshotApp.Core.Capture;
using ScreenshotApp.Core.Settings;
using ScreenshotApp.Wpf.Overlays;

namespace ScreenshotApp.Wpf;

// Интерактивная проверка реального WGC. На диск пишется только текстовый результат.
internal static class MenuCaptureTest
{
    internal static int Run(string directory)
    {
        Directory.CreateDirectory(directory);
        var loop = new DispatcherFrame();
        var task = VerifyAsync(directory);
        _ = task.ContinueWith(_ => loop.Continue = false, TaskScheduler.FromCurrentSynchronizationContext());
        Dispatcher.PushFrame(loop);
        File.WriteAllText(Path.Combine(directory, "menu.txt"), task.GetAwaiter().GetResult());
        return 0;
    }

    private static async Task<string> VerifyAsync(string directory)
    {
        var host = new Window
        {
            Width = 400, Height = 260, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Title = "QM Screenshots — проверка захвата меню", Background = Brushes.White,
        };
        var marker = new Border { Width = 130, Height = 60, Background = Brushes.Magenta };
        var menu = new ContextMenu { PlacementTarget = host, Placement = PlacementMode.Center };
        menu.Items.Add(new MenuItem { Header = marker });
        using var source = new WindowsGraphicsCaptureService { IncludeCursor = false };
        var selector = new RegionSelectionService(new SettingsService(Path.Combine(directory, "settings.json")),
            new CaptureSessionManager(source));
        try
        {
            var warmup = Task.Run(source.WarmUp);
            selector.PrepareFirstOverlay();
            await warmup;
            host.Show();
            menu.IsOpen = true;
            await Task.Delay(500);
            if (!menu.IsOpen || !marker.IsVisible)
            {
                throw new InvalidOperationException("Не удалось показать тестовое меню.");
            }

            var point = marker.PointToScreen(new Point(65, 30));
            var bounds = new PixelRect((int)point.X - 15, (int)point.Y - 15, 30, 30);
            var target = new WindowInfo(new IntPtr(1), "menu", "test", bounds, 0, true, false);
            var timer = Stopwatch.StartNew();
            var selection = selector.SelectWindowRegionAsync(target);
            RegionSelectionOverlay? overlay = null;
            while (!selection.IsCompleted && timer.Elapsed < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(20);
                overlay = Application.Current.Windows.OfType<RegionSelectionOverlay>()
                    .FirstOrDefault(w => w.IsLoaded && w.Monitor.Bounds.Contains(bounds.X, bounds.Y));
                if (overlay is not null)
                {
                    break;
                }
            }

            var elapsed = timer.ElapsedMilliseconds;
            if (overlay is null)
            {
                selector.Cancel();
                await selection;
                throw new InvalidOperationException("Оверлей не появился.");
            }

            menu.IsOpen = false;
            await Task.Delay(200);
            var preview = (BitmapSource)overlay.DesktopFrame.Source;
            var pixel = new byte[4];
            preview.CopyPixels(new Int32Rect(bounds.X - overlay.Monitor.Bounds.X,
                bounds.Y - overlay.Monitor.Bounds.Y, 1, 1), pixel, 4, 0);
            overlay.ConfirmForTest();
            var result = await selection.WaitAsync(TimeSpan.FromSeconds(2));
            var crop = result?.Frame?.Crop(result.Region);
            static bool IsMarker(byte[] bgra) => bgra[0] > 180 && bgra[1] < 90 && bgra[2] > 180;
            if (crop is null || !IsMarker(pixel) || !IsMarker(crop.Pixels))
            {
                throw new InvalidOperationException("Маркер меню отсутствует в предпросмотре или результате.");
            }

            return $"OK — меню сохранилось после закрытия, оверлей загружен за {elapsed} мс.";
        }
        finally
        {
            selector.Cancel();
            menu.IsOpen = false;
            host.Close();
        }
    }
}
