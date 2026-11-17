using ScreenshotApp.Core.Json;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Core.Settings;

public interface ISettingsService
{
    AppSettings Current { get; }

    event EventHandler? Changed;

    void Save(AppSettings settings);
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

    public void Save(AppSettings settings)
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

        Changed?.Invoke(this, EventArgs.Empty);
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
