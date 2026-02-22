using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;

namespace Xydra.Services;

public enum AppTheme
{
    System,
    Light,
    Dark
}

public class ThemeService
{
    private static ThemeService? _instance;
    public static ThemeService Instance => _instance ??= new ThemeService();

    public event Action<AppTheme>? ThemeChanged;

    private AppTheme _currentTheme = AppTheme.System;
    private bool _isSystemDark;

    public AppTheme CurrentTheme
    {
        get => _currentTheme;
        set
        {
            if (_currentTheme != value)
            {
                _currentTheme = value;
                ApplyTheme();
                ThemeChanged?.Invoke(value);
            }
        }
    }

    public bool IsDarkMode => _currentTheme == AppTheme.Dark || 
                              (_currentTheme == AppTheme.System && _isSystemDark);

    public ThemeService()
    {
        // Detect system theme
        _isSystemDark = IsSystemDarkTheme();
        
        // Listen for system theme changes
        SystemEvents.UserPreferenceChanged += OnSystemThemeChanged;
    }

    private void OnSystemThemeChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category == UserPreferenceCategory.General)
        {
            var wasDark = _isSystemDark;
            _isSystemDark = IsSystemDarkTheme();
            
            if (wasDark != _isSystemDark && _currentTheme == AppTheme.System)
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(ApplyTheme);
            }
        }
    }

    private static bool IsSystemDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int i && i == 0;
        }
        catch
        {
            return true; // Default to dark if can't detect
        }
    }

    public void ApplyTheme()
    {
        var app = System.Windows.Application.Current;
        if (app == null) return;

        var isDark = IsDarkMode;
        
        // Remove existing theme dictionaries
        var toRemove = app.Resources.MergedDictionaries
            .Where(d => d.Source?.ToString().Contains("Theme") == true)
            .ToList();
        
        foreach (var dict in toRemove)
        {
            app.Resources.MergedDictionaries.Remove(dict);
        }

        // Add new theme dictionary
        var themePath = isDark 
            ? "Resources/DarkTheme.xaml" 
            : "Resources/LightTheme.xaml";
        
        var themeDict = new ResourceDictionary
        {
            Source = new Uri(themePath, UriKind.Relative)
        };
        
        app.Resources.MergedDictionaries.Add(themeDict);

        // Update window chrome for all windows
        foreach (System.Windows.Window window in app.Windows)
        {
            UpdateWindowChrome(window, isDark);
        }
    }

    public void ApplyThemeToWindow(System.Windows.Window window)
    {
        UpdateWindowChrome(window, IsDarkMode);
    }

    private void UpdateWindowChrome(System.Windows.Window window, bool isDark)
    {
        try
        {
            // Use Windows 11 Mica/Dark mode API if available
            var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowDarkMode(hwnd, isDark);
            }
        }
        catch { }
    }

    #region Windows Dark Mode API

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_MICA_EFFECT = 1029;

    private static void SetWindowDarkMode(IntPtr hwnd, bool isDark)
    {
        try
        {
            int value = isDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        }
        catch { }
    }

    #endregion
}
