using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using CozyPortal.App.Interop;
using CozyPortal.App.Services;
using CozyPortal.Core.Models;
using Microsoft.Web.WebView2.Core;

namespace CozyPortal.App.Windows;

public partial class RoomWindow : Window
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly ShellThumbnailService _thumbnailService;
    private readonly WindowSwitcherService _windowSwitcher;
    private readonly Func<RoomStateSnapshot> _stateProvider;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _webReady;
    private RoomConfig? _lastConfig;

    public event Action<string, IReadOnlyList<string>>? FilesDroppedOnZone;
    public event Action<string>? OpenFileRequested;
    public event Action<string>? OpenFileNewInstanceRequested;
    public event Action<string>? OpenFolderRequested;
    public event Action<string>? TrashFileRequested;
    public event Action? OpenRecycleBinRequested;
    public event Action? CycleThemeRequested;
    public event Action? CycleTaskbarRequested;
    public event Action? OpenSettingsRequested;
    public event Action<string>? PowerActionRequested;
    public event Action? ToggleRainRequested;
    public event Action? TogglePomodoroRequested;
    public event Action? UndoRequested;
    public event Action? SummonWheelRequested;
    public event Action<string>? StickyNoteUpdated;
    public event Action<string, string>? StickyNoteAdded;
    public event Action<string, string?, string?>? StickyNoteEdited;
    public event Action<string>? StickyNoteDeleted;
    public event Action<Dictionary<string, BookshelfPlacement>>? BookshelfLayoutSaved;
    public event Action<IReadOnlyList<string>>? PinAppsRequested;
    public event Action<string>? BrowseToTargetRequested;
    public event Action<string, string>? CopyFileToZoneRequested;
    public event Action<string, string>? RemoveFileFromZoneRequested;
    public event Action<string>? UnpinAppRequested;
    public event Action<string>? DockAppClicked;
    public event Action<string>? DockAppNewWindowRequested;
    public event Action<long>? ActivateWindowRequested;
    public event Action? RequestInstalledApps;
    public event Action<Dictionary<string, NormalizedRect>>? HitboxesReported;

    public IntPtr NativeHandle => _hwnd;

    public RoomWindow(ShellThumbnailService thumbnailService, WindowSwitcherService windowSwitcher, Func<RoomStateSnapshot> stateProvider)
    {
        InitializeComponent();
        _thumbnailService = thumbnailService;
        _windowSwitcher = windowSwitcher;
        _stateProvider = stateProvider;
        PositionToScreen(coverTaskbar: false);
    }

    public void PositionToScreen(bool coverTaskbar)
    {
        if (coverTaskbar)
        {
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
        }
        else
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Left;
            Top = wa.Top;
            Width = wa.Width;
            Height = wa.Height;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // Hide from Alt+Tab / Taskbar and pin cleanly to bottom desktop Z-order
        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle = (exStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(exStyle));

        // Attach owner to Progman so Win+D (Show Desktop) never minimizes the Cozy Room!
        var progman = NativeMethods.FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWLP_HWNDPARENT, progman);
        }

        NativeMethods.SetWindowPos(
            _hwnd,
            NativeMethods.HWND_BOTTOM,
            0, 0, 0, 0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);

        var source = HwndSource.FromHwnd(_hwnd);
        source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<NativeMethods.WINDOWPOS>(lParam);
            pos.hwndInsertAfter = NativeMethods.HWND_BOTTOM;
            pos.flags &= ~NativeMethods.SWP_NOZORDER;
            Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
        }

        return IntPtr.Zero;
    }

    private async void RoomWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await InitializeWebViewAsync();
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CozyPortal",
                "WebView2");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateAsync(userDataFolder: userDataDir);
            await RoomWebView.EnsureCoreWebView2Async(env);

            var core = RoomWebView.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            var wwwroot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
            if (!Directory.Exists(wwwroot))
            {
                // Fallback during dotnet run from source tree
                var devRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "wwwroot"));
                if (Directory.Exists(devRoot)) wwwroot = devRoot;
            }

            core.SetVirtualHostNameToFolderMapping(
                "room.local",
                wwwroot,
                CoreWebView2HostResourceAccessKind.Allow);

            // Use a dedicated separate host (api.room.local) so SetVirtualHostNameToFolderMapping
            // NEVER bypasses WebResourceRequested for dynamic icons, thumbnails, and skins!
            core.AddWebResourceRequestedFilter("https://api.room.local/*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnWebMessageReceived;

            core.Navigate("https://room.local/index.html");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                $"Failed to initialize CozyPortal WebView2 Room:\n{ex.Message}",
                "CozyPortal",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var uri = new Uri(e.Request.Uri);
            if (uri.AbsolutePath.Equals("/api/thumb", StringComparison.OrdinalIgnoreCase) ||
                uri.AbsolutePath.Equals("/api/icon", StringComparison.OrdinalIgnoreCase))
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var filePath = query["path"];
                var isIcon = uri.AbsolutePath.Equals("/api/icon", StringComparison.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(filePath))
                {
                    // Ultra-fast synchronous path on memory cache hit (0ms)
                    var hit = isIcon
                        ? _thumbnailService.TryGetCachedAppIconPng(filePath, 64, out var cachedPng)
                        : _thumbnailService.TryGetCachedThumbnailPng(filePath, 180, out cachedPng);

                    if (hit && cachedPng is not null)
                    {
                        e.Response = RoomWebView.CoreWebView2.Environment.CreateWebResourceResponse(
                            new MemoryStream(cachedPng), 200, "OK", "Content-Type: image/png\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: max-age=600");
                        return;
                    }

                    // Non-blocking async extraction via WebView2 deferral -> ZERO UI-thread freeze!
                    var deferral = e.GetDeferral();
                    var env = RoomWebView.CoreWebView2.Environment;
                    _ = Task.Run(() =>
                    {
                        var png = isIcon
                            ? _thumbnailService.GetAppIconPng(filePath, 64)
                            : _thumbnailService.GetPngThumbnail(filePath, 180);

                        Dispatcher.BeginInvoke(() =>
                        {
                            try
                            {
                                e.Response = png is not null
                                    ? env.CreateWebResourceResponse(new MemoryStream(png), 200, "OK", "Content-Type: image/png\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: max-age=600")
                                    : env.CreateWebResourceResponse(null, 404, "Not Found", "");
                            }
                            finally
                            {
                                deferral.Complete();
                            }
                        });
                    });
                    return;
                }
                e.Response = RoomWebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            }
            else if (uri.AbsolutePath.Equals("/api/winthumb", StringComparison.OrdinalIgnoreCase))
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                if (long.TryParse(query["hwnd"], out var handleVal) && handleVal != 0)
                {
                    var deferral = e.GetDeferral();
                    var env = RoomWebView.CoreWebView2.Environment;
                    var hwnd = new IntPtr(handleVal);
                    _ = Task.Run(() =>
                    {
                        var png = _windowSwitcher.CaptureWindowThumbnailPng(hwnd, 240, 144);
                        Dispatcher.BeginInvoke(() =>
                        {
                            try
                            {
                                e.Response = png is not null
                                    ? env.CreateWebResourceResponse(new MemoryStream(png), 200, "OK", "Content-Type: image/png\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: no-store")
                                    : env.CreateWebResourceResponse(null, 404, "Not Found", "");
                            }
                            finally
                            {
                                deferral.Complete();
                            }
                        });
                    });
                    return;
                }
                e.Response = RoomWebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            }
            else if (uri.AbsolutePath.Equals("/api/skin", StringComparison.OrdinalIgnoreCase))
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                var skinId = query["id"];
                var file = query["file"];
                var wsRoot = _lastConfig?.WorkspaceRoot;
                if (!string.IsNullOrWhiteSpace(wsRoot) && !string.IsNullOrWhiteSpace(skinId) && !string.IsNullOrWhiteSpace(file))
                {
                    var skinsBase = Path.GetFullPath(Path.Combine(wsRoot, "custom_skins", skinId));
                    var target = Path.GetFullPath(Path.Combine(skinsBase, file));
                    if (target.StartsWith(skinsBase, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                    {
                        var bytes = File.ReadAllBytes(target);
                        var ext = Path.GetExtension(target).ToLowerInvariant();
                        var mime = ext switch
                        {
                            ".svg" => "image/svg+xml",
                            ".jpg" or ".jpeg" => "image/jpeg",
                            ".webp" => "image/webp",
                            _ => "image/png"
                        };
                        e.Response = RoomWebView.CoreWebView2.Environment.CreateWebResourceResponse(
                            new MemoryStream(bytes), 200, "OK", $"Content-Type: {mime}\r\nAccess-Control-Allow-Origin: *");
                        return;
                    }
                }
                e.Response = RoomWebView.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", "");
            }
        }
        catch
        {
            // Ignore malformed API requests safely
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var raw = e.TryGetWebMessageAsString();
            if (string.IsNullOrWhiteSpace(raw)) return;

            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("type", out var typeProp)) return;
            var msgType = typeProp.GetString() ?? string.Empty;
            doc.RootElement.TryGetProperty("payload", out var payload);

            switch (msgType)
            {
                case "room:ready":
                    _webReady = true;
                    PushState(_stateProvider());
                    break;

                case "room:drop":
                {
                    var zoneId = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("zoneId", out var z)
                        ? z.GetString() ?? string.Empty
                        : string.Empty;

                    var paths = new List<string>();
                    if (e.AdditionalObjects is not null)
                    {
                        foreach (var obj in e.AdditionalObjects)
                        {
                            if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                            {
                                paths.Add(file.Path);
                            }
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(zoneId) && paths.Count > 0)
                    {
                        FilesDroppedOnZone?.Invoke(zoneId, paths);
                    }
                    break;
                }

                case "room:open-file":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var fp))
                    {
                        OpenFileRequested?.Invoke(fp.GetString() ?? string.Empty);
                    }
                    break;

                case "room:open-file-new":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var fpNew))
                    {
                        OpenFileNewInstanceRequested?.Invoke(fpNew.GetString() ?? string.Empty);
                    }
                    break;

                case "room:open-folder":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var dir))
                    {
                        OpenFolderRequested?.Invoke(dir.GetString() ?? string.Empty);
                    }
                    break;

                case "room:trash-file":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var trashPath))
                    {
                        TrashFileRequested?.Invoke(trashPath.GetString() ?? string.Empty);
                    }
                    break;

                case "room:open-recycle-bin":
                    OpenRecycleBinRequested?.Invoke();
                    break;

                case "room:cycle-theme":
                    CycleThemeRequested?.Invoke();
                    break;

                case "room:cycle-taskbar":
                    CycleTaskbarRequested?.Invoke();
                    break;

                case "room:open-settings":
                    OpenSettingsRequested?.Invoke();
                    break;

                case "room:power-action":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("action", out var pAct))
                    {
                        PowerActionRequested?.Invoke(pAct.GetString() ?? string.Empty);
                    }
                    break;

                case "room:pin-apps":
                {
                    var paths = new List<string>();
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("path", out var pStr))
                    {
                        var single = pStr.GetString();
                        if (!string.IsNullOrWhiteSpace(single)) paths.Add(single);
                    }
                    try
                    {
                        if (e.AdditionalObjects is not null)
                        {
                            foreach (var obj in e.AdditionalObjects)
                            {
                                if (obj is CoreWebView2File file && !string.IsNullOrWhiteSpace(file.Path))
                                {
                                    paths.Add(file.Path);
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Plain postMessage has no AdditionalObjects; ignore cleanly
                    }
                    if (paths.Count > 0) PinAppsRequested?.Invoke(paths);
                    break;
                }

                case "room:browse-app-to-pin":
                {
                    var target = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("target", out var tProp)
                        ? tProp.GetString() ?? "dock"
                        : "dock";
                    BrowseToTargetRequested?.Invoke(target);
                    break;
                }

                case "room:add-to-zone":
                    if (payload.ValueKind == JsonValueKind.Object
                        && payload.TryGetProperty("zoneId", out var zId)
                        && payload.TryGetProperty("path", out var filePath))
                    {
                        CopyFileToZoneRequested?.Invoke(zId.GetString() ?? string.Empty, filePath.GetString() ?? string.Empty);
                    }
                    break;

                case "room:remove-from-zone":
                    if (payload.ValueKind == JsonValueKind.Object
                        && payload.TryGetProperty("zoneId", out var rzId)
                        && payload.TryGetProperty("fileName", out var rName))
                    {
                        RemoveFileFromZoneRequested?.Invoke(rzId.GetString() ?? string.Empty, rName.GetString() ?? string.Empty);
                    }
                    break;

                case "room:unpin-app":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var appId))
                    {
                        UnpinAppRequested?.Invoke(appId.GetString() ?? string.Empty);
                    }
                    break;

                case "room:dock-app-click":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var clickId))
                    {
                        DockAppClicked?.Invoke(clickId.GetString() ?? string.Empty);
                    }
                    break;

                case "room:dock-app-new":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var newId))
                    {
                        DockAppNewWindowRequested?.Invoke(newId.GetString() ?? string.Empty);
                    }
                    break;

                case "room:activate-window":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("handle", out var hProp) && hProp.TryGetInt64(out var hVal))
                    {
                        ActivateWindowRequested?.Invoke(hVal);
                    }
                    break;

                case "room:get-installed-apps":
                    RequestInstalledApps?.Invoke();
                    break;

                case "room:toggle-rain":
                    ToggleRainRequested?.Invoke();
                    break;

                case "room:toggle-pomodoro":
                    TogglePomodoroRequested?.Invoke();
                    break;

                case "room:undo":
                    UndoRequested?.Invoke();
                    break;

                case "room:summon-wheel":
                    SummonWheelRequested?.Invoke();
                    break;

                case "room:update-sticky":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("text", out var txt))
                    {
                        StickyNoteUpdated?.Invoke(txt.GetString() ?? string.Empty);
                    }
                    break;

                case "room:add-sticky":
                    if (payload.ValueKind == JsonValueKind.Object)
                    {
                        var text = payload.TryGetProperty("text", out var t) ? t.GetString() ?? string.Empty : string.Empty;
                        var color = payload.TryGetProperty("color", out var c) ? c.GetString() ?? "#FFF19E" : "#FFF19E";
                        StickyNoteAdded?.Invoke(text, color);
                    }
                    break;

                case "room:edit-sticky":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var sid))
                    {
                        var text = payload.TryGetProperty("text", out var t) ? t.GetString() : null;
                        var color = payload.TryGetProperty("color", out var c) ? c.GetString() : null;
                        StickyNoteEdited?.Invoke(sid.GetString() ?? string.Empty, text, color);
                    }
                    break;

                case "room:delete-sticky":
                    if (payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("id", out var delId))
                    {
                        StickyNoteDeleted?.Invoke(delId.GetString() ?? string.Empty);
                    }
                    break;

                case "room:save-bookshelf-layout":
                    if (payload.ValueKind == JsonValueKind.Object)
                    {
                        var layout = JsonSerializer.Deserialize<Dictionary<string, BookshelfPlacement>>(payload.GetRawText(), JsonOptions);
                        if (layout is not null)
                        {
                            BookshelfLayoutSaved?.Invoke(layout);
                        }
                    }
                    break;

                case "room:report-hitboxes":
                    if (payload.ValueKind == JsonValueKind.Object)
                    {
                        var map = JsonSerializer.Deserialize<Dictionary<string, NormalizedRect>>(payload.GetRawText(), JsonOptions);
                        if (map is not null)
                        {
                            HitboxesReported?.Invoke(map);
                        }
                    }
                    break;
            }
        }
        catch
        {
            // Keep host resilient against invalid messages
        }
    }

    public void PushState(RoomStateSnapshot snapshot)
    {
        _lastConfig = snapshot.Config;
        PostJson("room:state-updated", snapshot);
    }

    public void PushDropFx(DropFxPayload fx) => PostJson("room:drop-fx", fx);

    public void PushPomodoro(PomodoroState state) => PostJson("room:pomodoro-tick", state);

    public void PushToast(string text) => PostJson("room:toast", new { text });

    public void PushInstalledApps(IReadOnlyList<SearchEntry> apps) => PostJson("room:installed-apps", apps);

    public void PushDockWindowPicker(DockWindowPickerPayload payload) => PostJson("room:dock-window-picker", payload);

    public void PushDockCounts(Dictionary<string, int> counts) => PostJson("room:dock-counts", counts);

    public BitmapSource? CapturePeekCrop(int screenX, int screenY, int diameterPx)
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect)) return null;
        var localX = screenX - rect.Left;
        var localY = screenY - rect.Top;
        return WindowSwitcherService.CaptureCroppedRegion(_hwnd, localX, localY, diameterPx);
    }

    public (double NormX, double NormY) ScreenToNormalized(int screenX, int screenY)
    {
        if (_hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(_hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
        {
            return (-1, -1);
        }

        return ((double)(screenX - rect.Left) / rect.Width, (double)(screenY - rect.Top) / rect.Height);
    }

    private void PostJson(string type, object payload)
    {
        if (!_webReady || RoomWebView.CoreWebView2 is null) return;
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                var json = JsonSerializer.Serialize(new { type, payload }, JsonOptions);
                RoomWebView.CoreWebView2?.PostWebMessageAsJson(json);
            }
            catch
            {
                // Window closing
            }
        });
    }
}
