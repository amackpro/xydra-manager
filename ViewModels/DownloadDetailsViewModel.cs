using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using Xydra.Core;
using Color = System.Windows.Media.Color;

namespace Xydra.ViewModels;

public class DownloadDetailsViewModel : ViewModelBase
{
    private readonly DownloadItemViewModel _download;
    private readonly List<double> _speedHistory = new();
    private const int MaxHistoryPoints = 60;

    public DownloadDetailsViewModel(DownloadItemViewModel download)
    {
        _download = download;
        UpdateChunkDetails();
    }

    // Basic Properties
    public string Id => _download.Id;
    public string Url => _download.Url;
    public string FileName => _download.FileName;
    public string SavePath => _download.SavePath;
    public string FullPath => Path.Combine(_download.SavePath, _download.FileName);
    public long TotalBytes => _download.TotalBytes;
    public long DownloadedBytes => _download.DownloadedBytes;
    public double Progress => _download.Progress;
    public double Speed => _download.Speed;
    public TimeSpan? Eta => _download.Eta;
    public DownloadStatus Status => _download.Status;
    public DateTime CreatedAt => _download.CreatedAt;
    public string FileTypeIcon => _download.FileTypeIcon;
    public string FileTypeCategory => _download.FileTypeCategory;
    public string? ETag { get; private set; }
    public bool SupportsResume { get; private set; }

    // Formatted Text Properties
    public string DownloadedText
    {
        get
        {
            var downloaded = FormatSize(DownloadedBytes);
            var total = FormatSize(TotalBytes);
            return $"{downloaded} / {total}";
        }
    }
    public string TotalSizeText => FormatSize(TotalBytes);
    public string SpeedText => FormatSpeed(Speed);
    public string EtaText => Eta.HasValue ? FormatEta(Eta.Value) : "--:--";
    public string ProgressText => string.Format(CultureInfo.InvariantCulture, "{0:0.0}%", Progress);
    public string ConnectionsText => $"{ActiveChunks} / {TotalChunks}";
    public string StatusText => Status.ToString();
    public string PeakSpeedText => FormatSpeed(MaxSpeed);
    public string AvgSpeedText => FormatSpeed(AverageSpeed);
    public string ResumeText => SupportsResume ? "Supported" : "Not Supported";
    public SolidColorBrush ResumeColor => SupportsResume 
        ? new SolidColorBrush(Color.FromRgb(34, 197, 94)) 
        : new SolidColorBrush(Color.FromRgb(239, 68, 68));
    public string CreatedText => CreatedAt.ToString("MMM dd, yyyy HH:mm");
    
    // Speed Stats
    public double MaxSpeed => _speedHistory.Count > 0 ? _speedHistory.Max() : 0;
    public double AverageSpeed => _speedHistory.Count > 0 ? _speedHistory.Average() : 0;
    public List<double> SpeedHistory => _speedHistory;

    // Chunk Properties
    public ObservableCollection<ChunkDetailViewModel> Chunks { get; } = new();
    public int ActiveChunks => Chunks.Count(c => c.IsActive);
    public int TotalChunks => Chunks.Count > 0 ? Chunks.Count : 1;
    public bool HasChunks => Chunks.Count > 1;
    public bool IsSingleThread => Chunks.Count <= 1;

    public void Refresh()
    {
        _speedHistory.Add(Speed);
        if (_speedHistory.Count > MaxHistoryPoints)
            _speedHistory.RemoveAt(0);

        UpdateChunkDetails();

        OnPropertyChanged(nameof(DownloadedBytes));
        OnPropertyChanged(nameof(Progress));
        OnPropertyChanged(nameof(Speed));
        OnPropertyChanged(nameof(Eta));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(DownloadedText));
        OnPropertyChanged(nameof(SpeedText));
        OnPropertyChanged(nameof(EtaText));
        OnPropertyChanged(nameof(ProgressText));
        OnPropertyChanged(nameof(ConnectionsText));
        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(PeakSpeedText));
        OnPropertyChanged(nameof(AvgSpeedText));
        OnPropertyChanged(nameof(MaxSpeed));
        OnPropertyChanged(nameof(AverageSpeed));
        OnPropertyChanged(nameof(ActiveChunks));
        OnPropertyChanged(nameof(HasChunks));
        OnPropertyChanged(nameof(IsSingleThread));
    }

    private void UpdateChunkDetails()
    {
        var downloadItem = App.DownloadManager?.Downloads.FirstOrDefault(d => d.Id == Id);
        if (downloadItem == null) return;

        SupportsResume = downloadItem.SupportsResume;
        ETag = downloadItem.ETag;

        var chunks = downloadItem.Chunks;
        if (chunks == null || chunks.Count == 0)
        {
            if (Chunks.Count > 0) Chunks.Clear();
            return;
        }

        var activeCount = chunks.Count(c => !c.IsComplete && c.DownloadedBytes > 0);
        var speedPerChunk = activeCount > 0 ? Speed / activeCount : 0;

        while (Chunks.Count < chunks.Count)
            Chunks.Add(new ChunkDetailViewModel());
        while (Chunks.Count > chunks.Count)
            Chunks.RemoveAt(Chunks.Count - 1);

        for (int i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            var vm = Chunks[i];
            vm.Index = i + 1;
            vm.Progress = chunk.Progress;
            vm.IsComplete = chunk.IsComplete;
            vm.IsActive = !chunk.IsComplete && chunk.DownloadedBytes > 0;
            vm.Speed = vm.IsActive ? speedPerChunk : 0;
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        int order = 0;
        double size = bytes;
        while (size >= 1024 && order < sizes.Length - 1) { order++; size /= 1024; }
        return $"{size:0.##} {sizes[order]}";
    }

    private static string FormatSpeed(double bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "0 B/s";
        string[] sizes = { "B/s", "KB/s", "MB/s", "GB/s" };
        int order = 0;
        double speed = bytesPerSecond;
        while (speed >= 1024 && order < sizes.Length - 1) { order++; speed /= 1024; }
        return $"{speed:0.#} {sizes[order]}";
    }

    private static string FormatEta(TimeSpan eta)
    {
        if (eta.TotalDays >= 1) return $"{eta.Days}d {eta.Hours}h";
        if (eta.TotalHours >= 1) return $"{eta.Hours}h {eta.Minutes}m";
        if (eta.TotalMinutes >= 1) return $"{eta.Minutes}m {eta.Seconds}s";
        return $"{eta.Seconds}s";
    }
}

public class ChunkDetailViewModel : ViewModelBase
{
    private int _index;
    private double _progress;
    private double _speed;
    private bool _isComplete;
    private bool _isActive;

    public int Index { get => _index; set => SetProperty(ref _index, value); }
    public double Progress
    {
        get => _progress;
        set { if (SetProperty(ref _progress, value)) { OnPropertyChanged(nameof(ProgressPercent)); OnPropertyChanged(nameof(ProgressText)); } }
    }
    public double Speed { get => _speed; set { if (SetProperty(ref _speed, value)) OnPropertyChanged(nameof(SpeedText)); } }
    public bool IsComplete { get => _isComplete; set { if (SetProperty(ref _isComplete, value)) { OnPropertyChanged(nameof(StatusColor)); OnPropertyChanged(nameof(ProgressBrush)); } } }
    public bool IsActive { get => _isActive; set { if (SetProperty(ref _isActive, value)) { OnPropertyChanged(nameof(StatusColor)); OnPropertyChanged(nameof(ProgressBrush)); } } }

    public string ThreadName => $"#{Index}";
    public string ProgressText => $"{Progress:0}%";
    public string SpeedText => Speed > 0 ? $"{Speed / 1024 / 1024:0.#} MB/s" : "";
    
    // Progress as 0.0-1.0 for ScaleTransform
    public double ProgressPercent => Progress / 100.0;

    public SolidColorBrush ProgressBrush => IsComplete
        ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
        : IsActive ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
        : new SolidColorBrush(Color.FromRgb(80, 80, 80));

    public SolidColorBrush StatusColor => IsComplete
        ? new SolidColorBrush(Color.FromRgb(34, 197, 94))
        : IsActive ? new SolidColorBrush(Color.FromRgb(99, 102, 241))
        : new SolidColorBrush(Color.FromRgb(80, 80, 80));
}
