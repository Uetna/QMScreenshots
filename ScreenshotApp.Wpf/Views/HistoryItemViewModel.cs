using System.ComponentModel;
using System.IO;
using System.Windows.Media.Imaging;
using ScreenshotApp.Core.Storage;

namespace ScreenshotApp.Wpf.Views;

/// <summary>
/// Элемент списка истории с асинхронной загрузкой миниатюры.
/// </summary>
public sealed class HistoryItemViewModel : INotifyPropertyChanged
{
    private readonly TaskScheduler _uiScheduler;
    private BitmapSource? _thumbnail;
    private bool _thumbnailRequested;

    public HistoryItemViewModel(ScreenshotHistoryEntry entry)
    {
        Entry = entry;
        _uiScheduler = SynchronizationContext.Current is null
            ? TaskScheduler.Default
            : TaskScheduler.FromCurrentSynchronizationContext();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ScreenshotHistoryEntry Entry { get; }

    public string FileName => Entry.FileName;

    public string CreatedAtText => Entry.CreatedAtText;

    public string DetailsText => $"{Entry.DimensionsText} · {Entry.SizeText} · {Entry.Format}";

    public string PathText => Entry.FilePath;

    public BitmapSource? Thumbnail
    {
        get
        {
            RequestThumbnail();
            return _thumbnail;
        }
    }

    private void RequestThumbnail()
    {
        if (_thumbnailRequested)
        {
            return;
        }

        _thumbnailRequested = true;
        var path = Entry.FilePath;

        _ = Task.Run(() => LoadThumbnail(path))
            .ContinueWith(
                task => UpdateThumbnail(task.Result),
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion,
                _uiScheduler);
    }

    private void UpdateThumbnail(BitmapSource? thumbnail)
    {
        _thumbnail = thumbnail;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
    }

    private static BitmapSource? LoadThumbnail(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 336;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
