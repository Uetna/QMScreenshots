using System.Text.Json.Serialization;

namespace ScreenshotApp.Core.Storage;

/// <summary>
/// Запись истории снимков. Файлы изображений остаются на устройстве пользователя.
/// </summary>
public sealed class ScreenshotHistoryEntry
{
    public string FilePath { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public long FileSizeBytes { get; set; }

    public string Format { get; set; } = "PNG";

    [JsonIgnore]
    public string FileName => Path.GetFileName(FilePath);

    [JsonIgnore]
    public string SizeText => FileSizeBytes switch
    {
        >= 1024 * 1024 => $"{FileSizeBytes / (1024.0 * 1024.0):0.0} МБ",
        >= 1024 => $"{FileSizeBytes / 1024.0:0.0} КБ",
        _ => $"{FileSizeBytes} Б",
    };

    [JsonIgnore]
    public string DimensionsText => $"{Width}×{Height}";

    [JsonIgnore]
    public string CreatedAtText => CreatedAt.LocalDateTime.ToString("dd.MM.yyyy HH:mm:ss");
}
