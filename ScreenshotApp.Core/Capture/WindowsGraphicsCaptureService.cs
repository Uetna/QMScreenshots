using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenshotApp.Core.Interop;
using ScreenshotApp.Core.Logging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace ScreenshotApp.Core.Capture;

/// <summary>
/// Захват через Windows.Graphics.Capture: монитор или окно целиком,
/// затем обрезка до требуемой области выполняется в <see cref="Imaging.BitmapCropper"/>.
/// </summary>
public sealed class WindowsGraphicsCaptureService : IScreenCaptureService, IDisposable
{
    private static readonly Guid Texture2DIid = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(4);

    private readonly object _deviceLock = new();
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDirect3DDevice? _winrtDevice;
    private bool _disposed;

    public bool IncludeCursor { get; init; } = true;

    public bool IsSupported
    {
        get
        {
            try
            {
                return GraphicsCaptureSession.IsSupported();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Проверка поддержки Windows.Graphics.Capture завершилась ошибкой.", ex);
                return false;
            }
        }
    }

    public async Task<CapturedImage> CaptureMonitorAsync(MonitorInfo monitor, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        EnsureSupported();

        if (monitor.Handle == IntPtr.Zero)
        {
            throw new CaptureException(
                CaptureFailureReason.WindowUnavailable,
                "Не удалось определить монитор для захвата.");
        }

        try
        {
            var item = CaptureItemFactory.CreateForMonitor(monitor.Handle);
            return await CaptureItemAsync(item, monitor.DpiX, monitor.DpiY, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CaptureException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw TranslateCaptureError(ex, "Не удалось захватить экран монитора.");
        }
    }

    public async Task<CapturedImage> CaptureWindowAsync(IntPtr windowHandle, CancellationToken cancellationToken = default)
    {
        EnsureSupported();

        if (windowHandle == IntPtr.Zero)
        {
            throw new CaptureException(CaptureFailureReason.WindowUnavailable, "Активное окно не найдено.");
        }

        var info = WindowEnumerator.GetWindowInfo(windowHandle);
        if (info is null)
        {
            throw new CaptureException(CaptureFailureReason.WindowUnavailable, "Окно для захвата больше не существует.");
        }

        if (info.IsMinimized)
        {
            throw new CaptureException(
                CaptureFailureReason.WindowUnavailable,
                "Свёрнутое окно нельзя захватить. Восстановите окно и повторите попытку.");
        }

        try
        {
            var item = CaptureItemFactory.CreateForWindow(info.Handle);
            var dpi = WindowEnumerator.GetWindowDpi(info.Handle);
            return await CaptureItemAsync(item, dpi, dpi, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CaptureException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw TranslateCaptureError(ex, "Не удалось захватить активное окно.");
        }
    }

    private async Task<CapturedImage> CaptureItemAsync(
        GraphicsCaptureItem item,
        int dpiX,
        int dpiY,
        CancellationToken cancellationToken)
    {
        EnsureDevice();

        var device = _device!;
        var context = _context!;
        var winrtDevice = _winrtDevice!;

        var size = item.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            throw new CaptureException(
                CaptureFailureReason.WindowUnavailable,
                "Захватываемая поверхность имеет нулевой размер. Возможно, окно свёрнуто или скрыто.");
        }

        using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            winrtDevice,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            2,
            size);

        using var session = framePool.CreateCaptureSession(item);
        var completion = new TaskCompletionSource<Direct3D11CaptureFrame>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            var frame = sender.TryGetNextFrame();
            if (frame is not null && !completion.TrySetResult(frame))
            {
                frame.Dispose();
            }
        }

        framePool.FrameArrived += OnFrameArrived;

        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(FrameTimeout);
        using var registration = timeoutSource.Token.Register(() => completion.TrySetCanceled(timeoutSource.Token));

        var stopwatch = Stopwatch.StartNew();
        Direct3D11CaptureFrame? capturedFrame = null;

        try
        {
            DisableCaptureBorder(session);
            session.IsCursorCaptureEnabled = IncludeCursor;
            session.StartCapture();
            capturedFrame = await completion.Task.ConfigureAwait(false);

            var contentSize = capturedFrame.ContentSize;
            if (contentSize.Width <= 0 || contentSize.Height <= 0)
            {
                throw new CaptureException(CaptureFailureReason.Timeout, "Кадр экрана не содержит изображения.");
            }

            var image = CopyFrame(capturedFrame, device, context, dpiX, dpiY);
            AppLogger.Info($"Кадр захвачен: {image.Width}×{image.Height} px, DPI {dpiX}, {stopwatch.ElapsedMilliseconds} мс.");
            return image;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new CaptureException(
                CaptureFailureReason.Timeout,
                "Система не предоставила кадр экрана за отведённое время. Попробуйте ещё раз.",
                ex);
        }
        finally
        {
            framePool.FrameArrived -= OnFrameArrived;
            capturedFrame?.Dispose();
        }
    }

    /// <summary>
    /// Windows 11 рисует жёлтую рамку вокруг захватываемого монитора или окна.
    /// На 22H2+ её можно отключить до старта сессии; на Windows 10 API отсутствует.
    /// </summary>
    private static void DisableCaptureBorder(GraphicsCaptureSession session)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            return;
        }

        try
        {
            session.IsBorderRequired = false;
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось отключить жёлтую рамку захвата Windows.", ex);
        }
    }

    private static CapturedImage CopyFrame(
        Direct3D11CaptureFrame frame,
        ID3D11Device device,
        ID3D11DeviceContext context,
        int dpiX,
        int dpiY)
    {
        var contentSize = frame.ContentSize;
        var surfacePtr = ((IWinRTObject)frame.Surface).NativeObject.ThisPtr;
        var texturePtr = DxgiInterop.GetDxgiInterface(surfacePtr, Texture2DIid);

        using var texture = new ID3D11Texture2D(texturePtr);
        var description = texture.Description;

        var width = Math.Min(contentSize.Width, (int)description.Width);
        var height = Math.Min(contentSize.Height, (int)description.Height);

        if (width <= 0 || height <= 0)
        {
            throw new CaptureException(CaptureFailureReason.Timeout, "Получен пустой кадр экрана.");
        }

        using var staging = device.CreateTexture2D(new Texture2DDescription
        {
            Width = description.Width,
            Height = description.Height,
            MipLevels = 1,
            ArraySize = 1,
            Format = Format.B8G8R8A8_UNorm,
            SampleDescription = new SampleDescription(1, 0),
            Usage = ResourceUsage.Staging,
            BindFlags = BindFlags.None,
            CPUAccessFlags = CpuAccessFlags.Read,
            MiscFlags = ResourceOptionFlags.None,
        });

        context.CopyResource(staging, texture);

        var mapped = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            var rowBytes = (int)description.Width * 4;
            var sourceRowPitch = (int)mapped.RowPitch;
            var pixels = new byte[checked(width * height * 4)];

            for (var row = 0; row < height; row++)
            {
                Marshal.Copy(IntPtr.Add(mapped.DataPointer, row * sourceRowPitch), pixels, row * width * 4, width * 4);
            }

            return new CapturedImage(width, height, dpiX, dpiY, pixels);
        }
        finally
        {
            context.Unmap(staging, 0);
        }
    }

    private void EnsureSupported()
    {
        if (!IsSupported)
        {
            throw new CaptureException(
                CaptureFailureReason.NotSupported,
                "Windows.Graphics.Capture недоступен в этой версии Windows или среде. Требуется Windows 10 1803+ и запуск в интерактивном сеансе.");
        }
    }

    // Подготавливаем только D3D, без фоновой записи экрана.
    public void WarmUp()
    {
        try
        {
            EnsureDevice();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Предварительная инициализация D3D не удалась. Повторим при захвате.", ex);
        }
    }

    private void EnsureDevice()
    {
        lock (_deviceLock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_device is not null && _context is not null && _winrtDevice is not null)
            {
                return;
            }

            var featureLevels = new[]
            {
                FeatureLevel.Level_11_1,
                FeatureLevel.Level_11_0,
                FeatureLevel.Level_10_1,
                FeatureLevel.Level_10_0,
            };

            ID3D11Device device;
            ID3D11DeviceContext context;
            var result = D3D11.D3D11CreateDevice(
                null,
                DriverType.Hardware,
                DeviceCreationFlags.BgraSupport,
                featureLevels,
                out device,
                out context);

            if (result.Failure)
            {
                AppLogger.Warn($"Аппаратное D3D11-устройство недоступно (HRESULT 0x{result.Code:X8}), используется WARP.");
                result = D3D11.D3D11CreateDevice(
                    null,
                    DriverType.Warp,
                    DeviceCreationFlags.BgraSupport,
                    featureLevels,
                    out device,
                    out context);
            }

            if (result.Failure || device is null || context is null)
            {
                throw new CaptureException(
                    CaptureFailureReason.Unknown,
                    "Не удалось создать устройство Direct3D 11 для захвата экрана.",
                    result.Failure ? Marshal.GetExceptionForHR(result.Code) : null);
            }

            var dxgiDevice = device.QueryInterface<IDXGIDevice>();
            try
            {
                var inspectable = DxgiInterop.CreateWinRtDeviceFromDxgiDevice(dxgiDevice.NativePointer);
                try
                {
                    _winrtDevice = MarshalInspectable<IDirect3DDevice>.FromAbi(inspectable);
                    _device = device;
                    _context = context;
                }
                finally
                {
                    Marshal.Release(inspectable);
                }
            }
            catch
            {
                context.Dispose();
                device.Dispose();
                throw;
            }
            finally
            {
                dxgiDevice.Dispose();
            }
        }
    }

    private static CaptureException TranslateCaptureError(Exception exception, string fallbackMessage)
    {
        if (exception is COMException comException)
        {
            const int accessDenied = unchecked((int)0x80070005);
            const int noInterface = unchecked((int)0x80004002);
            const int invalidArg = unchecked((int)0x80070057);

            if (comException.HResult == accessDenied)
            {
                return new CaptureException(
                    CaptureFailureReason.AccessDenied,
                    "Окно защищено от захвата (DRM или повышенные привилегии). Снимок невозможен.",
                    exception);
            }

            if (comException.HResult == noInterface)
            {
                return new CaptureException(
                    CaptureFailureReason.ProtectedContent,
                    "Окно не поддерживает захват. Возможно, оно защищено DRM или уже закрыто.",
                    exception);
            }

            if (comException.HResult == invalidArg)
            {
                return new CaptureException(
                    CaptureFailureReason.WindowUnavailable,
                    "Окно недоступно для захвата. Возможно, оно свёрнуто или перемещено на другой монитор.",
                    exception);
            }
        }

        AppLogger.Error(fallbackMessage, exception);
        return new CaptureException(CaptureFailureReason.Unknown, fallbackMessage, exception);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        lock (_deviceLock)
        {
            _winrtDevice = null;
            _context?.Dispose();
            _context = null;
            _device?.Dispose();
            _device = null;
        }
    }
}
