using System.IO;
using System.Net.Http;
using System.Windows.Input;
using Xydra.Services;
using Microsoft.Win32;

namespace Xydra.ViewModels;

public class AddDownloadViewModel : ViewModelBase
{
    private string _url = "";
    private string _fileName = "";
    private string _savePath = "";
    private long _fileSize;
    private bool _supportsResume;
    private int _connections = 8;
    private bool _startImmediately = true;
    private bool _showDetails = true;
    private bool _isLoading;
    private string? _errorMessage;
    private bool _isUrlValid;
    private bool _fileExists;
    private string _fileExistsMessage = "";
    private string _cookies = "";
    private string _userAgent = "";

    public string Url
    {
        get => _url;
        set
        {
            if (SetProperty(ref _url, value))
            {
                IsUrlValid = Uri.TryCreate(value, UriKind.Absolute, out var uri) 
                    && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
                ErrorMessage = null;
                OnPropertyChanged(nameof(IsValid));
            }
        }
    }

    public string FileName
    {
        get => _fileName;
        set
        {
            if (SetProperty(ref _fileName, value))
            {
                CheckFileExists();
                OnPropertyChanged(nameof(IsValid));
            }
        }
    }

    public string SavePath
    {
        get => _savePath;
        set
        {
            if (SetProperty(ref _savePath, value))
            {
                CheckFileExists();
                OnPropertyChanged(nameof(IsValid));
            }
        }
    }

    public long FileSize
    {
        get => _fileSize;
        set
        {
            if (SetProperty(ref _fileSize, value))
                OnPropertyChanged(nameof(HasFileInfo));
        }
    }

    public bool SupportsResume
    {
        get => _supportsResume;
        set => SetProperty(ref _supportsResume, value);
    }

    public int Connections
    {
        get => _connections;
        set => SetProperty(ref _connections, value);
    }

    public bool StartImmediately
    {
        get => _startImmediately;
        set
        {
            if (SetProperty(ref _startImmediately, value))
                OnPropertyChanged(nameof(StartImmediately));
        }
    }

    public bool ShowDetails
    {
        get => _showDetails;
        set => SetProperty(ref _showDetails, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => SetProperty(ref _isLoading, value);
    }

    public string? ErrorMessage
    {
        get => _errorMessage;
        set => SetProperty(ref _errorMessage, value);
    }

    public bool IsUrlValid
    {
        get => _isUrlValid;
        set => SetProperty(ref _isUrlValid, value);
    }

    public bool FileExists
    {
        get => _fileExists;
        set => SetProperty(ref _fileExists, value);
    }

    public string FileExistsMessage
    {
        get => _fileExistsMessage;
        set => SetProperty(ref _fileExistsMessage, value);
    }
    
    /// <summary>
    /// Cookies for authenticated downloads (from browser)
    /// </summary>
    public string Cookies
    {
        get => _cookies;
        set => SetProperty(ref _cookies, value);
    }
    
    /// <summary>
    /// User agent string from browser
    /// </summary>
    public string UserAgent
    {
        get => _userAgent;
        set => SetProperty(ref _userAgent, value);
    }

    public bool HasFileInfo => FileSize > 0;
    
    public bool IsValid => IsUrlValid && !string.IsNullOrWhiteSpace(SavePath) && !string.IsNullOrWhiteSpace(FileName);

    public List<string> RecentLocations { get; }

    public ICommand BrowseFolderCommand { get; }

    public AddDownloadViewModel(string? initialUrl = null)
    {
        RecentLocations = App.Settings.RecentLocations.ToList();
        SavePath = App.Settings.DefaultSavePath;
        Connections = App.Settings.DefaultConnections;

        BrowseFolderCommand = new RelayCommand(BrowseFolder);

        if (!string.IsNullOrWhiteSpace(initialUrl))
        {
            Url = initialUrl;
        }
    }

    private void BrowseFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Download Location",
            InitialDirectory = SavePath
        };

        if (dialog.ShowDialog() == true)
        {
            SavePath = dialog.FolderName;
        }
    }

    private void CheckFileExists()
    {
        if (string.IsNullOrWhiteSpace(SavePath) || string.IsNullOrWhiteSpace(FileName))
        {
            FileExists = false;
            FileExistsMessage = "";
            return;
        }

        var fullPath = Path.Combine(SavePath, FileName);
        FileExists = File.Exists(fullPath);
        
        if (FileExists)
        {
            FileExistsMessage = $"⚠️ File '{FileName}' already exists in this location";
        }
        else
        {
            FileExistsMessage = "";
        }
    }

    public string GetUniqueFileName()
    {
        if (string.IsNullOrWhiteSpace(SavePath) || string.IsNullOrWhiteSpace(FileName))
            return FileName;

        var fullPath = Path.Combine(SavePath, FileName);
        if (!File.Exists(fullPath))
            return FileName;

        var directory = SavePath;
        var nameWithoutExt = Path.GetFileNameWithoutExtension(FileName);
        var extension = Path.GetExtension(FileName);
        
        int counter = 1;
        string newFileName;
        do
        {
            newFileName = $"{nameWithoutExt} ({counter}){extension}";
            fullPath = Path.Combine(directory, newFileName);
            counter++;
        } while (File.Exists(fullPath) && counter < 1000);

        return newFileName;
    }

    public void AutoRenameIfExists()
    {
        if (FileExists)
        {
            FileName = GetUniqueFileName();
        }
    }
}
