namespace ScreenshotApp.Wpf.Overlays;

/// <summary>
/// Действие, выбранное пользователем в нижней панели оверлея.
/// </summary>
public enum CaptureAction
{
    /// <summary>Обычный захват: редактор, автосохранение и автокопирование по настройкам.</summary>
    Capture,

    /// <summary>Сохранить в выбранный пользователем файл без редактора.</summary>
    SaveAs,

    /// <summary>Только скопировать в буфер обмена.</summary>
    CopyOnly,
}
