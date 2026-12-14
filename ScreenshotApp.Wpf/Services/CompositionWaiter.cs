using System.Runtime.InteropServices;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Ожидание обновления рабочего стола после закрытия меню трея.
/// <c>DwmFlush</c> дожидается кадра композитора без фиксированной задержки.
/// </summary>
internal static class CompositionWaiter
{
    public static Task WaitForDesktopUpdateAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                var result = DwmFlush();
                if (result < 0)
                {
                    Thread.Sleep(60);
                }
            }
            catch (DllNotFoundException)
            {
                Thread.Sleep(60);
            }
            catch (EntryPointNotFoundException)
            {
                Thread.Sleep(60);
            }
        });
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmFlush();
}
