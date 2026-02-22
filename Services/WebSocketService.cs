using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace Xydra.Services;

/// <summary>
/// WebSocket server for browser extension communication.
/// Listens on ws://127.0.0.1:23512
/// Supports regular URLs, blob/data URLs, and HLS streams
/// </summary>
public class WebSocketService : IDisposable
{
    private readonly HttpListener _listener;
    private readonly CancellationTokenSource _cts;
    private readonly List<WebSocket> _clients = new();
    private readonly object _lock = new();
    private Task? _listenerTask;
    private bool _disposed;

    public const int Port = 23512;
    public const string Url = "http://127.0.0.1:23512/";

    public event Action<DownloadRequest>? DownloadRequested;
    public event Action<HlsDownloadRequest>? HlsDownloadRequested;
    public event Action<BlobDownloadRequest>? BlobDownloadRequested;
    public event Action? ShowRequested;

    public bool IsRunning { get; private set; }

    public WebSocketService()
    {
        _listener = new HttpListener();
        _listener.Prefixes.Add(Url);
        _cts = new CancellationTokenSource();
    }

    public void Start()
    {
        if (IsRunning) return;

        try
        {
            _listener.Start();
            IsRunning = true;
            _listenerTask = AcceptConnectionsAsync(_cts.Token);
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Server started on port {Port}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Failed to start: {ex.Message}");
            IsRunning = false;
        }
    }

    public void Stop()
    {
        if (!IsRunning) return;

        try
        {
            _cts.Cancel();
            
            lock (_lock)
            {
                foreach (var client in _clients)
                {
                    try
                    {
                        client.CloseAsync(WebSocketCloseStatus.NormalClosure, "Server shutting down", CancellationToken.None).Wait(1000);
                    }
                    catch { }
                }
                _clients.Clear();
            }

            _listener.Stop();
            IsRunning = false;
            System.Diagnostics.Debug.WriteLine("[WebSocket] Server stopped");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Error stopping: {ex.Message}");
        }
    }

    private async Task AcceptConnectionsAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync();
                
                if (context.Request.IsWebSocketRequest)
                {
                    _ = HandleWebSocketAsync(context, ct);
                }
                else
                {
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = "application/json";
                    var response = Encoding.UTF8.GetBytes("{\"status\":\"ok\",\"app\":\"Xydra Manager\",\"hls\":true}");
                    await context.Response.OutputStream.WriteAsync(response, ct);
                    context.Response.Close();
                }
            }
            catch (HttpListenerException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[WebSocket] Accept error: {ex.Message}");
            }
        }
    }

    private async Task HandleWebSocketAsync(HttpListenerContext context, CancellationToken ct)
    {
        WebSocket? ws = null;
        
        try
        {
            var wsContext = await context.AcceptWebSocketAsync(null);
            ws = wsContext.WebSocket;
            
            lock (_lock)
            {
                _clients.Add(ws);
            }
            
            System.Diagnostics.Debug.WriteLine("[WebSocket] Client connected");

            var buffer = new byte[1024 * 1024];
            var messageBuilder = new List<byte>();
            
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
                
                if (result.MessageType == WebSocketMessageType.Text)
                {
                    messageBuilder.AddRange(buffer.Take(result.Count));
                    
                    if (result.EndOfMessage)
                    {
                        var message = Encoding.UTF8.GetString(messageBuilder.ToArray());
                        messageBuilder.Clear();
                        await ProcessMessageAsync(ws, message);
                    }
                }
            }
        }
        catch (WebSocketException ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Connection error: {ex.Message}");
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ws != null)
            {
                lock (_lock)
                {
                    _clients.Remove(ws);
                }
                
                if (ws.State == WebSocketState.Open)
                {
                    try
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
                    }
                    catch { }
                }
                
                ws.Dispose();
            }
            
            System.Diagnostics.Debug.WriteLine("[WebSocket] Client disconnected");
        }
    }

    private async Task ProcessMessageAsync(WebSocket ws, string message)
    {
        try
        {
            var logMessage = message.Length > 500 ? message.Substring(0, 500) + "..." : message;
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Received: {logMessage}");
            
            var doc = JsonDocument.Parse(message);
            var root = doc.RootElement;
            
            var action = root.GetProperty("action").GetString();
            
            switch (action)
            {
                case "ping":
                    await SendResponseAsync(ws, new { action = "pong", hls = true });
                    break;
                    
                case "download":
                    var url = root.TryGetProperty("url", out var urlProp) ? urlProp.GetString() ?? "" : "";
                    var isHLS = root.TryGetProperty("isHLS", out var hlsProp) && hlsProp.GetBoolean();
                    
                    // Auto-detect HLS
                    if (!isHLS && url.Contains(".m3u8"))
                    {
                        isHLS = true;
                    }
                    
                    if (isHLS)
                    {
                        // HLS download request
                        var hlsRequest = new HlsDownloadRequest
                        {
                            Url = url,
                            Filename = root.TryGetProperty("filename", out var hfn) ? hfn.GetString() ?? "" : "",
                            Referrer = root.TryGetProperty("referrer", out var hrf) ? hrf.GetString() ?? "" : ""
                        };
                        
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] HLS download request: {hlsRequest.Url}");
                        HlsDownloadRequested?.Invoke(hlsRequest);
                        await SendResponseAsync(ws, new { action = "hlsDownloadStarted", filename = hlsRequest.Filename });
                    }
                    else
                    {
                        // Regular download
                        var request = new DownloadRequest
                        {
                            Url = url,
                            Filename = root.TryGetProperty("filename", out var fn) ? fn.GetString() ?? "" : "",
                            Referrer = root.TryGetProperty("referrer", out var rf) ? rf.GetString() ?? "" : "",
                            FileSize = root.TryGetProperty("fileSize", out var fs) ? fs.GetInt64() : 0,
                            Mime = root.TryGetProperty("mime", out var mime) ? mime.GetString() ?? "" : "",
                            Cookies = root.TryGetProperty("cookies", out var cookies) ? cookies.GetString() ?? "" : "",
                            UserAgent = root.TryGetProperty("userAgent", out var ua) ? ua.GetString() ?? "" : ""
                        };
                        
                        if (root.TryGetProperty("headers", out var headersElement) && headersElement.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in headersElement.EnumerateObject())
                            {
                                request.Headers[prop.Name] = prop.Value.GetString() ?? "";
                            }
                        }
                        
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] Download request: {request.Url}");
                        DownloadRequested?.Invoke(request);
                        await SendResponseAsync(ws, new { action = "downloadStarted", filename = request.Filename });
                    }
                    break;
                    
                case "downloadBlob":
                    var blobRequest = new BlobDownloadRequest
                    {
                        Data = root.TryGetProperty("data", out var data) ? data.GetString() ?? "" : "",
                        Filename = root.TryGetProperty("filename", out var bfn) ? bfn.GetString() ?? "" : "",
                        MimeType = root.TryGetProperty("mimeType", out var mt) ? mt.GetString() ?? "" : "",
                        FileSize = root.TryGetProperty("fileSize", out var bfs) ? bfs.GetInt64() : 0,
                        Referrer = root.TryGetProperty("referrer", out var brf) ? brf.GetString() ?? "" : ""
                    };
                    
                    if (!string.IsNullOrEmpty(blobRequest.Data))
                    {
                        System.Diagnostics.Debug.WriteLine($"[WebSocket] Blob download request: {blobRequest.Filename}");
                        BlobDownloadRequested?.Invoke(blobRequest);
                        await SendResponseAsync(ws, new { action = "blobDownloadStarted", filename = blobRequest.Filename });
                    }
                    break;
                    
                case "show":
                    ShowRequested?.Invoke();
                    await SendResponseAsync(ws, new { action = "ok" });
                    break;
                    
                default:
                    await SendResponseAsync(ws, new { action = "error", message = $"Unknown action: {action}" });
                    break;
            }
        }
        catch (JsonException ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] JSON error: {ex.Message}");
            await SendResponseAsync(ws, new { action = "error", message = "Invalid JSON" });
        }
    }

    private async Task SendResponseAsync(WebSocket ws, object response)
    {
        if (ws.State != WebSocketState.Open) return;
        
        try
        {
            var json = JsonSerializer.Serialize(response);
            var bytes = Encoding.UTF8.GetBytes(json);
            await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[WebSocket] Send error: {ex.Message}");
        }
    }

    public async Task BroadcastAsync(object message)
    {
        List<WebSocket> clients;
        
        lock (_lock)
        {
            clients = _clients.Where(c => c.State == WebSocketState.Open).ToList();
        }
        
        var json = JsonSerializer.Serialize(message);
        var bytes = Encoding.UTF8.GetBytes(json);
        
        foreach (var client in clients)
        {
            try
            {
                await client.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch { }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        
        Stop();
        _cts.Dispose();
        _listener.Close();
    }
}

public class DownloadRequest
{
    public string Url { get; set; } = "";
    public string Filename { get; set; } = "";
    public string Referrer { get; set; } = "";
    public long FileSize { get; set; }
    public string Mime { get; set; } = "";
    public string Cookies { get; set; } = "";
    public string UserAgent { get; set; } = "";
    public Dictionary<string, string> Headers { get; set; } = new();
}

public class HlsDownloadRequest
{
    public string Url { get; set; } = "";
    public string Filename { get; set; } = "";
    public string Referrer { get; set; } = "";
}

public class BlobDownloadRequest
{
    public string Data { get; set; } = "";
    public string Filename { get; set; } = "";
    public string MimeType { get; set; } = "";
    public long FileSize { get; set; }
    public string Referrer { get; set; } = "";
}
