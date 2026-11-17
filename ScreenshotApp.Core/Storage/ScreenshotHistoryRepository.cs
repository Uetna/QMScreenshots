using ScreenshotApp.Core.Json;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Core.Storage;

/// <summary>
/// История последних снимков в локальном JSON-файле.
/// </summary>
public sealed class ScreenshotHistoryRepository
{
    private readonly string _filePath;
    private readonly object _sync = new();
    private readonly List<ScreenshotHistoryEntry> _entries;
    private int _limit;

    public ScreenshotHistoryRepository(string? filePath = null, int limit = 100)
    {
        _filePath = filePath ?? AppPaths.HistoryFile;
        _limit = Math.Clamp(limit, 10, 500);
        _entries = LoadFromDisk(_limit);

        lock (_sync)
        {
            if (TrimLocked())
            {
                SaveLocked();
            }
        }
    }

    /// <summary>
    /// Предел количества записей. Уменьшение лимита сразу обрезает историю.
    /// </summary>
    public int Limit
    {
        get => _limit;
        set
        {
            var clamped = Math.Clamp(value, 10, 500);
            bool trimmed;

            lock (_sync)
            {
                if (_limit == clamped)
                {
                    return;
                }

                _limit = clamped;
                trimmed = TrimLocked();
                if (trimmed)
                {
                    SaveLocked();
                }
            }

            if (trimmed)
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? Changed;

    public IReadOnlyList<ScreenshotHistoryEntry> GetAll()
    {
        lock (_sync)
        {
            return _entries.ToList();
        }
    }

    public void Add(ScreenshotHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        lock (_sync)
        {
            _entries.RemoveAll(e => string.Equals(e.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase));
            _entries.Insert(0, entry);
            TrimLocked();
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool Remove(string filePath)
    {
        bool removed;

        lock (_sync)
        {
            removed = _entries.RemoveAll(e => string.Equals(e.FilePath, filePath, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
            {
                SaveLocked();
            }
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            SaveLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public int RemoveMissingFiles()
    {
        int removed;

        lock (_sync)
        {
            removed = _entries.RemoveAll(e => !File.Exists(e.FilePath));
            if (removed > 0)
            {
                SaveLocked();
            }
        }

        if (removed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    private bool TrimLocked()
    {
        if (_entries.Count <= _limit)
        {
            return false;
        }

        _entries.RemoveRange(_limit, _entries.Count - _limit);
        return true;
    }

    private List<ScreenshotHistoryEntry> LoadFromDisk(int limit)
    {
        try
        {
            var entries = JsonFile.Read<List<ScreenshotHistoryEntry>>(_filePath);
            if (entries is null)
            {
                return new List<ScreenshotHistoryEntry>();
            }

            entries.RemoveAll(e => string.IsNullOrWhiteSpace(e.FilePath));
            entries.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));

            if (entries.Count > limit)
            {
                entries.RemoveRange(limit, entries.Count - limit);
            }

            return entries;
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось прочитать историю снимков.", ex);
            PreserveUnreadableFile();
            return new List<ScreenshotHistoryEntry>();
        }
    }

    /// <summary>
    /// Сохраняет копию нечитаемого файла, чтобы последующая запись не уничтожила данные безвозвратно.
    /// </summary>
    private void PreserveUnreadableFile()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            var backup = $"{_filePath}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
            if (!File.Exists(backup))
            {
                File.Copy(_filePath, backup);
            }

            AppLogger.Warn($"Копия нечитаемой истории сохранена: {backup}");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Не удалось сохранить копию нечитаемой истории.", ex);
        }
    }

    /// <summary>Вызывается только под <see cref="_sync"/>.</summary>
    private void SaveLocked()
    {
        try
        {
            JsonFile.Write(_filePath, _entries);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Не удалось сохранить историю снимков.", ex);
        }
    }
}
