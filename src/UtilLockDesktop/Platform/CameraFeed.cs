using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using UtilLock.Desktop.Core;

namespace UtilLock.Desktop.Platform;

internal enum CameraState
{
    /// <summary>Loading the pose detector.</summary>
    Loading,
    Ready,
    NoCamera,
    /// <summary>Windows does not let desktop apps use the camera.</summary>
    Denied,
    Busy,
    Error,
}

internal sealed record CameraStatus(CameraState State, string Label = "", int Cameras = 0, string Detail = "");

/// <summary>A card drawn over the picture: countdown or result.</summary>
internal sealed record CameraCard(string Title, string Text, string Big = "");

/// <summary>A live camera that says where the body is. Disposing it switches the camera off.</summary>
internal interface ICameraFeed : IDisposable
{
    UIElement View { get; }
    event Action<CameraStatus>? Status;
    event Action<PoseFrame>? Frame;
    Task StartAsync();
    void Show(bool highlight, CameraCard? card);
    void NextCamera();
}

/// <summary>
/// The camera and the pose detector run in a WebView2 page from the app's own "Camera" folder. The
/// page has no way out: every request is answered here from that folder and anything else is refused,
/// and the browser behind it cannot even resolve names. Pictures never leave the page.
/// </summary>
internal sealed class CameraFeed : ICameraFeed
{
    // ".invalid" never exists on the internet (RFC 2606).
    private const string Host = "camara.utillock.invalid", Origin = "https://" + Host;

    private const string Policy =
        "default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; connect-src 'self'; " +
        "media-src 'self' blob: mediastream:; img-src 'self'; frame-ancestors 'none'; form-action 'none'; base-uri 'none'";

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".css"] = "text/css",
        [".js"] = "text/javascript",
        [".mjs"] = "text/javascript",
        [".wasm"] = "application/wasm",
        [".task"] = "application/octet-stream",
    };

    private readonly string _folder = Path.Combine(AppContext.BaseDirectory, "Camera") + Path.DirectorySeparatorChar;
    private readonly string _dataFolder;
    private readonly string _browserArguments;
    private readonly WebView2 _view = new() { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x05, 0x06, 0x0E) };
    private bool _disposed;

    /// <param name="dataFolder">Where the embedded browser keeps its own files.</param>
    /// <param name="extraArguments">For tests: a pretend camera.</param>
    public CameraFeed(string? dataFolder = null, string extraArguments = "")
    {
        _dataFolder = dataFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "UtilLockDesktop", "WebView2");
        _browserArguments = ("--host-resolver-rules=\"MAP * ~NOTFOUND\" --disable-background-networking " +
            // Keep counting if another window covers this one.
            "--disable-background-timer-throttling --disable-renderer-backgrounding " +
            "--disable-backgrounding-occluded-windows " +
            // Capturing straight into graphics memory crashed the browser's video process (access
            // violation) with WebView2 159. The detector still runs on the graphics card.
            "--disable-features=CalculateNativeWinOcclusion,MojoVideoCaptureGpuMemoryBuffer,MediaFoundationD3D11VideoCapture " +
            extraArguments).Trim();
    }

    public UIElement View => _view;
    public event Action<CameraStatus>? Status;
    public event Action<PoseFrame>? Frame;

    /// <summary>For the self test.</summary>
    internal CoreWebView2? Core => _disposed ? null : _view.CoreWebView2;

    public async Task StartAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, _dataFolder, new CoreWebView2EnvironmentOptions
            {
                AdditionalBrowserArguments = _browserArguments,
                // A crash report could carry a camera frame.
                IsCustomCrashReportingEnabled = true,
            });
            var controller = environment.CreateCoreWebView2ControllerOptions();
            controller.IsInPrivateModeEnabled = true;
            await _view.EnsureCoreWebView2Async(environment, controller);
            if (_disposed) return;

            var core = _view.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.IsZoomControlEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsReputationCheckingRequired = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (_, e) => e.Response = Answer(environment, e.Request.Uri);
            core.NavigationStarting += (_, e) => e.Cancel = !IsOurs(e.Uri);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) =>
            {
                e.State = e.PermissionKind == CoreWebView2PermissionKind.Camera && IsOurs(e.Uri)
                    ? CoreWebView2PermissionState.Allow
                    : CoreWebView2PermissionState.Deny;
                e.SavesInProfile = false;
            };
            core.WebMessageReceived += (_, e) =>
            {
                if (IsOurs(e.Source)) Receive(e.WebMessageAsJson);
            };
            core.ProcessFailed += (_, e) =>
            {
                // Helper processes (video, graphics) are restarted by WebView2; only these two end the page.
                if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.BrowserProcessExited
                    or CoreWebView2ProcessFailedKind.RenderProcessExited)
                    Status?.Invoke(new(CameraState.Error,
                        Detail: $"{e.ProcessFailedKind} {e.Reason} {e.ExitCode}"));
            };
            core.Navigate(Origin + "/index.html");
        }
        // No WebView2 on this computer, or it could not start: the screen says so and the alarm goes on.
        catch (Exception ex)
        {
            if (!_disposed) Status?.Invoke(new(CameraState.Error, Detail: ex.Message));
        }
    }

    public void Show(bool highlight, CameraCard? card) => Post(new
    {
        type = "hud",
        highlight,
        overlay = card is null ? null : new { title = card.Title, text = card.Text, big = card.Big },
    });

    public void NextCamera() => Post(new { type = "nextCamera" });

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _view.Dispose();
    }

    private void Post(object message)
    {
        if (!_disposed) _view.CoreWebView2?.PostWebMessageAsJson(JsonSerializer.Serialize(message));
    }

    private static bool IsOurs(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.Scheme == "https" && parsed.Host == Host;

    private CoreWebView2WebResourceResponse Answer(CoreWebView2Environment environment, string uri)
    {
        if (!IsOurs(uri)) return environment.CreateWebResourceResponse(null, 403, "Forbidden", "");
        var relative = Uri.UnescapeDataString(new Uri(uri).AbsolutePath).TrimStart('/');
        var path = Path.GetFullPath(Path.Combine(_folder, relative));
        if (!path.StartsWith(_folder, StringComparison.OrdinalIgnoreCase)
            || !Types.TryGetValue(Path.GetExtension(path), out var type) || !File.Exists(path))
            return environment.CreateWebResourceResponse(null, 404, "Not Found", "");
        return environment.CreateWebResourceResponse(File.OpenRead(path), 200, "OK",
            $"Content-Type: {type}\r\nContent-Security-Policy: {Policy}\r\nX-Content-Type-Options: nosniff");
    }

    private void Receive(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var message = document.RootElement;
            switch (message.GetProperty("type").GetString())
            {
                case "frame":
                    if (PoseFrame.Parse(message) is { } frame) Frame?.Invoke(frame);
                    break;
                case "status":
                    if (Enum.TryParse<CameraState>(message.GetProperty("state").GetString(), ignoreCase: true, out var state))
                        Status?.Invoke(new(state,
                            message.GetProperty("label").GetString() ?? "",
                            message.GetProperty("cameras").GetInt32(),
                            message.GetProperty("detail").GetString() ?? ""));
                    break;
            }
        }
        // A message that is not what the page sends is ignored: seeing nobody rings the alarm.
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException) { }
    }
}
