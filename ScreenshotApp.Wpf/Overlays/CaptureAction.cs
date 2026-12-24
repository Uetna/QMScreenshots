namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Действие, выбранное пользователем в нижней панели оверлея.
/// </summary>
public enum CaptureAction
{
    /// <summary>Сохранить снимок в буфер обмена (действие по умолчанию).</summary>
    SaveToClipboard,

    /// <summary>Сохранить в выбранный пользователем файл; путь копируется в буфер обмена.</summary>
    SaveAs,
}
