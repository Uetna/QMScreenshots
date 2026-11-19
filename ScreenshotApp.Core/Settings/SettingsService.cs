using ScreenshotApp.Core.Json;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Core.Settings;

public interface ISettingsService
{
    AppSettings Current { get; }

    event EventHandler? Changed;

    /// <summary>
    /// Сохраняет настройки. При <paramref name="notify"/>=<c>false</c> событие <see cref="Changed"/>
    /// не поднимается: используется для фонового сохранения не влияющих на сервисы значений.
    /// </summary>
    void Save(AppSettings settings, bool notify = true);
}

public sealed class SettingsService : ISettingsService
{
    private readonly string _filePath;
    private AppSettings _current;

    public SettingsService(string? filePath = null)
    {
        _filePath = filePath ?? AppPaths.SettingsFile;
        _current = LoadFromDisk();
    }

    public AppSettings Current => _current;

    public event EventHandler? Changed;

    public void Save(AppSettings settings, bool notify = true)
    {
        _current = settings.Normalize();
        try
        {
            JsonFile.Write(_filePath, _current);
            AppLogger.Info($"Настройки сохранены: {_filePath}");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось сохранить настройки.", ex);
            throw;
        }

        if (notify)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private AppSettings LoadFromDisk()
    {
        try
        {
            var settings = JsonFile.Read<AppSettings>(_filePath);
            return (settings ?? new AppSettings()).Normalize();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось прочитать настройки, используются значения по умолчанию.", ex);
            return new AppSettings().Normalize();
        }
    }
}
