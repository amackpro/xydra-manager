using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Xydra.ViewModels;
using Xydra.Core;

namespace Xydra.Views;

public partial class MainWindow : Window
{
    private string _currentCategory = "All";
    private System.Windows.Threading.DispatcherTimer? _updateTimer;
    private List<DownloadItemViewModel> _selectedItems = new();
    private bool _selectionMode = false; // true when items are selected
    
    public MainWindow()
    {
        InitializeComponent();
        DataContext = App.MainViewModel;
        
        _updateTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _updateTimer.Tick += UpdateStats;
        _updateTimer.Start();
        
        UpdateDiskSpace();
        UpdateButtonStates();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        
        if (WindowState == WindowState.Minimized && App.Settings.MinimizeToTray)
        {
            Hide();
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (App.Settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
        }
        
        base.OnClosing(e);
    }
    
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }
    
    private void MinimizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }
    
    private void MaximizeButton_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
    
    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.MinimizeToTray)
        {
            Hide();
        }
        else
        {
            Close();
        }
    }
    
    private void ThemeToggle_Click(object sender, RoutedEventArgs e)
    {
        // Toggle between dark and light mode
        var currentTheme = App.Settings.Theme;
        var newTheme = Services.ThemeService.Instance.IsDarkMode 
            ? Services.AppTheme.Light 
            : Services.AppTheme.Dark;
        
        App.Settings.Theme = newTheme;
    }
    
    private void Scheduler_Click(object sender, RoutedEventArgs e)
    {
        var schedulerWindow = new SchedulerWindow(App.Scheduler)
        {
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        schedulerWindow.ShowDialog();
    }
    
    private void CategoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.Tag is string category)
        {
            _currentCategory = category;
            App.MainViewModel.FilterByCategory(category);
        }
    }
    
    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox textBox)
        {
            App.MainViewModel.SearchText = textBox.Text;
        }
    }
    
    private void DownloadsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedItems = DownloadsListBox.SelectedItems.Cast<DownloadItemViewModel>().ToList();
        _selectionMode = _selectedItems.Count > 0;
        
        UpdateButtonStates();
        UpdateSelectionText();
    }
    
    private void DownloadsListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Check if click is on empty area (not on an item)
        var hitTest = System.Windows.Media.VisualTreeHelper.HitTest(DownloadsListBox, e.GetPosition(DownloadsListBox));
        if (hitTest?.VisualHit != null)
        {
            // Walk up the visual tree to see if we hit a ListBoxItem
            var element = hitTest.VisualHit as DependencyObject;
            while (element != null && element != DownloadsListBox)
            {
                if (element is ListBoxItem)
                {
                    // Clicked on an item, let normal selection happen
                    return;
                }
                element = System.Windows.Media.VisualTreeHelper.GetParent(element);
            }
            
            // Clicked on empty area - clear selection
            DownloadsListBox.SelectedItems.Clear();
        }
    }
    
    private void UpdateSelectionText()
    {
        if (_selectedItems.Count == 0)
        {
            SelectionText.Text = "";
        }
        else if (_selectedItems.Count == 1)
        {
            SelectionText.Text = "1 item selected";
        }
        else
        {
            SelectionText.Text = $"{_selectedItems.Count} items selected";
        }
    }
    
    private void UpdateButtonStates()
    {
        // Find the text blocks in the button templates
        var pauseResumeIcon = FindChild<TextBlock>(PauseResumeBtn, "PauseResumeIcon");
        var pauseResumeText = FindChild<TextBlock>(PauseResumeBtn, "PauseResumeText");
        var stopText = FindChild<TextBlock>(StopBtn, "StopText");
        var deleteText = FindChild<TextBlock>(DeleteBtn, "DeleteText");
        
        if (_selectionMode && _selectedItems.Count > 0)
        {
            // Check if all selected items are paused/queued (can be resumed)
            var allPaused = _selectedItems.All(s => s.Status == DownloadStatus.Paused || s.Status == DownloadStatus.Queued);
            var anyDownloading = _selectedItems.Any(s => s.Status == DownloadStatus.Downloading);
            
            if (pauseResumeIcon != null && pauseResumeText != null)
            {
                if (allPaused)
                {
                    pauseResumeIcon.Text = "▶";
                    pauseResumeText.Text = _selectedItems.Count == 1 ? "Resume" : "Resume Selected";
                }
                else
                {
                    pauseResumeIcon.Text = "⏸";
                    pauseResumeText.Text = _selectedItems.Count == 1 ? "Pause" : "Pause Selected";
                }
            }
            
            if (stopText != null)
            {
                stopText.Text = _selectedItems.Count == 1 ? "Stop" : "Stop Selected";
            }
            
            if (deleteText != null)
            {
                deleteText.Text = _selectedItems.Count == 1 ? "Delete" : "Delete Selected";
            }
            
            // Show delete button when items selected
            DeleteBtn.Visibility = Visibility.Visible;
        }
        else
        {
            // No selection - show "All" buttons
            if (pauseResumeIcon != null) pauseResumeIcon.Text = "⏸";
            if (pauseResumeText != null) pauseResumeText.Text = "Pause All";
            if (stopText != null) stopText.Text = "Stop All";
            
            // Hide delete button when no selection
            DeleteBtn.Visibility = Visibility.Collapsed;
        }
    }
    
    private void PauseResumeBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectionMode && _selectedItems.Count > 0)
        {
            // Check if we should resume or pause
            var allPaused = _selectedItems.All(s => s.Status == DownloadStatus.Paused || s.Status == DownloadStatus.Queued);
            
            foreach (var item in _selectedItems.ToList())
            {
                if (allPaused)
                {
                    // Resume
                    if (item.CanStart)
                    {
                        App.MainViewModel.StartDownloadCommand.Execute(item);
                    }
                }
                else
                {
                    // Pause
                    if (item.CanPause)
                    {
                        App.MainViewModel.PauseDownloadCommand.Execute(item);
                    }
                }
            }
        }
        else
        {
            // Pause all
            App.MainViewModel.PauseAllCommand.Execute(null);
        }
        
        // Update button states after action
        Dispatcher.BeginInvoke(() => UpdateButtonStates(), System.Windows.Threading.DispatcherPriority.Background);
    }
    
    private void StopBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectionMode && _selectedItems.Count > 0)
        {
            // Stop selected
            foreach (var item in _selectedItems.ToList())
            {
                App.DownloadManager.CancelDownload(item.Id);
            }
        }
        else
        {
            // Stop all
            App.MainViewModel.StopAllCommand.Execute(null);
        }
    }
    
    private void DeleteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItems.Count == 0) return;
        
        // Show confirmation dialog
        var count = _selectedItems.Count;
        var displayName = count == 1 
            ? _selectedItems[0].FileName 
            : $"{count} downloads";
        
        var dialog = new Xydra.Views.DeleteConfirmDialog(displayName);
        dialog.Owner = this;
        
        if (dialog.ShowDialog() == true)
        {
            var deleteFile = dialog.DeleteFile;
            
            // Delete selected items
            foreach (var item in _selectedItems.ToList())
            {
                App.MainViewModel.DeleteDownloadCommand.Execute(item);
                
                // If user chose to delete files, delete the actual file
                if (deleteFile)
                {
                    try
                    {
                        var fullPath = System.IO.Path.Combine(item.SavePath, item.FileName);
                        if (System.IO.File.Exists(fullPath))
                        {
                            System.IO.File.Delete(fullPath);
                        }
                    }
                    catch { }
                }
            }
            
            // Clear selection
            DownloadsListBox.SelectedItems.Clear();
        }
    }
    
    private static T? FindChild<T>(DependencyObject parent, string childName) where T : DependencyObject
    {
        if (parent == null) return null;
        
        int childrenCount = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < childrenCount; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            
            if (child is T t && child is FrameworkElement fe && fe.Name == childName)
            {
                return t;
            }
            
            var result = FindChild<T>(child, childName);
            if (result != null) return result;
        }
        
        return null;
    }
    
    private void UpdateStats(object? sender, EventArgs e)
    {
        var downloads = App.DownloadManager.Downloads;
        
        var activeCount = downloads.Count(d => d.Status == DownloadStatus.Downloading);
        ActiveCountText.Text = $"{activeCount} Active";
        
        var completedCount = downloads.Count(d => d.Status == DownloadStatus.Completed);
        CompletedCountText.Text = $"{completedCount} Files";
        
        var totalSpeed = downloads.Where(d => d.Status == DownloadStatus.Downloading).Sum(d => d.Speed);
        TotalSpeedText.Text = FormatSpeed((long)totalSpeed);
        
        var currentDownload = downloads.FirstOrDefault(d => d.Status == DownloadStatus.Downloading);
        if (currentDownload != null)
        {
            var eta = currentDownload.Speed > 0 
                ? TimeSpan.FromSeconds((currentDownload.TotalBytes - currentDownload.DownloadedBytes) / currentDownload.Speed)
                : TimeSpan.Zero;
            
            StatusText.Text = $"Downloading: {FormatSpeed((long)currentDownload.Speed)} | Time Left: {FormatEta(eta)}";
        }
        else
        {
            StatusText.Text = "Ready";
        }
        
        // Update button states periodically in case download status changed
        if (_selectionMode)
        {
            UpdateButtonStates();
        }
    }
    
    private void UpdateDiskSpace()
    {
        try
        {
            var savePath = App.Settings.DefaultSavePath;
            if (!string.IsNullOrEmpty(savePath))
            {
                var drive = new DriveInfo(Path.GetPathRoot(savePath) ?? "C:");
                DiskSpaceText.Text = $"{FormatSize(drive.AvailableFreeSpace)} Free";
            }
        }
        catch
        {
            DiskSpaceText.Text = "-- Free";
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
        return $"{size:0.#} {sizes[order]}";
    }
    
    private static string FormatSpeed(long bytesPerSecond)
    {
        if (bytesPerSecond <= 0) return "0 KB/s";
        
        string[] sizes = { "B/s", "KB/s", "MB/s", "GB/s" };
        int order = 0;
        double speed = bytesPerSecond;
        while (speed >= 1024 && order < sizes.Length - 1)
        {
            order++;
            speed /= 1024;
        }
        return $"{speed:0.#} {sizes[order]}";
    }
    
    private static string FormatEta(TimeSpan eta)
    {
        if (eta == TimeSpan.Zero || eta == TimeSpan.MaxValue) return "--:--";
        if (eta.TotalHours >= 1) return $"{(int)eta.TotalHours}:{eta.Minutes:D2}:{eta.Seconds:D2}";
        return $"{eta.Minutes:D2}:{eta.Seconds:D2}";
    }

    private void DownloadsListBoxItem_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ListBoxItem item)
            return;

        if (!item.IsSelected)
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
                DownloadsListBox.SelectedItems.Clear();

            item.IsSelected = true;
         }

        item.Focus();
    }
}
