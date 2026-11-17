using System.Runtime.InteropServices;

namespace ScreenshotApp.Core.Interop;

/// <summary>
/// Получение Direct3D-интерфейсов из WinRT-поверхностей и создание WinRT-устройства.
/// </summary>
internal static class DxgiInterop
{
    private static readonly Guid DxgiInterfaceAccessIid = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    public static IntPtr GetDxgiInterface(IntPtr inspectableSurface, Guid interfaceId)
    {
        var accessIid = DxgiInterfaceAccessIid;
        var hr = Marshal.QueryInterface(inspectableSurface, ref accessIid, out var access);
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        try
        {
            var vtable = Marshal.ReadIntPtr(access);
            var getInterface = Marshal.GetDelegateForFunctionPointer<GetInterfaceDelegate>(
                Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size));

            hr = getInterface(access, ref interfaceId, out var result);
            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }

            return result;
        }
        finally
        {
            Marshal.Release(access);
        }
    }

    public static IntPtr CreateWinRtDeviceFromDxgiDevice(IntPtr dxgiDevice)
    {
        var hr = CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, out var inspectable);
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        return inspectable;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetInterfaceDelegate(IntPtr thisPtr, ref Guid iid, out IntPtr result);

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
}
