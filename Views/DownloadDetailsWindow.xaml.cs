using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Xydra.Core;
using Xydra.ViewModels;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;
using MessageBox = System.Windows.MessageBox;
using Clipboard = System.Windows.Clipboard;

namespace Xydra.Views;

public partial class DownloadDetailsWindow : Window
{
    private readonly DownloadDetailsViewModel _viewModel;
    private readonly DownloadItemViewModel _downloadVm;
    private readonly System.Timers.Timer _refreshTimer;

    public DownloadDetailsWindow(DownloadItemViewModel download)
    {
        InitializeComponent();
        
        _downloadVm = download;
        _viewModel = new DownloadDetailsViewModel(download);
        DataContext = _viewModel;

        // Refresh timer
        _refreshTimer = new System.Timers.Timer(200);
        _refreshTimer.Elapsed += (s, e) => Dispatcher.Invoke(UpdateUI);
        _refreshTimer.Start();

        Closed += (s, e) => _refreshTimer.Stop();
        
        UpdateButtonStates();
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

    private void UpdateUI()
    {
        _viewModel.Refresh();
        UpdateProgressBar();
        DrawSpeedGraph();
        UpdateButtonStates();
    }

    private void UpdateButtonStates()
    {
        var status = _viewModel.Status;
        
        // Show Resume when paused/queued/failed, show Pause when downloading
        bool canResume = status == DownloadStatus.Paused || 
                         status == DownloadStatus.Queued || 
                         status == DownloadStatus.Failed;
        bool canPause = status == DownloadStatus.Downloading;
        bool isCompleted = status == DownloadStatus.Completed;
        bool isLinkExpired = status == DownloadStatus.LinkExpired;
        bool canUpdateLink = status == DownloadStatus.Paused || 
                             status == DownloadStatus.LinkExpired || 
                             status == DownloadStatus.Failed;
        
        ResumeButton.Visibility = (canResume && !isCompleted && !isLinkExpired) ? Visibility.Visible : Visibility.Collapsed;
        PauseButton.Visibility = canPause ? Visibility.Visible : Visibility.Collapsed;
        UpdateLinkButton.Visibility = canUpdateLink ? Visibility.Visible : Visibility.Collapsed;
        
        // Hide control buttons if completed
        if (isCompleted)
        {
            ResumeButton.Visibility = Visibility.Collapsed;
            PauseButton.Visibility = Visibility.Collapsed;
            UpdateLinkButton.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateProgressBar()
    {
        if (ProgressBarContainer.ActualWidth > 0 && _viewModel != null)
        {
            var progress = Math.Max(0, Math.Min(100, _viewModel.Progress));
            var newWidth = (progress / 100.0) * ProgressBarContainer.ActualWidth;
            ProgressBar.Width = Math.Max(0, newWidth);
        }
    }
    
    private void ProgressBarContainer_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateProgressBar();
    }

    private void DrawSpeedGraph()
    {
        SpeedGraphCanvas.Children.Clear();

        var speeds = _viewModel.SpeedHistory;
        if (speeds.Count < 2) return;

        var width = SpeedGraphCanvas.ActualWidth;
        var height = SpeedGraphCanvas.ActualHeight;
        if (width <= 0 || height <= 0) return;

        var maxSpeed = speeds.Count > 0 ? speeds.Max() : 1;
        if (maxSpeed <= 0) maxSpeed = 1;

        // Draw grid lines
        for (int i = 1; i < 4; i++)
        {
            var y = height * i / 4;
            var gridLine = new Line
            {
                X1 = 0, Y1 = y,
                X2 = width, Y2 = y,
                Stroke = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                StrokeThickness = 1
            };
            SpeedGraphCanvas.Children.Add(gridLine);
        }

        // Create path for speed line
        var pathGeometry = new PathGeometry();
        var pathFigure = new PathFigure();
        
        var pointSpacing = width / (speeds.Count - 1);
        
        for (int i = 0; i < speeds.Count; i++)
        {
            var x = i * pointSpacing;
            var y = height - (speeds[i] / maxSpeed * height * 0.85) - 5;
            
            if (i == 0)
                pathFigure.StartPoint = new Point(x, y);
            else
                pathFigure.Segments.Add(new LineSegment(new Point(x, y), true));
        }

        pathGeometry.Figures.Add(pathFigure);

        // Draw filled area
        var areaGeometry = pathGeometry.Clone();
        var areaFigure = areaGeometry.Figures[0];
        areaFigure.Segments.Add(new LineSegment(new Point(width, height), true));
        areaFigure.Segments.Add(new LineSegment(new Point(0, height), true));
        areaFigure.IsClosed = true;

        var areaPath = new System.Windows.Shapes.Path
        {
            Data = areaGeometry,
            Fill = new LinearGradientBrush(
                Color.FromArgb(80, 6, 182, 212),
                Color.FromArgb(10, 6, 182, 212),
                90)
        };
        SpeedGraphCanvas.Children.Add(areaPath);

        // Draw line
        var linePath = new System.Windows.Shapes.Path
        {
            Data = pathGeometry,
            Stroke = new SolidColorBrush(Color.FromRgb(6, 182, 212)),
            StrokeThickness = 2,
            StrokeLineJoin = PenLineJoin.Round
        };
        SpeedGraphCanvas.Children.Add(linePath);

        // Draw current speed dot
        if (speeds.Count > 0)
        {
            var lastX = (speeds.Count - 1) * pointSpacing;
            var lastY = height - (speeds[^1] / maxSpeed * height * 0.85) - 5;
            
            var dot = new Ellipse
            {
                Width = 8, Height = 8,
                Fill = new SolidColorBrush(Color.FromRgb(34, 197, 94)),
                Stroke = new SolidColorBrush(Colors.White),
                StrokeThickness = 2
            };
            Canvas.SetLeft(dot, lastX - 4);
            Canvas.SetTop(dot, lastY - 4);
            SpeedGraphCanvas.Children.Add(dot);
        }
    }

    private async void ResumeButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await App.DownloadManager.StartDownloadAsync(_viewModel.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to resume: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            App.DownloadManager.PauseDownload(_viewModel.Id);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to pause: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void CopyUrl_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_viewModel.Url);
        }
        catch { }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(_viewModel.FullPath);
        }
        catch { }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = _viewModel.FullPath;
            if (File.Exists(path))
            {
                // Select the file in explorer
                Process.Start("explorer.exe", $"/select,\"{path}\"");
            }
            else
            {
                // Open the folder
                var folder = System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                {
                    Process.Start("explorer.exe", folder);
                }
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to open folder: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            "Remove this download from the list?\n\nThe downloaded file will NOT be deleted.",
            "Remove Download",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        
        if (result == MessageBoxResult.Yes)
        {
            App.DownloadManager.RemoveDownload(_viewModel.Id, deleteFile: false);
            Close();
        }
    }

    private async void UpdateLinkButton_Click(object sender, RoutedEventArgs e)
    {
        var inputDialog = new UpdateLinkDialog(_viewModel.Url)
        {
            Owner = this
        };
        
        if (inputDialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(inputDialog.NewUrl))
        {
            var success = await App.DownloadManager.UpdateLinkAsync(_viewModel.Id, inputDialog.NewUrl);
            if (success)
            {
                _viewModel.Refresh();
                UpdateButtonStates();
                MessageBox.Show("Link updated successfully. You can now resume the download.", 
                    "Link Updated", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                MessageBox.Show("Failed to update link. The URL may be invalid or inaccessible.", 
                    "Update Failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
