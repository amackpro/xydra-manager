using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xydra.ViewModels;
using Xydra.Core;

namespace Xydra.Views;

public partial class AddDownloadWindow : Window
{
    public AddDownloadViewModel? ViewModel { get; private set; }
    private readonly DownloadEngine _engine = new();

    public AddDownloadWindow(string? initialUrl = null)
    {
        InitializeComponent();
        ViewModel = new AddDownloadViewModel(initialUrl);
        DataContext = ViewModel;
        
        Closed += (s, e) => _engine.Dispose();
        
        if (!string.IsNullOrEmpty(initialUrl))
        {
            _ = FetchFileInfoAsync(initialUrl);
        }
    }
    
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private async void UrlTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var url = UrlTextBox.Text?.Trim();
        if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            FileInfoPanel.Visibility = Visibility.Collapsed;
            return;
        }
        
        await FetchFileInfoAsync(url);
    }

    private void FileNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // ViewModel binding handles file exists check automatically
    }

    private async Task FetchFileInfoAsync(string url)
    {
        try
        {
            FileInfoPanel.Visibility = Visibility.Visible;
            FileSizeText.Text = "Fetching info...";
            
            var info = await _engine.GetFileInfoAsync(url);
            
            if (ViewModel != null)
            {
                ViewModel.FileName = info.FileName;
            }
            
            FileIconText.Text = FileTypeDetector.Detect(info.FileName).Icon;
            
            if (info.Size > 0)
            {
                FileSizeText.Text = $"{FormatSize(info.Size)}";
                if (info.SupportsResume)
                    FileSizeText.Text += " • Resumable ✓";
            }
            else
            {
                FileSizeText.Text = "Size unknown";
            }
        }
        catch
        {
            FileInfoPanel.Visibility = Visibility.Collapsed;
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] sizes = { "B", "KB", "MB", "GB", "TB" };
        int order = 0;
        double size = bytes;
        while (size >= 1024 && order < sizes.Length - 1)
        {
            order++;
            size /= 1024;
        }
        return $"{size:0.##} {sizes[order]}";
    }

    private void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Select Save Location",
            FileName = ViewModel?.FileName ?? "download",
            InitialDirectory = ViewModel?.SavePath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        };

        if (dialog.ShowDialog() == true)
        {
            var dir = System.IO.Path.GetDirectoryName(dialog.FileName);
            if (!string.IsNullOrEmpty(dir) && ViewModel != null)
            {
                ViewModel.SavePath = dir;
                var fileName = System.IO.Path.GetFileName(dialog.FileName);
                if (!string.IsNullOrEmpty(fileName))
                {
                    ViewModel.FileName = fileName;
                }
            }
        }
    }

    private void AutoRename_Click(object sender, RoutedEventArgs e)
    {
        ViewModel?.AutoRenameIfExists();
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel?.FileExists == true)
        {
            var result = System.Windows.MessageBox.Show(
                $"The file '{ViewModel.FileName}' already exists in the selected location.\n\n" +
                "Do you want to overwrite it?",
                "File Already Exists",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning);

            if (result == MessageBoxResult.Cancel)
                return;
            
            if (result == MessageBoxResult.No)
            {
                ViewModel.AutoRenameIfExists();
            }
        }
        
        DialogResult = true;
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
    
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
