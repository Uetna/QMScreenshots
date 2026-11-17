namespace ScreenshotApp.Core.Capture;

public enum CaptureFailureReason
{
    NotSupported,
    Timeout,
    ProtectedContent,
    WindowUnavailable,
    AccessDenied,
    Unknown,
}

/// <summary>
/// Понятная пользователю ошибка захвата экрана.
/// </summary>
public sealed class CaptureException : Exception
{
    public CaptureException(CaptureFailureReason reason, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Reason = reason;
    }

    public CaptureFailureReason Reason { get; }
}
