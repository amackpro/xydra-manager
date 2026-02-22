using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using Xydra.Core;
using Xydra.Services;
using Xydra.Views;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using MessageBoxResult = System.Windows.MessageBoxResult;

namespace Xydra.ViewModels;

public class MainViewModel : ViewModelBase
{
    private readonly DownloadManager _downloadManager;
    private readonly SettingsService _settings;
    private readonly System.Timers.Timer _refreshTimer;

    private ObservableCollection<DownloadItemViewModel> _downloads = new();
    private ObservableCollection<DownloadItemViewModel> _filteredDownloads = new();
    private DownloadItemViewModel? _selectedDownload;
    private string _statusText = "Ready";
    private int _activeDownloads;
    private double _totalSpeed;
    private string _currentFilter = "All";
    private string _searchText = "";

    public ObservableCollection<DownloadItemViewModel> Downloads
    {
        get => _downloads;
        set => SetProperty(ref _downloads, value);
    }
    
    public ObservableCollection<DownloadItemViewModel> FilteredDownloads
    {
        get => _filteredDownloads;
        set => SetProperty(ref _filteredDownloads, value);
    }

    public DownloadItemViewModel? SelectedDownload
    {
        get => _selectedDownload;
        set => SetProperty(ref _selectedDownload, value);
    }

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }
    
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public int ActiveDownloads
    {
        get => _activeDownloads;
        set { if (SetProperty(ref _activeDownloads, value)) OnPropertyChanged(nameof(HasActiveDownloads)); }
    }

    public double TotalSpeed
    {
        get => _totalSpeed;
        set => SetProperty(ref _totalSpeed, value);
    }
    
    // Computed properties for UI visibility
    public bool HasDownloads => FilteredDownloads.Count > 0;
    public bool HasNoDownloads => FilteredDownloads.Count == 0;
    public bool HasActiveDownloads => ActiveDownloads > 0;

    // Commands
    public ICommand OpenAddDownloadCommand { get; }
    public ICommand OpenSettingsCommand { get; }
    public ICommand StartDownloadCommand { get; }
    public ICommand PauseDownloadCommand { get; }
    public ICommand CancelDownloadCommand { get; }
    public ICommand RemoveDownloadCommand { get; }
    public ICommand DeleteDownloadCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand OpenFolderCommand { get; }
    public ICommand ClearCompletedCommand { get; }
    public ICommand StartAllCommand { get; }
    public ICommand PauseAllCommand { get; }
    public ICommand StopAllCommand { get; }
    public ICommand ShowDetailsCommand { get; }
    public ICommand UpdateLinkCommand { get; }

    public MainViewModel(DownloadManager downloadManager, SettingsService settings)
    {
        _downloadManager = downloadManager;
        _settings = settings;

        // Initialize commands
        OpenAddDownloadCommand = new RelayCommand(OpenAddDownload);
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        StartDownloadCommand = new AsyncRelayCommand(async p => await StartDownload(p as DownloadItemViewModel));
        PauseDownloadCommand = new RelayCommand(p => PauseDownload(p as DownloadItemViewModel));
        CancelDownloadCommand = new RelayCommand(p => CancelDownload(p as DownloadItemViewModel));
        RemoveDownloadCommand = new RelayCommand(p => RemoveDownload(p as DownloadItemViewModel));
        DeleteDownloadCommand = new RelayCommand(p => DeleteDownload(p as DownloadItemViewModel));
        OpenFileCommand = new RelayCommand(p => OpenFile(p as DownloadItemViewModel));
        ShowDetailsCommand = new RelayCommand(p => ShowDetails(p as DownloadItemViewModel));
        OpenFolderCommand = new RelayCommand(p => OpenFolder(p as DownloadItemViewModel));
        ClearCompletedCommand = new RelayCommand(ClearCompleted);
        StartAllCommand = new RelayCommand(StartAll);
        PauseAllCommand = new RelayCommand(PauseAll);
        StopAllCommand = new RelayCommand(StopAll);
        UpdateLinkCommand = new RelayCommand(p => UpdateLink(p as DownloadItemViewModel));

        // Subscribe to events
        _downloadManager.DownloadAdded += OnDownloadAdded;
        _downloadManager.DownloadRemoved += OnDownloadRemoved;
        _downloadManager.DownloadProgressChanged += OnDownloadProgressChanged;
        _downloadManager.DownloadStatusChanged += OnDownloadStatusChanged;

        // Load existing downloads
        foreach (var item in _downloadManager.Downloads)
        {
            Downloads.Add(new DownloadItemViewModel(item));
        }
        
        // Initialize filtered downloads
        FilteredDownloads = new ObservableCollection<DownloadItemViewModel>(Downloads);

        // Refresh timer for UI updates
        _refreshTimer = new System.Timers.Timer(500);
        _refreshTimer.Elapsed += (s, e) => RefreshStats();
        _refreshTimer.Start();
    }

    private void OpenAddDownload()
    {
        var dialog = new AddDownloadWindow();
        
        // Only set owner if main window is visible
        if (Application.Current.MainWindow?.IsVisible == true)
        {
            dialog.Owner = Application.Current.MainWindow;
        }
        
        if (dialog.ShowDialog() == true && dialog.ViewModel != null)
        {
            var vm = dialog.ViewModel;
            _ = AddDownloadAsync(vm.Url, vm.SavePath, vm.Connections, vm.StartImmediately, vm.FileName);
        }
    }

    public void OpenAddDownloadWithUrl(string url)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var dialog = new AddDownloadWindow(url);
            
            // Only set owner if main window is visible
            if (Application.Current.MainWindow?.IsVisible == true)
            {
                dialog.Owner = Application.Current.MainWindow;
            }
            
            if (dialog.ShowDialog() == true && dialog.ViewModel != null)
            {
                var vm = dialog.ViewModel;
                _ = AddDownloadAsync(vm.Url, vm.SavePath, vm.Connections, vm.StartImmediately, vm.FileName);
            }
        });
    }

    private async Task AddDownloadAsync(string url, string savePath, int connections, bool startImmediately, string? fileName = null)
    {
        try
        {
            await _downloadManager.AddDownloadAsync(url, savePath, connections, startImmediately, fileName);
            _settings.AddRecentLocation(savePath);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to add download: {ex.Message}", "Error", 
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    public async Task AddDownloadFromTrayAsync(string url, string savePath, int connections, bool startImmediately, string? fileName, bool showDetails, bool userInitiated = true)
    {
        try
        {
            var item = await _downloadManager.AddDownloadAsync(url, savePath, connections, startImmediately, fileName, userInitiated);
            _settings.AddRecentLocation(savePath);
            
            // Show download details if requested (when main window is hidden and download started)
            if (showDetails && item != null)
            {
                Application.Current.Dispatcher.Invoke(() =>
                {
                    var downloadVm = Downloads.FirstOrDefault(d => d.Id == item.Id);
                    if (downloadVm != null)
                    {
                        var detailsWindow = new Xydra.Views.DownloadDetailsWindow(downloadVm);
                        detailsWindow.Show();
                    }
                });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to add download: {ex.Message}", "Error", 
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task StartDownload(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        await _downloadManager.StartDownloadAsync(vm.Id);
    }

    private void PauseDownload(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        _downloadManager.PauseDownload(vm.Id);
    }

    private void CancelDownload(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        _downloadManager.CancelDownload(vm.Id);
    }

    private void RemoveDownload(DownloadItemViewModel? vm)
    {
        // Redirect to DeleteDownload which shows options dialog
        DeleteDownload(vm);
    }

    private void DeleteDownload(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        
        var dialog = new DeleteConfirmDialog(vm.FileName);
        if (Application.Current.MainWindow?.IsVisible == true)
        {
            dialog.Owner = Application.Current.MainWindow;
        }
        
        if (dialog.ShowDialog() == true)
        {
            _downloadManager.RemoveDownload(vm.Id, dialog.DeleteFile);
        }
    }

    private void OpenFile(DownloadItemViewModel? vm)
    {
        if (vm == null || !File.Exists(vm.FullPath)) return;
        
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = vm.FullPath,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OpenFolder(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        
        try
        {
            var path = File.Exists(vm.FullPath) ? vm.FullPath : vm.SavePath;
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\"");
        }
        catch { }
    }

    private void OpenSettings()
    {
        var dialog = new SettingsWindow(_settings)
        {
            Owner = Application.Current.MainWindow
        };
        dialog.ShowDialog();
        
        // Update download manager settings
        _downloadManager.DefaultSavePath = _settings.DefaultSavePath;
        _downloadManager.DefaultConnections = _settings.DefaultConnections;
    }

    private void ShowDetails(DownloadItemViewModel? vm)
    {
        if (vm == null) return;
        
        var dialog = new DownloadDetailsWindow(vm)
        {
            Owner = Application.Current.MainWindow
        };
        dialog.Show();
    }

    private void UpdateLink(DownloadItemViewModel? vm)
    {
        if (vm == null || !vm.CanUpdateLink) return;
        
        // Show input dialog for new URL
        var inputDialog = new UpdateLinkDialog(vm.Url)
        {
            Owner = Application.Current.MainWindow
        };
        
        if (inputDialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(inputDialog.NewUrl))
        {
            _ = UpdateLinkAsync(vm, inputDialog.NewUrl);
        }
    }
    
    private async Task UpdateLinkAsync(DownloadItemViewModel vm, string newUrl)
    {
        var success = await _downloadManager.UpdateLinkAsync(vm.Id, newUrl);
        if (success)
        {
            vm.Refresh();
            MessageBox.Show("Link updated successfully. You can now resume the download.", 
                "Link Updated", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        else
        {
            MessageBox.Show("Failed to update link. The URL may be invalid or inaccessible.", 
                "Update Failed", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ClearCompleted()
    {
        _downloadManager.ClearCompleted();
    }

    private void StartAll()
    {
        foreach (var download in Downloads.Where(d => 
            d.Status == DownloadStatus.Queued || d.Status == DownloadStatus.Paused))
        {
            _ = _downloadManager.StartDownloadAsync(download.Id);
        }
    }

    private void PauseAll()
    {
        foreach (var download in Downloads.Where(d => d.Status == DownloadStatus.Downloading))
        {
            _downloadManager.PauseDownload(download.Id);
        }
    }
    
    private void StopAll()
    {
        foreach (var download in Downloads.Where(d => 
            d.Status == DownloadStatus.Downloading || d.Status == DownloadStatus.Queued))
        {
            _downloadManager.CancelDownload(download.Id);
        }
    }
    
    public void FilterByCategory(string category)
    {
        _currentFilter = category;
        ApplyFilter();
    }
    
    private void ApplyFilter()
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            IEnumerable<DownloadItemViewModel> filtered = _currentFilter switch
            {
                "Downloading" => Downloads.Where(d => d.Status == DownloadStatus.Downloading),
                "Queued" => Downloads.Where(d => d.Status == DownloadStatus.Queued),
                "Paused" => Downloads.Where(d => d.Status == DownloadStatus.Paused),
                "Completed" => Downloads.Where(d => d.Status == DownloadStatus.Completed),
                "Failed" => Downloads.Where(d => d.Status == DownloadStatus.Failed || d.Status == DownloadStatus.LinkExpired),
                "Compressed" => Downloads.Where(d => IsCompressed(d.FileName)),
                "Documents" => Downloads.Where(d => IsDocument(d.FileName)),
                "Music" => Downloads.Where(d => IsMusic(d.FileName)),
                "Videos" => Downloads.Where(d => IsVideo(d.FileName)),
                _ => Downloads
            };
            
            // Apply search filter
            if (!string.IsNullOrWhiteSpace(_searchText))
            {
                filtered = filtered.Where(d => d.FileName.Contains(_searchText, StringComparison.OrdinalIgnoreCase));
            }
            
            FilteredDownloads = new ObservableCollection<DownloadItemViewModel>(filtered);
            OnPropertyChanged(nameof(HasDownloads));
            OnPropertyChanged(nameof(HasNoDownloads));
        });
    }
    
    private static bool IsCompressed(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".zip" or ".rar" or ".7z" or ".tar" or ".gz" or ".bz2" or ".xz" or ".tgz";
    }
    
    private static bool IsDocument(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".pdf" or ".doc" or ".docx" or ".xls" or ".xlsx" or ".ppt" or ".pptx" or ".txt" or ".rtf" or ".odt";
    }
    
    private static bool IsMusic(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".mp3" or ".flac" or ".wav" or ".aac" or ".ogg" or ".m4a" or ".wma";
    }
    
    private static bool IsVideo(string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext is ".mp4" or ".mkv" or ".avi" or ".mov" or ".wmv" or ".flv" or ".webm" or ".m4v";
    }

    private void OnDownloadAdded(DownloadItem item)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            if (!Downloads.Any(d => d.Id == item.Id))
            {
                Downloads.Insert(0, new DownloadItemViewModel(item));
                ApplyFilter();
            }
        });
    }

    private void OnDownloadRemoved(DownloadItem item)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var vm = Downloads.FirstOrDefault(d => d.Id == item.Id);
            if (vm != null)
            {
                Downloads.Remove(vm);
                ApplyFilter();
            }
        });
    }

    private void OnDownloadProgressChanged(DownloadItem item)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var vm = Downloads.FirstOrDefault(d => d.Id == item.Id);
            vm?.Refresh();
        });
    }

    private void OnDownloadStatusChanged(DownloadItem item)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var vm = Downloads.FirstOrDefault(d => d.Id == item.Id);
            vm?.Refresh();
        });
    }

    private void RefreshStats()
    {
        Application.Current?.Dispatcher.Invoke(() =>
        {
            ActiveDownloads = Downloads.Count(d => d.Status == DownloadStatus.Downloading);
            TotalSpeed = Downloads.Where(d => d.Status == DownloadStatus.Downloading).Sum(d => d.Speed);
            
            StatusText = ActiveDownloads > 0 
                ? $"{ActiveDownloads} active download(s)" 
                : "Ready";
            
            OnPropertyChanged(nameof(HasActiveDownloads));
        });
    }
}

public class DownloadItemViewModel : ViewModelBase
{
    private readonly DownloadItem _item;

    public string Id => _item.Id;
    public string Url => _item.Url;
    public string FileName => _item.FileName;
    public string SavePath => _item.SavePath;
    public string FullPath => _item.FullPath;
    public long TotalBytes => _item.TotalBytes;
    public long DownloadedBytes => _item.DownloadedBytes;
    public double Progress => _item.Progress;
    public double Speed => _item.Speed;
    public TimeSpan? Eta => _item.EstimatedTimeRemaining;
    public DownloadStatus Status => _item.Status;
    public DateTime CreatedAt => _item.CreatedAt;
    public string? ErrorMessage => _item.ErrorMessage;
    
    // File type info
    public string FileTypeIcon => _item.FileType.Icon;
    public string FileTypeCategory => _item.FileType.Category;
    
    // Progress as 0.0-1.0 for ScaleTransform
    public double ProgressPercent => Progress / 100.0;

    public bool CanStart => Status == DownloadStatus.Queued || Status == DownloadStatus.Paused || Status == DownloadStatus.Failed;
    public bool CanPause => Status == DownloadStatus.Downloading;
    public bool IsCompleted => Status == DownloadStatus.Completed;
    public bool IsLinkExpired => Status == DownloadStatus.LinkExpired;
    public bool CanUpdateLink => Status == DownloadStatus.Paused || Status == DownloadStatus.LinkExpired || Status == DownloadStatus.Failed;

    public DownloadItemViewModel(DownloadItem item)
    {
        _item = item;
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(DownloadedBytes));
        OnPropertyChanged(nameof(TotalBytes));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(ProgressPercent));
        OnPropertyChanged(nameof(Speed));
        OnPropertyChanged(nameof(Eta));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(IsCompleted));
        OnPropertyChanged(nameof(IsLinkExpired));
        OnPropertyChanged(nameof(CanUpdateLink));
        OnPropertyChanged(nameof(ErrorMessage));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(FileTypeIcon));
        OnPropertyChanged(nameof(FileTypeCategory));
    }
}
