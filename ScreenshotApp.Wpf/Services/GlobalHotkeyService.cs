using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using ScreenshotApp.Core.Input;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Глобальные горячие клавиши через Win32 <c>RegisterHotKey</c> на скрытом окне сообщений.
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly HwndSource _source;
    private readonly Dictionary<int, HotkeyDefinition> _registered = new();
    private bool _disposed;

    public GlobalHotkeyService()
    {
        var parameters = new HwndSourceParameters("ScreenshotApp.HotkeySink")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0,
            Width = 0,
            Height = 0,
            ParentWindow = HwndMessage,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    public event EventHandler<int>? HotkeyPressed;

    public bool TryRegister(int id, HotkeyDefinition hotkey, out string? error)
    {
        var hadPrevious = _registered.TryGetValue(id, out var previous);
        Unregister(id);

        var modifiers = (uint)hotkey.Modifiers | ModNoRepeat;
        if (RegisterHotKey(_source.Handle, id, modifiers, hotkey.VirtualKey))
        {
            _registered[id] = hotkey;
            error = null;
            return true;
        }

        var lastError = Marshal.GetLastWin32Error();
        error = new Win32Exception(lastError).Message;
        AppLogger.Warn($"Не удалось зарегистрировать горячую клавишу {hotkey}: {error}");

        // Не оставляем действие без клавиши: восстанавливаем предыдущую комбинацию.
        if (hadPrevious)
        {
            var previousModifiers = (uint)previous.Modifiers | ModNoRepeat;
            if (RegisterHotKey(_source.Handle, id, previousModifiers, previous.VirtualKey))
            {
                _registered[id] = previous;
                AppLogger.Warn($"Восстановлена прежняя горячая клавиша {previous}.");
            }
            else
            {
                AppLogger.Error($"Не удалось восстановить прежнюю горячую клавишу {previous}.");
            }
        }

        return false;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id))
        {
            UnregisterHotKey(_source.Handle, id);
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey)
        {
            var id = wParam.ToInt32();
            if (_registered.ContainsKey(id))
            {
                handled = true;
                HotkeyPressed?.Invoke(this, id);
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        foreach (var id in _registered.Keys.ToList())
        {
            UnregisterHotKey(_source.Handle, id);
        }

        _registered.Clear();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
