using System.IO;
using System.Text.Json;

namespace Xydra.Services;

public class SettingsService
{
    private readonly string _settingsPath;
    private Settings _settings;

    public string DefaultSavePath
    {
        get => _settings.DefaultSavePath;
        set { _settings.DefaultSavePath = value; Save(); }
    }

    public int DefaultConnections
    {
        get => _settings.DefaultConnections;
        set { _settings.DefaultConnections = value; Save(); }
    }

    public bool MinimizeToTray
    {
        get => _settings.MinimizeToTray;
        set { _settings.MinimizeToTray = value; Save(); }
    }

    public bool StartMinimized
    {
        get => _settings.StartMinimized;
        set { _settings.StartMinimized = value; Save(); }
    }

    public bool StartWithWindows
    {
        get => _settings.StartWithWindows;
        set { _settings.StartWithWindows = value; UpdateStartup(); Save(); }
    }

    public AppTheme Theme
    {
        get => _settings.Theme;
        set 
        { 
            _settings.Theme = value; 
            Save();
            ThemeService.Instance.CurrentTheme = value;
        }
    }

    public bool AutoStartBrowserDownloads
    {
        get => _settings.AutoStartBrowserDownloads;
        set { _settings.AutoStartBrowserDownloads = value; Save(); }
    }

    public List<string> RecentLocations => _settings.RecentLocations;

    public SettingsService(string dataPath)
    {
        _settingsPath = Path.Combine(dataPath, "settings.json");
        _settings = Load();
    }

    public void AddRecentLocation(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        
        _settings.RecentLocations.Remove(path);
        _settings.RecentLocations.Insert(0, path);
        
        if (_settings.RecentLocations.Count > 10)
            _settings.RecentLocations.RemoveAt(_settings.RecentLocations.Count - 1);
        
        Save();
    }

    private Settings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                return JsonSerializer.Deserialize<Settings>(json) ?? new Settings();
            }
        }
        catch { }
        
        return new Settings();
    }

    private void Save()
    {
        try
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            var json = JsonSerializer.Serialize(_settings, options);
            File.WriteAllText(_settingsPath, json);
        }
        catch { }
    }

    private void UpdateStartup()
    {
        try
        {
            var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
            
            if (key != null)
            {
                if (_settings.StartWithWindows)
                {
                    var exePath = Environment.ProcessPath;
                    if (exePath != null)
                        key.SetValue("Xydra Manager", $"\"{exePath}\" --minimized");
                }
                else
                {
                    key.DeleteValue("Xydra Manager", false);
                }
            }
        }
        catch { }
    }

    private class Settings
    {
        public string DefaultSavePath { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        public int DefaultConnections { get; set; } = 8;
        public bool MinimizeToTray { get; set; } = true;
        public bool StartMinimized { get; set; } = false;
        public bool StartWithWindows { get; set; } = false;
        public bool AutoStartBrowserDownloads { get; set; } = true; // Auto-start browser downloads like IDM
        public AppTheme Theme { get; set; } = AppTheme.System;
        public List<string> RecentLocations { get; set; } = new();
    }
}
