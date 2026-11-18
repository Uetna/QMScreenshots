using System.IO;
using System.Windows;
using System.Windows.Controls;
using ScreenshotApp.Core.Logging;
using ScreenshotApp.Core.Storage;
using ScreenshotApp.Wpf.Services;

namespace ScreenshotApp.Wpf.Views;

/// <summary>
/// Окно истории последних снимков с миниатюрами и быстрыми действиями.
/// </summary>
public partial class HistoryWindow : Window
{
    private readonly ScreenshotHistoryRepository _repository;

    public HistoryWindow(ScreenshotHistoryRepository repository)
    {
        InitializeComponent();

        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _repository.Changed += OnRepositoryChanged;

        Reload();
        Closed += (_, _) => _repository.Changed -= OnRepositoryChanged;
    }

    private void OnRepositoryChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            Reload();
        }
        else
        {
            Dispatcher.BeginInvoke(Reload);
        }
    }

    private void Reload()
    {
        var selectedPath = (HistoryList.SelectedItem as HistoryItemViewModel)?.Entry.FilePath;

        _repository.RemoveMissingFiles();
        var items = _repository.GetAll().Select(entry => new HistoryItemViewModel(entry)).ToList();

        HistoryList.ItemsSource = items;
        CountText.Text = items.Count == 0 ? string.Empty : $"{items.Count} шт.";
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (selectedPath is not null)
        {
            var restored = items.FirstOrDefault(item => string.Equals(item.Entry.FilePath, selectedPath, StringComparison.OrdinalIgnoreCase));
            if (restored is not null)
            {
                HistoryList.SelectedItem = restored;
            }
        }

        UpdateButtons();
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        var hasSelection = HistoryList.SelectedItem is HistoryItemViewModel;
        OpenButton.IsEnabled = hasSelection;
        OpenFolderButton.IsEnabled = hasSelection;
        RemoveButton.IsEnabled = hasSelection;
    }

    private void OnListDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryItemViewModel item)
        {
            ShellService.OpenFile(item.Entry.FilePath);
        }
    }

    private void OnOpenClick(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryItemViewModel item)
        {
            ShellService.OpenFile(item.Entry.FilePath);
        }
    }

    private void OnOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryItemViewModel item)
        {
            ShellService.SelectFile(item.Entry.FilePath);
        }
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (HistoryList.SelectedItem is not HistoryItemViewModel item)
        {
            return;
        }

        var answer = MessageBox.Show(
            "Удалить запись из истории? Сам файл останется на диске." + Environment.NewLine + item.FileName,
            "QM Screenshots",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            _repository.Remove(item.Entry.FilePath);
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "Очистить историю? Файлы снимков останутся на диске.",
            "QM Screenshots",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (answer == MessageBoxResult.Yes)
        {
            _repository.Clear();
        }
    }

    private void OnRefreshClick(object sender, RoutedEventArgs e) => Reload();
}
