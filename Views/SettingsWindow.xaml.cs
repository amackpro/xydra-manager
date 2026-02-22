using System.Windows;
using System.Windows.Input;
using Xydra.Services;
using Microsoft.Win32;

namespace Xydra.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private string _savePath;

    public SettingsWindow(SettingsService settings)
    {
        InitializeComponent();
        _settings = settings;

        // Load current settings
        _savePath = _settings.DefaultSavePath;
        SavePathText.Text = _savePath;
        ConnectionsSlider.Value = _settings.DefaultConnections;
        MinimizeToTrayCheck.IsChecked = _settings.MinimizeToTray;
        StartMinimizedCheck.IsChecked = _settings.StartMinimized;
        StartWithWindowsCheck.IsChecked = _settings.StartWithWindows;
    }
    
    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void BrowseSavePath_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = "Select Default Download Location",
            InitialDirectory = _savePath
        };

        if (dialog.ShowDialog() == true)
        {
            _savePath = dialog.FolderName;
            SavePathText.Text = _savePath;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.DefaultSavePath = _savePath;
        _settings.DefaultConnections = (int)ConnectionsSlider.Value;
        _settings.MinimizeToTray = MinimizeToTrayCheck.IsChecked == true;
        _settings.StartMinimized = StartMinimizedCheck.IsChecked == true;
        _settings.StartWithWindows = StartWithWindowsCheck.IsChecked == true;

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
