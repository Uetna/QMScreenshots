using System.Runtime.InteropServices;
using Windows.Graphics.Capture;
using WinRT;

namespace ScreenshotApp.Core.Interop;

/// <summary>
/// Создание <see cref="GraphicsCaptureItem"/> для окна или монитора без системного диалога выбора.
/// </summary>
internal static class CaptureItemFactory
{
    private static readonly Guid ItemInteropIid = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid ItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    private const int CreateForWindowIndex = 3;
    private const int CreateForMonitorIndex = 4;

    public static GraphicsCaptureItem CreateForWindow(IntPtr windowHandle) =>
        Create(CreateForWindowIndex, windowHandle);

    public static GraphicsCaptureItem CreateForMonitor(IntPtr monitorHandle) =>
        Create(CreateForMonitorIndex, monitorHandle);

    private static GraphicsCaptureItem Create(int vtableIndex, IntPtr handle)
    {
        var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        var interopIid = ItemInteropIid;
        var hr = Marshal.QueryInterface(factory.ThisPtr, ref interopIid, out var interop);
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }

        try
        {
            var vtable = Marshal.ReadIntPtr(interop);
            var create = Marshal.GetDelegateForFunctionPointer<CreateCaptureItemDelegate>(
                Marshal.ReadIntPtr(vtable, vtableIndex * IntPtr.Size));

            var itemIid = ItemIid;
            hr = create(interop, handle, ref itemIid, out var itemAbi);
            if (hr < 0)
            {
                Marshal.ThrowExceptionForHR(hr);
            }

            return MarshalInspectable<GraphicsCaptureItem>.FromAbi(itemAbi);
        }
        finally
        {
            Marshal.Release(interop);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int CreateCaptureItemDelegate(IntPtr thisPtr, IntPtr handle, ref Guid iid, out IntPtr result);
}
