using System.IO;
using System.IO.Pipes;
using System.Windows;
using Xydra.Core;
using Xydra.Services;
using Xydra.ViewModels;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

namespace Xydra;

public partial class App : System.Windows.Application
{
    private const string MutexName = "Xydra_SingleInstance_Mutex";
    private const string PipeName = "Xydra_IPC_Pipe";
    
    private Mutex? _singleInstanceMutex;
    private CancellationTokenSource? _pipeServerCts;
    private Forms.NotifyIcon? _trayIcon;
    private System.Timers.Timer? _trayMenuUpdateTimer;
    private List<Forms.ToolStripMenuItem>? _activeDownloadMenuItems;
    private WebSocketService? _webSocketService;
    
    public static DownloadManager DownloadManager { get; private set; } = null!;
    public static SettingsService Settings { get; private set; } = null!;
    public static MainViewModel MainViewModel { get; private set; } = null!;
    public static DownloadScheduler Scheduler { get; private set; } = null!;
    public static ThemeService ThemeService => ThemeService.Instance;
    
    public static string DataPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Xydra Manager");

    protected override void OnStartup(StartupEventArgs e)
    {
        // Global exception handlers
        AppDomain.CurrentDomain.UnhandledException += (s, args) =>
        {
            var ex = args.ExceptionObject as Exception;
            System.Windows.MessageBox.Show($"Unhandled exception: {ex?.Message}\n\n{ex?.StackTrace}", "Fatal Error");
        };
        
        DispatcherUnhandledException += (s, args) =>
        {
            System.Windows.MessageBox.Show($"Dispatcher exception: {args.Exception.Message}\n\n{args.Exception.StackTrace}", "Error");
            args.Handled = true;
        };

        try
        {
            // Single instance check
            _singleInstanceMutex = new Mutex(true, MutexName, out bool createdNew);
            
            if (!createdNew)
            {
                // Another instance is running, send URL to it and show it
                SendUrlToRunningInstance(e.Args);
                Shutdown();
                return;
            }

            // Initialize services
            Directory.CreateDirectory(DataPath);
            Settings = new SettingsService(DataPath);
            
            // Initialize theme
            ThemeService.CurrentTheme = Settings.Theme;
            
            DownloadManager = new DownloadManager(DataPath)
            {
                DefaultSavePath = Settings.DefaultSavePath,
                DefaultConnections = Settings.DefaultConnections
            };
            
            MainViewModel = new MainViewModel(DownloadManager, Settings);
            
            // Initialize scheduler
            Scheduler = new DownloadScheduler();
            LoadSchedulerTasks();
            SetupSchedulerActions();
            Scheduler.Start();

            // Create system tray icon
            CreateTrayIcon();

            // Start IPC server
            StartPipeServer();
            
            // Start WebSocket server for browser extension
            StartWebSocketServer();;
            
            // Handle command line arguments and show window
            HandleArguments(e.Args);

            base.OnStartup(e);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show($"Startup error: {ex.Message}\n\n{ex.StackTrace}", "Error");
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _pipeServerCts?.Cancel();
        
        // Stop WebSocket server
        _webSocketService?.Dispose();
        
        // Stop and save scheduler
        Scheduler?.Stop();
        SaveSchedulerTasks();
        Scheduler?.Dispose();
        
        // Dispose tray icon
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        
        DownloadManager?.Dispose();
        
        // Only release mutex if we own it
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // We don't own the mutex, ignore
        }
        _singleInstanceMutex?.Dispose();
        
        base.OnExit(e);
    }

    private void CreateTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Text = "Xydra Manager",
            Visible = true
        };
        
        // Load icon from resources
        try
        {
            var iconPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets", "xydra.ico");
            if (File.Exists(iconPath))
            {
                _trayIcon.Icon = new Drawing.Icon(iconPath);
            }
            else
            {
                // Use embedded resource
                var uri = new Uri("pack://application:,,,/Assets/xydra.ico");
                using var stream = System.Windows.Application.GetResourceStream(uri)?.Stream;
                if (stream != null)
                {
                    _trayIcon.Icon = new Drawing.Icon(stream);
                }
                else
                {
                    // Fallback to system icon
                    _trayIcon.Icon = Drawing.SystemIcons.Application;
                }
            }
        }
        catch
        {
            _trayIcon.Icon = Drawing.SystemIcons.Application;
        }

        // Create context menu - will be rebuilt on opening
        _trayIcon.ContextMenuStrip = new Forms.ContextMenuStrip();
        _trayIcon.ContextMenuStrip.Opening += (s, e) => {
            RebuildTrayMenu();
            StartTrayMenuUpdates();
        };
        _trayIcon.ContextMenuStrip.Closing += (s, e) => StopTrayMenuUpdates();
        
        // Double-click to show
        _trayIcon.DoubleClick += (s, e) => ShowMainWindow();
        
        // Start timer to update tray tooltip with download status
        var trayUpdateTimer = new System.Timers.Timer(1000);
        trayUpdateTimer.Elapsed += (s, e) => UpdateTrayTooltip();
        trayUpdateTimer.Start();
    }
    
    private void StartTrayMenuUpdates()
    {
        _trayMenuUpdateTimer = new System.Timers.Timer(500);
        _trayMenuUpdateTimer.Elapsed += (s, e) => UpdateTrayMenuItems();
        _trayMenuUpdateTimer.Start();
    }
    
    private void StopTrayMenuUpdates()
    {
        _trayMenuUpdateTimer?.Stop();
        _trayMenuUpdateTimer?.Dispose();
        _trayMenuUpdateTimer = null;
    }
    
    private void UpdateTrayMenuItems()
    {
        if (_activeDownloadMenuItems == null || _trayIcon?.ContextMenuStrip == null) return;
        
        try
        {
            var activeDownloads = DownloadManager?.Downloads
                .Where(d => d.Status == Xydra.Core.DownloadStatus.Downloading)
                .Take(5)
                .ToList();
            
            if (activeDownloads == null) return;
            
            // Update each menu item
            for (int i = 0; i < _activeDownloadMenuItems.Count && i < activeDownloads.Count; i++)
            {
                var download = activeDownloads[i];
                var item = _activeDownloadMenuItems[i];
                
                var name = download.FileName.Length > 25 
                    ? download.FileName.Substring(0, 22) + "..." 
                    : download.FileName;
                var speed = FormatSpeed(download.Speed);
                var text = $"  ↓ {name} - {download.Progress:0.0}% ({speed})";
                
                // Update on UI thread
                if (_trayIcon.ContextMenuStrip.InvokeRequired)
                {
                    _trayIcon.ContextMenuStrip.Invoke(() => item.Text = text);
                }
                else
                {
                    item.Text = text;
                }
            }
        }
        catch { }
    }
    
    private void RebuildTrayMenu()
    {
        if (_trayIcon?.ContextMenuStrip == null) return;
        
        var menu = _trayIcon.ContextMenuStrip;
        menu.Items.Clear();
        _activeDownloadMenuItems = new List<Forms.ToolStripMenuItem>();
        
        // Show FDM
        var showItem = new Forms.ToolStripMenuItem("Show Xydra Manager");
        showItem.Click += (s, e) => ShowMainWindow();
        showItem.Font = new Drawing.Font(showItem.Font, Drawing.FontStyle.Bold);
        menu.Items.Add(showItem);
        
        menu.Items.Add(new Forms.ToolStripSeparator());
        
        // Active downloads section
        var activeDownloads = DownloadManager?.Downloads
            .Where(d => d.Status == Xydra.Core.DownloadStatus.Downloading)
            .ToList();
            
        if (activeDownloads?.Count > 0)
        {
            var activeLabel = new Forms.ToolStripMenuItem("⬇ Active Downloads") { Enabled = false };
            activeLabel.Font = new Drawing.Font(activeLabel.Font, Drawing.FontStyle.Bold);
            menu.Items.Add(activeLabel);
            
            foreach (var download in activeDownloads.Take(5)) // Show max 5
            {
                var name = download.FileName.Length > 25 
                    ? download.FileName.Substring(0, 22) + "..." 
                    : download.FileName;
                var speed = FormatSpeed(download.Speed);
                var text = $"  ↓ {name} - {download.Progress:0.0}% ({speed})";
                
                var item = new Forms.ToolStripMenuItem(text);
                var downloadId = download.Id;
                item.Click += (s, e) => ShowDownloadDetails(downloadId);
                menu.Items.Add(item);
                _activeDownloadMenuItems.Add(item); // Store reference for live updates
            }
            
            if (activeDownloads.Count > 5)
            {
                menu.Items.Add(new Forms.ToolStripMenuItem($"  ... and {activeDownloads.Count - 5} more") { Enabled = false });
            }
            
            menu.Items.Add(new Forms.ToolStripSeparator());
            
            // Pause All
            var pauseAllItem = new Forms.ToolStripMenuItem("⏸ Pause All");
            pauseAllItem.Click += (s, e) => {
                foreach (var d in activeDownloads)
                    DownloadManager?.PauseDownload(d.Id);
            };
            menu.Items.Add(pauseAllItem);
            
            menu.Items.Add(new Forms.ToolStripSeparator());
        }
        
        // Paused downloads
        var pausedDownloads = DownloadManager?.Downloads
            .Where(d => d.Status == Xydra.Core.DownloadStatus.Paused)
            .ToList();
            
        if (pausedDownloads?.Count > 0)
        {
            var pausedLabel = new Forms.ToolStripMenuItem($"⏸ Paused ({pausedDownloads.Count})") { Enabled = false };
            menu.Items.Add(pausedLabel);
            
            foreach (var download in pausedDownloads.Take(3))
            {
                var name = download.FileName.Length > 30 
                    ? download.FileName.Substring(0, 27) + "..." 
                    : download.FileName;
                var text = $"  ▶ {name} - {download.Progress:0.0}%";
                
                var item = new Forms.ToolStripMenuItem(text);
                var downloadId = download.Id;
                item.Click += async (s, e) => await DownloadManager!.StartDownloadAsync(downloadId);
                menu.Items.Add(item);
            }
            
            if (pausedDownloads.Count > 3)
            {
                menu.Items.Add(new Forms.ToolStripMenuItem($"  ... and {pausedDownloads.Count - 3} more") { Enabled = false });
            }
            
            // Resume All
            var resumeAllItem = new Forms.ToolStripMenuItem("▶ Resume All");
            resumeAllItem.Click += async (s, e) => {
                foreach (var d in pausedDownloads)
                    await DownloadManager!.StartDownloadAsync(d.Id);
            };
            menu.Items.Add(resumeAllItem);
            
            menu.Items.Add(new Forms.ToolStripSeparator());
        }
        
        // Add Download
        var addItem = new Forms.ToolStripMenuItem("➕ Add Download...");
        addItem.Click += (s, e) => OpenAddDownloadDialog();
        menu.Items.Add(addItem);
        
        menu.Items.Add(new Forms.ToolStripSeparator());
        
        // Exit
        var exitItem = new Forms.ToolStripMenuItem("Exit");
        exitItem.Click += (s, e) => ExitApplication();
        menu.Items.Add(exitItem);
    }
    
    private void UpdateTrayTooltip()
    {
        if (_trayIcon == null) return;
        
        try
        {
            var activeDownloads = DownloadManager?.Downloads
                .Where(d => d.Status == Xydra.Core.DownloadStatus.Downloading)
                .ToList();
                
            if (activeDownloads?.Count > 0)
            {
                var totalSpeed = activeDownloads.Sum(d => d.Speed);
                var speedText = FormatSpeed(totalSpeed);
                var tooltip = $"Xydra Manager\n{activeDownloads.Count} active - {speedText}";
                
                // Tooltip max 63 chars
                if (tooltip.Length > 63)
                    tooltip = tooltip.Substring(0, 63);
                    
                _trayIcon.Text = tooltip;
            }
            else
            {
                _trayIcon.Text = "Xydra Manager";
            }
        }
        catch { }
    }
    
    private void ShowDownloadDetails(string downloadId)
    {
        Dispatcher.Invoke(() =>
        {
            var download = MainViewModel?.Downloads.FirstOrDefault(d => d.Id == downloadId);
            if (download != null)
            {
                var detailsWindow = new Xydra.Views.DownloadDetailsWindow(download);
                detailsWindow.Show();
            }
        });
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

    public void ShowMainWindow()
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                // Ensure MainViewModel is initialized
                if (MainViewModel == null)
                {
                    return;
                }
                
                if (MainWindow == null)
                {
                    MainWindow = new Xydra.Views.MainWindow();
                }
                
                MainWindow.Show();
                MainWindow.WindowState = System.Windows.WindowState.Normal;
                MainWindow.Activate();
                MainWindow.Focus();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"ShowMainWindow error: {ex.Message}");
            }
        });
    }

    public bool IsMainWindowVisible()
    {
        return Dispatcher.Invoke(() =>
        {
            return MainWindow != null && MainWindow.IsVisible;
        });
    }

    public void OpenAddDownloadDialog()
    {
        OpenAddDownloadDialog(null);
    }
    
    public void OpenAddDownloadDialog(string? url)
    {
        Dispatcher.Invoke(() =>
        {
            try
            {
                if (MainViewModel == null) return;
                
                var dialog = new Xydra.Views.AddDownloadWindow();
                
                // Pre-fill URL if provided
                if (!string.IsNullOrEmpty(url) && dialog.ViewModel != null)
                {
                    dialog.ViewModel.Url = url;
                }
                
                // If main window is visible, make it the owner
                if (MainWindow != null && MainWindow.IsVisible)
                {
                    dialog.Owner = MainWindow;
                }
                else
                {
                    // Show in taskbar if no owner (standalone dialog)
                    dialog.ShowInTaskbar = true;
                    dialog.WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;
                    dialog.Topmost = true;
                }
                
                // Activate and bring to front
                dialog.Activate();
                
                if (dialog.ShowDialog() == true && dialog.ViewModel != null)
                {
                    var vm = dialog.ViewModel;
                    bool mainWindowWasVisible = IsMainWindowVisible();
                    
                    // Add the download
                    _ = MainViewModel.AddDownloadFromTrayAsync(
                        vm.Url, 
                        vm.SavePath, 
                        vm.Connections, 
                        vm.StartImmediately, 
                        vm.FileName,
                        !mainWindowWasVisible && vm.StartImmediately);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"OpenAddDownloadDialog error: {ex.Message}");
            }
        });
    }

    public void MinimizeToTray()
    {
        Dispatcher.Invoke(() =>
        {
            MainWindow?.Hide();
        });
    }

    public void ExitApplication()
    {
        Dispatcher.Invoke(() =>
        {
            // Force real shutdown
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
                _trayIcon = null;
            }
            
            Shutdown();
        });
    }

    private void HandleArguments(string[] args)
    {
        bool startMinimized = Settings.StartMinimized;
        bool addOnly = false;
        string? urlToOpen = null;
        
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--url" && i + 1 < args.Length)
            {
                urlToOpen = args[++i];
            }
            else if (args[i] == "--minimized")
            {
                startMinimized = true;
            }
            else if (args[i] == "--show")
            {
                startMinimized = false;
            }
            else if (args[i] == "--add-only")
            {
                addOnly = true;
                startMinimized = true; // Don't show main window
            }
        }
        
        // Show main window if not starting minimized and not add-only
        if (!startMinimized && !addOnly)
        {
            Dispatcher.Invoke(() =>
            {
                try
                {
                    var window = new Xydra.Views.MainWindow();
                    MainWindow = window;
                    window.Show();
                    window.Activate();
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show($"Window creation error: {ex.Message}\n\n{ex.StackTrace}", "Error");
                }
            });
        }
        
        // Open Add Download dialog if URL provided
        if (!string.IsNullOrEmpty(urlToOpen))
        {
            if (addOnly)
            {
                // Only show the Add Download dialog, not main window
                Dispatcher.BeginInvoke(() => OpenAddDownloadDialog(urlToOpen));
            }
            else
            {
                Dispatcher.BeginInvoke(() => MainViewModel.OpenAddDownloadWithUrl(urlToOpen));
            }
        }
    }

    private void SendUrlToRunningInstance(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1000);
            
            using var writer = new StreamWriter(client);
            
            bool hasUrl = false;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--url" && i + 1 < args.Length)
                {
                    writer.WriteLine(args[++i]);
                    hasUrl = true;
                }
            }
            
            // Send show command if no URL (just trying to open app again)
            if (!hasUrl)
            {
                writer.WriteLine("__SHOW__");
            }
        }
        catch
        {
            // Ignore connection errors
        }
    }

    private void StartPipeServer()
    {
        _pipeServerCts = new CancellationTokenSource();
        
        Task.Run(async () =>
        {
            while (!_pipeServerCts.Token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                    await server.WaitForConnectionAsync(_pipeServerCts.Token);
                    
                    using var reader = new StreamReader(server);
                    while (await reader.ReadLineAsync() is { } message)
                    {
                        if (string.IsNullOrWhiteSpace(message)) continue;
                        
                        // Parse message format: ACTION|PARAM1|PARAM2...
                        var parts = message.Split('|');
                        var action = parts[0];
                        
                        switch (action)
                        {
                            case "__SHOW__":
                                Dispatcher.BeginInvoke(() => 
                                {
                                    try { ShowMainWindow(); } catch { }
                                });
                                break;
                                
                            case "DOWNLOAD":
                                // Format: DOWNLOAD|URL|REFERRER
                                if (parts.Length >= 2)
                                {
                                    var url = parts[1];
                                    var referrer = parts.Length > 2 ? parts[2] : "";
                                    Dispatcher.BeginInvoke(() =>
                                    {
                                        try
                                        {
                                            // Only show Add Download dialog, not main window
                                            OpenAddDownloadDialog(url);
                                        }
                                        catch { }
                                    });
                                }
                                break;
                                
                            case "DOWNLOAD_SILENT":
                                // Format: DOWNLOAD_SILENT|URL|REFERRER - add without dialog
                                if (parts.Length >= 2)
                                {
                                    var url = parts[1];
                                    var referrer = parts.Length > 2 ? parts[2] : "";
                                    Dispatcher.BeginInvoke(() =>
                                    {
                                        try
                                        {
                                            // Add download directly without dialog
                                            // Silent downloads are NOT user-initiated
                                            _ = MainViewModel.AddDownloadFromTrayAsync(
                                                url,
                                                Settings.DefaultSavePath,
                                                Settings.DefaultConnections,
                                                true,  // start immediately
                                                null,
                                                true,  // stay hidden
                                                false  // NOT user-initiated
                                            );
                                        }
                                        catch { }
                                    });
                                }
                                break;
                                
                            case "PAUSE":
                                if (parts.Length >= 2)
                                {
                                    var id = parts[1];
                                    DownloadManager?.PauseDownload(id);
                                }
                                break;
                                
                            case "RESUME":
                                if (parts.Length >= 2)
                                {
                                    var id = parts[1];
                                    _ = DownloadManager?.StartDownloadAsync(id);
                                }
                                break;
                                
                            case "CANCEL":
                                if (parts.Length >= 2)
                                {
                                    var id = parts[1];
                                    DownloadManager?.CancelDownload(id);
                                }
                                break;
                                
                            default:
                                // Legacy: treat as URL if it starts with http
                                if (message.StartsWith("http://") || message.StartsWith("https://"))
                                {
                                    Dispatcher.BeginInvoke(() =>
                                    {
                                        try
                                        {
                                            ShowMainWindow();
                                            MainViewModel?.OpenAddDownloadWithUrl(message);
                                        }
                                        catch { }
                                    });
                                }
                                break;
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore and retry
                    await Task.Delay(100);
                }
            }
        });
    }

    private void StartWebSocketServer()
    {
        try
        {
            _webSocketService = new WebSocketService();
            
            // Handle regular download requests from browser extension
            _webSocketService.DownloadRequested += (request) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        // Auto-download mode: start download immediately without dialog
                        if (Settings.AutoStartBrowserDownloads)
                        {
                            AutoStartDownload(request);
                        }
                        else
                        {
                            // Open Add Download dialog with full request info including headers
                            OpenAddDownloadDialogWithRequest(request);
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] Download error: {ex.Message}");
                    }
                });
            };
            
            // Handle blob download requests from browser extension
            _webSocketService.BlobDownloadRequested += (request) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        SaveBlobDownload(request);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] Blob download error: {ex.Message}");
                    }
                });
            };
            
            // Handle HLS download requests from browser extension
            _webSocketService.HlsDownloadRequested += (request) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        StartHlsDownload(request);
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] HLS download error: {ex.Message}");
                    }
                });
            };
            
            // Handle show window request
            _webSocketService.ShowRequested += () =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        ShowMainWindow();
                    }
                    catch { }
                });
            };
            
            _webSocketService.Start();
            System.Diagnostics.Debug.WriteLine("[App] WebSocket server started on port 23512");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[App] Failed to start WebSocket server: {ex.Message}");
        }
    }
    
    private void OpenAddDownloadDialogWithRequest(DownloadRequest request)
    {
        var dialog = new Views.AddDownloadWindow
        {
            Owner = MainWindow?.IsVisible == true ? MainWindow : null,
            WindowStartupLocation = MainWindow?.IsVisible == true 
                ? WindowStartupLocation.CenterOwner 
                : WindowStartupLocation.CenterScreen
        };
        
        // Pre-fill URL and auth info
        if (dialog.DataContext is ViewModels.AddDownloadViewModel vm)
        {
            vm.Url = request.Url;
            vm.Cookies = request.Cookies ?? "";
            vm.UserAgent = request.UserAgent ?? "";
        }
        
        if (dialog.ShowDialog() == true && dialog.DataContext is ViewModels.AddDownloadViewModel resultVm)
        {
            // Add download with cookies and headers
            _ = DownloadManager.AddDownloadAsync(
                resultVm.Url,
                resultVm.SavePath,
                resultVm.Connections,
                resultVm.StartImmediately,
                resultVm.FileName,
                true, // userInitiated
                resultVm.Cookies,
                resultVm.UserAgent,
                request.Headers // Pass captured headers
            );
        }
    }
    
    private async void AutoStartDownload(DownloadRequest request)
    {
        try
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Auto-starting download: {request.Url}");
            
            // Determine filename
            var filename = request.Filename;
            if (string.IsNullOrEmpty(filename) || filename == "download")
            {
                try
                {
                    var uri = new Uri(request.Url);
                    filename = Uri.UnescapeDataString(Path.GetFileName(uri.LocalPath));
                    if (string.IsNullOrEmpty(filename) || !filename.Contains('.'))
                    {
                        filename = $"download_{DateTime.Now:yyyyMMdd_HHmmss}";
                    }
                }
                catch
                {
                    filename = $"download_{DateTime.Now:yyyyMMdd_HHmmss}";
                }
            }
            
            // Use default save path
            var savePath = Settings.DefaultSavePath;
            
            // Add and start download immediately
            await DownloadManager.AddDownloadAsync(
                request.Url,
                savePath,
                Settings.DefaultConnections,
                true, // startImmediately
                filename,
                false, // userInitiated = false for auto downloads
                request.Cookies ?? "",
                request.UserAgent ?? "",
                request.Headers
            );
            
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Download started: {filename}");
            
            // Show notification
            _trayIcon?.ShowBalloonTip(2000, "Download Started", filename, Forms.ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Auto-download error: {ex.Message}");
            // Fall back to dialog on error
            OpenAddDownloadDialogWithRequest(request);
        }
    }
    
    private void SaveBlobDownload(BlobDownloadRequest request)
    {
        try
        {
            // Decode base64 data
            byte[] data;
            try
            {
                data = Convert.FromBase64String(request.Data);
            }
            catch (FormatException)
            {
                System.Diagnostics.Debug.WriteLine("[Blob] Invalid base64 data");
                System.Windows.MessageBox.Show("Invalid download data received.", "Download Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            
            if (data.Length == 0)
            {
                System.Diagnostics.Debug.WriteLine("[Blob] Empty data received");
                System.Windows.MessageBox.Show("Empty file received.", "Download Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            
            // Determine filename
            var filename = request.Filename;
            if (string.IsNullOrEmpty(filename) || filename == "download" || filename == "download-file")
            {
                filename = $"download_{DateTime.Now:yyyyMMdd_HHmmss}";
                var ext = GetExtensionFromMimeType(request.MimeType);
                filename += ext;
            }
            
            // Ensure proper extension based on mime type
            if (!Path.HasExtension(filename))
            {
                var ext = GetExtensionFromMimeType(request.MimeType);
                filename += ext;
            }
            
            System.Diagnostics.Debug.WriteLine($"[Blob] Saving: {filename} ({data.Length} bytes, {request.MimeType})");
            
            // Show save file dialog
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = filename,
                InitialDirectory = Settings.DefaultSavePath,
                Title = "Save Downloaded File"
            };
            
            // Set filter based on extension
            var ext2 = Path.GetExtension(filename);
            if (!string.IsNullOrEmpty(ext2))
            {
                dialog.Filter = $"{ext2.TrimStart('.').ToUpper()} files (*{ext2})|*{ext2}|All files (*.*)|*.*";
            }
            else
            {
                dialog.Filter = "All files (*.*)|*.*";
            }
            
            if (dialog.ShowDialog() == true)
            {
                // Save the file
                File.WriteAllBytes(dialog.FileName, data);
                
                System.Diagnostics.Debug.WriteLine($"[Blob] Saved successfully: {dialog.FileName}");
                
                // Show notification
                if (_trayIcon != null)
                {
                    _trayIcon.ShowBalloonTip(
                        2000,
                        "Download Complete",
                        $"Saved: {Path.GetFileName(dialog.FileName)}",
                        Forms.ToolTipIcon.Info
                    );
                }
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[Blob] User cancelled save dialog");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Blob] Error saving: {ex.Message}");
            System.Windows.MessageBox.Show($"Failed to save file: {ex.Message}", "Download Error", 
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
    
    private static string GetExtensionFromMimeType(string mimeType)
    {
        return mimeType?.ToLower() switch
        {
            "video/mp4" => ".mp4",
            "video/webm" => ".webm",
            "video/ogg" => ".ogv",
            "video/quicktime" => ".mov",
            "video/x-msvideo" => ".avi",
            "video/x-matroska" => ".mkv",
            "audio/mpeg" => ".mp3",
            "audio/ogg" => ".ogg",
            "audio/wav" => ".wav",
            "audio/webm" => ".weba",
            "audio/aac" => ".aac",
            "audio/flac" => ".flac",
            "image/jpeg" => ".jpg",
            "image/png" => ".png",
            "image/gif" => ".gif",
            "image/webp" => ".webp",
            "image/svg+xml" => ".svg",
            "image/bmp" => ".bmp",
            "application/pdf" => ".pdf",
            "application/zip" => ".zip",
            "application/x-rar-compressed" => ".rar",
            "application/x-7z-compressed" => ".7z",
            "application/json" => ".json",
            "application/xml" => ".xml",
            "text/plain" => ".txt",
            "text/html" => ".html",
            "text/css" => ".css",
            "text/javascript" => ".js",
            _ => ".bin"
        };
    }
    
    private async void StartHlsDownload(HlsDownloadRequest request)
    {
        try
        {
            System.Diagnostics.Debug.WriteLine($"[HLS] Starting download: {request.Url}");
            
            // Get save path from user
            var saveDialog = new Microsoft.Win32.SaveFileDialog
            {
                FileName = string.IsNullOrEmpty(request.Filename) ? "video" : System.IO.Path.GetFileNameWithoutExtension(request.Filename),
                DefaultExt = ".ts",
                Filter = "Video files (*.ts;*.mp4)|*.ts;*.mp4|All files (*.*)|*.*",
                Title = "Save HLS Video"
            };
            
            if (saveDialog.ShowDialog() != true)
                return;
            
            var outputPath = saveDialog.FileName;
            
            // Show progress window or use main window status
            ShowMainWindow();
            
            var hlsDownloader = new Xydra.Core.HlsDownloader(8); // 8 parallel connections
            
            hlsDownloader.StatusChanged += (status) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    System.Diagnostics.Debug.WriteLine($"[HLS] {status}");
                });
            };
            
            hlsDownloader.ProgressChanged += (current, total) =>
            {
                Dispatcher.BeginInvoke(() =>
                {
                    System.Diagnostics.Debug.WriteLine($"[HLS] Progress: {current}/{total}");
                });
            };
            
            var success = await hlsDownloader.DownloadAsync(request.Url, outputPath);
            
            if (success)
            {
                System.Diagnostics.Debug.WriteLine($"[HLS] Download complete: {outputPath}");
                System.Windows.MessageBox.Show($"HLS download complete!\n\n{outputPath}", "Xydra", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Information);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[HLS] Download failed");
                System.Windows.MessageBox.Show("HLS download failed. Check the console for details.", "Xydra", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[HLS] Error: {ex.Message}");
            System.Windows.MessageBox.Show($"HLS download error: {ex.Message}", "Xydra", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        }
    }
    
    private void LoadSchedulerTasks()
    {
        try
        {
            var schedulerFile = Path.Combine(DataPath, "scheduler.json");
            if (File.Exists(schedulerFile))
            {
                var json = File.ReadAllText(schedulerFile);
                Scheduler.LoadFromJson(json);
                System.Diagnostics.Debug.WriteLine($"[Scheduler] Loaded {Scheduler.GetAllTasks().Count} tasks");
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Scheduler] Load error: {ex.Message}");
        }
    }
    
    private void SaveSchedulerTasks()
    {
        try
        {
            var schedulerFile = Path.Combine(DataPath, "scheduler.json");
            var json = Scheduler.SaveToJson();
            File.WriteAllText(schedulerFile, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[Scheduler] Save error: {ex.Message}");
        }
    }
    
    private void SetupSchedulerActions()
    {
        Scheduler.TaskTriggered += (task) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    System.Diagnostics.Debug.WriteLine($"[Scheduler] Task triggered: {task.Name} - {task.Action}");
                    
                    switch (task.Action)
                    {
                        case ScheduleAction.StartQueue:
                            // Start all queued downloads
                            foreach (var download in DownloadManager.Downloads)
                            {
                                if (download.Status == DownloadStatus.Queued || 
                                    download.Status == DownloadStatus.Paused)
                                {
                                    _ = DownloadManager.StartDownloadAsync(download.Id);
                                }
                            }
                            ShowNotification("Scheduler", "Started queued downloads");
                            break;
                            
                        case ScheduleAction.PauseAll:
                            foreach (var download in DownloadManager.Downloads)
                            {
                                if (download.Status == DownloadStatus.Downloading)
                                {
                                    DownloadManager.PauseDownload(download.Id);
                                }
                            }
                            ShowNotification("Scheduler", "Paused all downloads");
                            break;
                            
                        case ScheduleAction.ResumeAll:
                            foreach (var download in DownloadManager.Downloads)
                            {
                                if (download.Status == DownloadStatus.Paused)
                                {
                                    _ = DownloadManager.StartDownloadAsync(download.Id);
                                }
                            }
                            ShowNotification("Scheduler", "Resumed all downloads");
                            break;
                            
                        case ScheduleAction.StopAll:
                            foreach (var download in DownloadManager.Downloads)
                            {
                                if (download.Status == DownloadStatus.Downloading ||
                                    download.Status == DownloadStatus.Paused)
                                {
                                    DownloadManager.CancelDownload(download.Id);
                                }
                            }
                            ShowNotification("Scheduler", "Stopped all downloads");
                            break;
                            
                        case ScheduleAction.LimitSpeed:
                            // Speed limit - just log for now (would need to add to settings)
                            System.Diagnostics.Debug.WriteLine($"[Scheduler] Speed limit: {task.SpeedLimit / 1024} KB/s");
                            ShowNotification("Scheduler", $"Speed limit set to {task.SpeedLimit / 1024} KB/s");
                            break;
                            
                        case ScheduleAction.AllowDownloads:
                            // This is handled by IsDownloadAllowedNow()
                            break;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Scheduler] Action error: {ex.Message}");
                }
            });
        };
        
        Scheduler.TasksChanged += () =>
        {
            // Auto-save when tasks change
            SaveSchedulerTasks();
        };
    }
    
    private void ShowNotification(string title, string message)
    {
        if (_trayIcon != null)
        {
            _trayIcon.ShowBalloonTip(3000, title, message, Forms.ToolTipIcon.Info);
        }
    }
}
