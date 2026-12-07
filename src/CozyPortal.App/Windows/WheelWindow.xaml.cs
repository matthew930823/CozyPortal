using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CozyPortal.App.Interop;
using CozyPortal.App.Services;
using CozyPortal.App.UI;
using CozyPortal.Core.Math;
using CozyPortal.Core.Models;
using CozyPortal.Core.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Point = System.Windows.Point;

namespace CozyPortal.App.Windows;

public partial class WheelWindow : Window
{
    private const double CanvasSize = 660.0;
    private const double CenterXY = CanvasSize / 2.0;

    private readonly RadialHitTester _hitTester = new();
    private readonly RadialLayoutConfig _standardLayout = new(
        CenterRadius: 50,
        InnerOuterRadius: 136,
        OuterMaxRadius: 280,
        SubMaxRadius: 324,
        DeadzoneRadius: 0,
        InnerStartAngleDeg: -90.0);

    private readonly RadialLayoutConfig _dropLayout = new(
        CenterRadius: 48,
        InnerOuterRadius: 162,
        OuterMaxRadius: 162,
        SubMaxRadius: 162,
        DeadzoneRadius: 0,
        InnerStartAngleDeg: -90.0);

    private readonly WindowSwitcherService _windowSwitcher;
    private readonly AppSearchService _searchService;
    private readonly Func<RoomStateSnapshot> _stateProvider;
    private readonly Func<int, int, int, BitmapSource?> _peekCropProvider;
    private readonly Func<int, int, string?> _peekZoneHitProvider;

    private sealed record InnerSectorDef(string Id, string IconKey, string Label, bool AcceptsDrop, bool IsDanger = false);
    private sealed record OuterItemDef(string Id, string IconKey, string Label, string? Subtitle = null, IntPtr WindowHandle = default, BitmapSource? Preview = null, string? FilePath = null);
    private sealed record SearchResultVm(string Tag, string Title, string Subtitle, string TargetPath);

    // Crisp 7-sector layout with 1-flick "Desktop" (return to Cozy Studio Room!)
    private static readonly InnerSectorDef[] StandardSectors =
    [
        new("windows", "windows", "Windows", false),
        new("bookshelf", "bookshelf", "Bookshelf", true),
        new("corkboard", "corkboard", "Corkboard", true),
        new("inbox", "inbox", "Inbox", true),
        new("desktop", "home", "Desktop", false),
        new("search", "search", "Search", false),
        new("studio", "studio", "Studio", false),
    ];

    // Dedicated 4-Petal Magnetic Portal Drop Wheel when dragging files!
    private static readonly InnerSectorDef[] DropPetals =
    [
        new("bookshelf", "bookshelf", "Shelve", true),
        new("corkboard", "corkboard", "Pin", true),
        new("trash", "trash", "Trash", true, IsDanger: true),
        new("inbox", "inbox", "Inbox", true),
    ];

    private int _hoveredInner = -1;
    private int _expandedInner = -1;
    private int _hoveredOuter = -1;
    private bool _isCenterHovered;
    private bool _isPortalDropMode;
    private bool _isClickMode;
    private bool _isSearchOpen;
    private bool _isPeekMode;
    private double _outerStartDeg = -90;
    private double _outerSpanDeg;
    private long _pendingInnerSwitchAt;
    private int _pendingInnerCandidate = -1;
    private long _lastPeekFrameMs;
    private long _lastDragAliveMs;
    private int _lastCursorX = int.MinValue;
    private int _lastCursorY = int.MinValue;
    private bool _peekCaptureInFlight;
    private CancellationTokenSource? _thumbCts;

    private IReadOnlyList<OpenWindowInfo> _openWindows = Array.Empty<OpenWindowInfo>();
    private List<OuterItemDef> _currentOuterItems = new();
    private RoomStateSnapshot _currentState;
    private bool _isTracking;

    public event Action<string, IReadOnlyList<string>, string>? PortalFilesDropped;
    public event Action<string>? ToolActionRequested;
    public event Action<string>? SettingActionRequested;
    public event Action<string>? OpenFileRequested;
    public event Action<string>? OpenZoneFolderRequested;
    public event Action<bool>? VisibilityChanged;

    public WheelWindow(
        WindowSwitcherService windowSwitcher,
        AppSearchService searchService,
        Func<RoomStateSnapshot> stateProvider,
        Func<int, int, int, BitmapSource?> peekCropProvider,
        Func<int, int, string?> peekZoneHitProvider)
    {
        InitializeComponent();
        _windowSwitcher = windowSwitcher;
        _searchService = searchService;
        _stateProvider = stateProvider;
        _peekCropProvider = peekCropProvider;
        _peekZoneHitProvider = peekZoneHitProvider;
        _currentState = _stateProvider();

        SearchIconHost.Child = VectorIcons.Create("search", new SolidColorBrush(Color.FromRgb(229, 169, 111)), 16, 2.0);
    }

    public bool IsSearchOpen => _isSearchOpen;

    public void SummonAtScreenPoint(int screenX, int screenY, bool isPortalDropMode, bool clickMode = false)
    {
        _currentState = _stateProvider();
        _isPortalDropMode = isPortalDropMode;
        _isClickMode = clickMode;
        _isSearchOpen = false;
        _isPeekMode = false;
        _hoveredInner = -1;
        _expandedInner = -1;
        _hoveredOuter = -1;
        _pendingInnerCandidate = -1;
        _lastCursorX = int.MinValue;
        _lastCursorY = int.MinValue;
        _lastDragAliveMs = Environment.TickCount64;
        _isCenterHovered = true;
        _currentOuterItems.Clear();

        SearchOverlay.Visibility = Visibility.Collapsed;
        PeekLensContainer.Visibility = Visibility.Collapsed;
        WheelCanvas.Visibility = Visibility.Visible;
        WheelCanvas.Opacity = 1.0;
        DragCatchSurface.Visibility = isPortalDropMode ? Visibility.Visible : Visibility.Collapsed;

        if (!isPortalDropMode)
        {
            _openWindows = _windowSwitcher.GetOpenWindows(maxCount: 5, captureThumbnails: false);
        }

        PositionCenteredAtScreenPoint(screenX, screenY);
        RedrawWheel();

        Show();
        if (clickMode)
        {
            Activate();
        }
        VisibilityChanged?.Invoke(true);
        StartCursorTracking();

        var scaleAnim = new DoubleAnimation(0.86, 1.0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        WheelScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        WheelScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    public void LockClickMode()
    {
        if (!IsVisible || _isSearchOpen || _isPortalDropMode) return;
        _isClickMode = true;
        Activate();
        RedrawWheel();
    }

    public void ReleaseAndExecute()
    {
        if (!IsVisible) return;
        if (_isSearchOpen || _isClickMode || _isPortalDropMode) return;

        if (_isPeekMode)
        {
            SetPeekMode(false);
            HideWheel();
            return;
        }

        ExecuteCurrentSelection();
        if (!_isSearchOpen)
        {
            HideWheel();
        }
    }

    public void CancelAndHide()
    {
        SetPeekMode(false);
        HideWheel();
    }

    public void SetPeekMode(bool enabled)
    {
        if (!IsVisible || _isSearchOpen) return;
        _isPeekMode = enabled;

        if (enabled)
        {
            WheelCanvas.Opacity = 0.16;
            PeekLensContainer.Visibility = Visibility.Visible;
            UpdatePeekLensAtCursor();
        }
        else
        {
            PeekLensContainer.Visibility = Visibility.Collapsed;
            WheelCanvas.Opacity = 1.0;
        }
    }

    /// <summary>Public helper for previewing a hovered sector (e.g., Windows live previews or Studio ring).</summary>
    public void PreviewExpandSectorForDemo(int innerIndex)
    {
        if (_isPortalDropMode || innerIndex < 0 || innerIndex >= StandardSectors.Length) return;
        _hoveredInner = innerIndex;
        _isCenterHovered = false;
        ExpandOuterForSector(innerIndex);
        RedrawWheel();
    }

    private void HideWheel()
    {
        StopCursorTracking();
        _thumbCts?.Cancel();
        _thumbCts = null;
        _isSearchOpen = false;
        _isPeekMode = false;
        _isPortalDropMode = false;
        _isClickMode = false;
        SearchOverlay.Visibility = Visibility.Collapsed;
        PeekLensContainer.Visibility = Visibility.Collapsed;
        DragCatchSurface.Visibility = Visibility.Collapsed;
        WheelCanvas.Opacity = 1.0;
        Hide();
        VisibilityChanged?.Invoke(false);
    }

    private void StartCursorTracking()
    {
        if (_isTracking) return;
        _isTracking = true;
        CompositionTarget.Rendering += OnRenderTick;
    }

    private void StopCursorTracking()
    {
        if (!_isTracking) return;
        _isTracking = false;
        CompositionTarget.Rendering -= OnRenderTick;
    }

    /// <summary>
    /// VSync-locked global cursor tracking via GetCursorPos:
    /// Fixes v1's transparent-gap dead zones so moving between rings is 100% fluid!
    /// </summary>
    private void OnRenderTick(object? sender, EventArgs e)
    {
        if (!IsVisible || _isSearchOpen) return;

        var now = Environment.TickCount64;
        if (_isPortalDropMode && !NativeMethods.IsLeftMouseDown())
        {
            if (now - _lastDragAliveMs > 240)
            {
                HideWheel();
                return;
            }
        }
        else
        {
            _lastDragAliveMs = now;
        }

        NativeMethods.GetCursorPos(out var screenPt);

        if (_isPeekMode)
        {
            // Smooth cursor tracking every frame, throttled async RoomWindow capture (~18 FPS)
            PositionCenteredAtScreenPoint(screenPt.X, screenPt.Y);
            if (!_peekCaptureInFlight && now - _lastPeekFrameMs >= 55)
            {
                _lastPeekFrameMs = now;
                TriggerAsyncPeekCapture(screenPt.X, screenPt.Y);
            }
            return;
        }

        // Skip redundant hit-tests when mouse is stationary AND no dwell timer is pending
        if (screenPt.X == _lastCursorX && screenPt.Y == _lastCursorY && _pendingInnerCandidate < 0)
        {
            return;
        }
        _lastCursorX = screenPt.X;
        _lastCursorY = screenPt.Y;

        var canvasPt = ScreenToCanvasPoint(screenPt.X, screenPt.Y);
        UpdateHoverFromCanvasPoint(canvasPt);
    }

    private void TriggerAsyncPeekCapture(int screenX, int screenY)
    {
        _peekCaptureInFlight = true;
        var zoneHit = _peekZoneHitProvider(screenX, screenY);
        PeekLensCaption.Text = zoneHit is not null
            ? $"Peek · Over {zoneHit.ToUpperInvariant()} (drop here)"
            : "Peek Portal · Move to inspect studio";

        _ = Task.Run(() =>
        {
            var crop = _peekCropProvider(screenX, screenY, 284);
            Dispatcher.BeginInvoke(() =>
            {
                _peekCaptureInFlight = false;
                if (_isPeekMode && crop is not null)
                {
                    PeekLensImage.ImageSource = crop;
                }
            });
        });
    }

    private Point ScreenToCanvasPoint(int screenX, int screenY)
    {
        var (scaleX, scaleY) = GetDeviceToDipScale();
        var dipX = screenX * scaleX;
        var dipY = screenY * scaleY;
        return new Point(dipX - Left, dipY - Top);
    }

    private (double ScaleX, double ScaleY) GetDeviceToDipScale()
    {
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget is not null)
        {
            return (src.CompositionTarget.TransformFromDevice.M11, src.CompositionTarget.TransformFromDevice.M22);
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        return (1.0 / dpi.DpiScaleX, 1.0 / dpi.DpiScaleY);
    }

    private void PositionCenteredAtScreenPoint(int screenX, int screenY)
    {
        var (scaleX, scaleY) = GetDeviceToDipScale();
        var dipX = screenX * scaleX;
        var dipY = screenY * scaleY;

        var left = dipX - CenterXY;
        var top = dipY - CenterXY;

        var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width;
        var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height;
        Left = Math.Clamp(left, SystemParameters.VirtualScreenLeft - 70, maxLeft + 70);
        Top = Math.Clamp(top, SystemParameters.VirtualScreenTop - 70, maxTop + 70);
    }

    private void UpdatePeekLensAtCursor()
    {
        NativeMethods.GetCursorPos(out var pt);
        PositionCenteredAtScreenPoint(pt.X, pt.Y);
        TriggerAsyncPeekCapture(pt.X, pt.Y);
    }

    private void Wheel_PreviewDragOver(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop))
        {
            e.Effects = System.Windows.DragDropEffects.None;
            return;
        }

        e.Effects = System.Windows.DragDropEffects.Move;
        e.Handled = true;

        if (!_isPortalDropMode)
        {
            _isPortalDropMode = true;
            DragCatchSurface.Visibility = Visibility.Visible;
            _currentOuterItems.Clear();
            _expandedInner = -1;
            RedrawWheel();
        }
    }

    private void Wheel_PreviewDrop(object sender, System.Windows.DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)) return;
        var files = e.Data.GetData(System.Windows.DataFormats.FileDrop) as string[];
        if (files is null || files.Length == 0) return;

        e.Handled = true;

        if (_isPeekMode)
        {
            NativeMethods.GetCursorPos(out var pt);
            var hitZone = _peekZoneHitProvider(pt.X, pt.Y) ?? "inbox";
            PortalFilesDropped?.Invoke(hitZone, files, "peek");
            HideWheel();
            return;
        }

        var pos = e.GetPosition(WheelCanvas);
        UpdateHoverFromCanvasPoint(pos);

        var activeSectors = _isPortalDropMode ? DropPetals : StandardSectors;
        if (_hoveredInner >= 0 && _hoveredInner < activeSectors.Length && activeSectors[_hoveredInner].AcceptsDrop)
        {
            PortalFilesDropped?.Invoke(activeSectors[_hoveredInner].Id, files, "wheel");
        }
        else
        {
            PortalFilesDropped?.Invoke("inbox", files, "wheel");
        }

        HideWheel();
    }

    private void Wheel_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isSearchOpen) return;

        var pos = e.GetPosition(WheelCanvas);
        UpdateHoverFromCanvasPoint(pos);

        if (_isCenterHovered)
        {
            // Single click on center orb toggles Peek Portal effortlessly!
            SetPeekMode(!_isPeekMode);
            return;
        }

        if (_hoveredInner < 0 && _hoveredOuter < 0)
        {
            HideWheel();
            return;
        }

        ExecuteCurrentSelection();
        if (!_isSearchOpen)
        {
            HideWheel();
        }
    }

    private void Wheel_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        HideWheel();
        e.Handled = true;
    }

    private void Wheel_Deactivated(object sender, EventArgs e)
    {
        if (_isClickMode || _isSearchOpen)
        {
            HideWheel();
        }
    }

    private void Wheel_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideWheel();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && !_isSearchOpen)
        {
            SetPeekMode(!_isPeekMode);
            e.Handled = true;
        }
    }

    private void UpdateHoverFromCanvasPoint(Point p)
    {
        var dx = p.X - CenterXY;
        var dy = p.Y - CenterXY;
        var sectors = _isPortalDropMode ? DropPetals : StandardSectors;
        var layout = _isPortalDropMode ? _dropLayout : _standardLayout;

        var hit = _hitTester.HitTest(
            dx,
            dy,
            layout,
            innerCount: sectors.Length,
            outerCount: _isPortalDropMode ? 0 : _currentOuterItems.Count,
            outerStartAngleDeg: _outerStartDeg,
            outerArcSpanDeg: _outerSpanDeg);

        var prevInner = _hoveredInner;
        var prevOuter = _hoveredOuter;
        var prevCenter = _isCenterHovered;

        _isCenterHovered = hit.Ring == RingLevel.Center;

        if (hit.Ring == RingLevel.Inner)
        {
            var candidate = hit.SectorIndex;

            // Directional Corridor Lock: if moving outward toward an already-expanded outer fan,
            // don't accidentally flip to an adjacent inner wedge!
            var protectedByCorridor = !_isPortalDropMode
                && _expandedInner >= 0
                && candidate != _expandedInner
                && _currentOuterItems.Count > 0
                && RadialHitTester.ShouldKeepExpandedSector(dx, dy, layout, _outerStartDeg, _outerSpanDeg);

            if (!protectedByCorridor)
            {
                if (_expandedInner >= 0 && candidate != _expandedInner && !_isPortalDropMode)
                {
                    // Gentle 85ms dwell prevents twitchy accidental flips
                    var now = Environment.TickCount64;
                    if (_pendingInnerCandidate != candidate)
                    {
                        _pendingInnerCandidate = candidate;
                        _pendingInnerSwitchAt = now;
                    }
                    else if (now - _pendingInnerSwitchAt >= 85)
                    {
                        _hoveredInner = candidate;
                        _hoveredOuter = -1;
                        ExpandOuterForSector(candidate);
                    }
                }
                else
                {
                    _pendingInnerCandidate = -1;
                    _hoveredInner = candidate;
                    _hoveredOuter = -1;
                    if (_expandedInner != candidate)
                    {
                        ExpandOuterForSector(candidate);
                    }
                }
            }
        }
        else if (hit.Ring == RingLevel.Outer && _expandedInner >= 0)
        {
            _pendingInnerCandidate = -1;
            _hoveredInner = _expandedInner;
            _hoveredOuter = hit.SectorIndex;
        }
        else if (hit.Ring == RingLevel.Center)
        {
            _pendingInnerCandidate = -1;
            _hoveredInner = -1;
            _hoveredOuter = -1;
            _expandedInner = -1;
            _currentOuterItems.Clear();
        }
        else
        {
            _hoveredOuter = -1;
        }

        if (prevInner != _hoveredInner || prevOuter != _hoveredOuter || prevCenter != _isCenterHovered)
        {
            RedrawWheel();
        }
    }

    private void ExpandOuterForSector(int innerIndex)
    {
        _expandedInner = innerIndex;
        _currentOuterItems.Clear();
        _hoveredOuter = -1;

        if (_isPortalDropMode || innerIndex < 0 || innerIndex >= StandardSectors.Length) return;

        var sector = StandardSectors[innerIndex];
        var anchorAngle = _standardLayout.InnerStartAngleDeg + (innerIndex * (360.0 / StandardSectors.Length));

        switch (sector.Id)
        {
            case "windows":
                // Show open windows IMMEDIATELY with cached thumbnails (0ms UI block!),
                // then refresh live PrintWindow thumbnails asynchronously on background thread!
                _openWindows = _windowSwitcher.GetOpenWindows(maxCount: 5, captureThumbnails: false);
                RebuildWindowOuterItems();
                (_outerStartDeg, _outerSpanDeg) = RadialHitTester.ComputeFanArc(anchorAngle, _currentOuterItems.Count, stepDeg: 44.0);

                _thumbCts?.Cancel();
                _thumbCts = new CancellationTokenSource();
                var cts = _thumbCts;
                var snapshot = _openWindows;
                _ = _windowSwitcher.PopulateThumbnailsAsync(snapshot, cts.Token).ContinueWith(_ =>
                {
                    if (cts.IsCancellationRequested) return;
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (!IsVisible || _expandedInner != innerIndex || cts.IsCancellationRequested) return;
                        RebuildWindowOuterItems();
                        RedrawWheel();
                    });
                }, TaskScheduler.Default);
                break;

            case "studio":
                _currentOuterItems.AddRange(new OuterItemDef[]
                {
                    new("tool:screenshot", "screenshot", "Snap Wall"),
                    new("tool:colorpicker", "colorpicker", "Color"),
                    new("tool:quicknote", "note", "Note"),
                    new("tool:pomodoro", "pomodoro", _currentState.Pomodoro.IsRunning ? "Pause" : "Focus 25m"),
                    new("setting:theme", "lamp", _currentState.ResolvedTheme.ToString()),
                    new("setting:taskbar", "taskbar", _currentState.Config.TaskbarMode == TaskbarMode.Normal ? "Hide Bar" : "Show Bar"),
                    new("setting:power", "power", "Power"),
                    new("setting:rain", "rain", _currentState.Config.AmbientRainEnabled ? "Rain On" : "Rain"),
                });
                (_outerStartDeg, _outerSpanDeg) = RadialHitTester.ComputeFanArc(anchorAngle, _currentOuterItems.Count, stepDeg: 28.0);
                break;

            case "bookshelf":
            case "corkboard":
            case "inbox":
                var zone = _currentState.Zones.FirstOrDefault(z => z.ZoneId.Equals(sector.Id, StringComparison.OrdinalIgnoreCase));
                if (zone is not null)
                {
                    foreach (var file in zone.Items.Take(4))
                    {
                        _currentOuterItems.Add(new OuterItemDef(
                            Id: $"file:{file.FullPath}",
                            IconKey: file.Category == FileCategory.Image ? "image" : file.Category == FileCategory.Note ? "note" : "file",
                            Label: TrimLabel(file.DisplayTitle, 13),
                            Subtitle: file.Extension,
                            FilePath: file.FullPath));
                    }
                    (_outerStartDeg, _outerSpanDeg) = RadialHitTester.ComputeFanArc(anchorAngle, _currentOuterItems.Count, stepDeg: 34.0);
                }
                break;
        }
    }

    private void RebuildWindowOuterItems()
    {
        _currentOuterItems.Clear();
        foreach (var win in _openWindows)
        {
            _currentOuterItems.Add(new OuterItemDef(
                Id: $"win:{win.Handle}",
                IconKey: "windows",
                Label: TrimLabel(win.ProcessName, 14),
                Subtitle: TrimLabel(win.Title, 22),
                WindowHandle: win.Handle,
                Preview: win.LiveThumbnail));
        }
    }

    private void ExecuteCurrentSelection()
    {
        if (_hoveredOuter >= 0 && _hoveredOuter < _currentOuterItems.Count)
        {
            var outer = _currentOuterItems[_hoveredOuter];
            if (outer.WindowHandle != IntPtr.Zero)
            {
                WindowSwitcherService.ActivateWindow(outer.WindowHandle);
                return;
            }
            if (!string.IsNullOrEmpty(outer.FilePath))
            {
                OpenFileRequested?.Invoke(outer.FilePath);
                return;
            }
            if (outer.Id.StartsWith("setting:", StringComparison.Ordinal))
            {
                SettingActionRequested?.Invoke(outer.Id["setting:".Length..]);
                return;
            }
            if (outer.Id.StartsWith("tool:", StringComparison.Ordinal))
            {
                ToolActionRequested?.Invoke(outer.Id["tool:".Length..]);
                return;
            }
        }

        if (_hoveredInner < 0 || _hoveredInner >= StandardSectors.Length) return;

        var sector = StandardSectors[_hoveredInner];
        switch (sector.Id)
        {
            case "desktop":
                SettingActionRequested?.Invoke("desktop");
                break;
            case "search":
                OpenSearchOverlay();
                break;
            case "bookshelf":
            case "corkboard":
            case "inbox":
                OpenZoneFolderRequested?.Invoke(sector.Id);
                break;
            case "windows":
                if (_openWindows.Count > 0) WindowSwitcherService.ActivateWindow(_openWindows[0].Handle);
                break;
            case "studio":
                SettingActionRequested?.Invoke("theme");
                break;
        }
    }

    private void OpenSearchOverlay()
    {
        _isSearchOpen = true;
        StopCursorTracking();
        WheelCanvas.Visibility = Visibility.Collapsed;
        SearchOverlay.Visibility = Visibility.Visible;
        SearchInputBox.Text = string.Empty;
        RefreshSearchResults(string.Empty);
        Activate();
        SearchInputBox.Focus();
    }

    private void RefreshSearchResults(string query)
    {
        var matches = _searchService.Search(query, _currentState.Zones, maxResults: 8);
        SearchResultsList.ItemsSource = matches.Select(m => new SearchResultVm(
            Tag: m.Kind == "app" ? "APP" : m.Kind == "zone" ? "DIR" : "DOC",
            Title: m.Title,
            Subtitle: m.Subtitle,
            TargetPath: m.TargetPath)).ToList();

        if (SearchResultsList.Items.Count > 0) SearchResultsList.SelectedIndex = 0;
    }

    private void SearchInputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isSearchOpen) return;
        RefreshSearchResults(SearchInputBox.Text);
    }

    private void SearchInputBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { HideWheel(); e.Handled = true; }
        else if (e.Key == Key.Down && SearchResultsList.Items.Count > 0)
        {
            SearchResultsList.SelectedIndex = (SearchResultsList.SelectedIndex + 1) % SearchResultsList.Items.Count;
            e.Handled = true;
        }
        else if (e.Key == Key.Up && SearchResultsList.Items.Count > 0)
        {
            SearchResultsList.SelectedIndex = (SearchResultsList.SelectedIndex - 1 + SearchResultsList.Items.Count) % SearchResultsList.Items.Count;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter) { LaunchSelectedSearchItem(); e.Handled = true; }
    }

    private void SearchResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => LaunchSelectedSearchItem();
    private void SearchResultsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e) => LaunchSelectedSearchItem();

    private void LaunchSelectedSearchItem()
    {
        if (SearchResultsList.SelectedItem is SearchResultVm vm)
        {
            AppSearchService.Launch(vm.TargetPath);
            HideWheel();
        }
    }

    // ==================== GOLA-INSPIRED COZY GLASS VECTOR RENDERER ====================
    private void RedrawWheel()
    {
        WheelCanvas.Children.Clear();

        var isNight = _currentState.ResolvedTheme == ResolvedTheme.Night;
        var sectors = _isPortalDropMode ? DropPetals : StandardSectors;
        var layout = _isPortalDropMode ? _dropLayout : _standardLayout;

        // Warm Editorial Frosted Palette (Day: warm ivory parchment glass; Night: espresso smoked acrylic)
        var ringBg = isNight ? Color.FromArgb(230, 28, 24, 26) : Color.FromArgb(236, 252, 247, 238);
        var ringBorder = isNight ? Color.FromArgb(95, 229, 169, 111) : Color.FromArgb(110, 128, 96, 70);
        var activeFill = isNight ? Color.FromArgb(215, 214, 146, 88) : Color.FromArgb(228, 198, 116, 74);
        var dangerFill = Color.FromArgb(225, 196, 86, 76);
        var primaryText = isNight ? Color.FromRgb(250, 242, 232) : Color.FromRgb(64, 48, 36);
        var secondaryText = isNight ? Color.FromRgb(176, 164, 156) : Color.FromRgb(126, 105, 88);
        var accent = isNight ? Color.FromRgb(234, 178, 118) : Color.FromRgb(198, 116, 74);

        // 0. Lightweight soft shadow halo (RadialGradientBrush -> zero CPU DropShadowEffect shader!)
        var haloRadius = layout.InnerOuterRadius + 18;
        var halo = new Ellipse
        {
            Width = haloRadius * 2,
            Height = haloRadius * 2,
            IsHitTestVisible = false,
            Fill = new RadialGradientBrush
            {
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb((byte)(isNight ? 95 : 44), 20, 14, 10), 0.78),
                    new(Color.FromArgb(0, 20, 14, 10), 1.0)
                }
            }
        };
        Canvas.SetLeft(halo, CenterXY - haloRadius);
        Canvas.SetTop(halo, CenterXY - haloRadius);
        WheelCanvas.Children.Add(halo);

        // 1. Seamless Main Frosted Annulus Ring (CombinedGeometry, zero DropShadowEffect!)
        var outerCircle = new EllipseGeometry(new Point(CenterXY, CenterXY), layout.InnerOuterRadius, layout.InnerOuterRadius);
        var innerCircle = new EllipseGeometry(new Point(CenterXY, CenterXY), layout.CenterRadius + 3, layout.CenterRadius + 3);
        var baseRing = new Path
        {
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, outerCircle, innerCircle),
            Fill = new SolidColorBrush(ringBg),
            Stroke = new SolidColorBrush(ringBorder),
            StrokeThickness = 1.4,
            IsHitTestVisible = false
        };
        WheelCanvas.Children.Add(baseRing);

        // 2. Inner Sector Wedges & Crisp Monochrome Vector Icons
        var stepDeg = 360.0 / sectors.Length;
        var labelRadius = _isPortalDropMode ? 105.0 : 98.0;

        for (var i = 0; i < sectors.Length; i++)
        {
            var startDeg = layout.InnerStartAngleDeg + (i * stepDeg) - (stepDeg / 2.0);
            var endDeg = startDeg + stepDeg;
            var sector = sectors[i];
            var isHovered = i == _hoveredInner;

            if (isHovered)
            {
                var wedgeFill = sector.IsDanger ? dangerFill : activeFill;
                var highlight = CreateAnnulusPath(layout.CenterRadius + 5, layout.InnerOuterRadius - 2, startDeg + 1.2, endDeg - 1.2);
                highlight.Fill = new SolidColorBrush(wedgeFill);
                WheelCanvas.Children.Add(highlight);

                // Subtle luminous outer rim arc (Gola signature accent!)
                var rimArc = CreateAnnulusPath(layout.InnerOuterRadius - 3.5, layout.InnerOuterRadius, startDeg + 3, endDeg - 3);
                rimArc.Fill = new SolidColorBrush(Colors.White) { Opacity = 0.72 };
                WheelCanvas.Children.Add(rimArc);
            }

            // Crisp hairline divider
            var rad = startDeg * (Math.PI / 180.0);
            WheelCanvas.Children.Add(new Line
            {
                X1 = CenterXY + Math.Cos(rad) * (layout.CenterRadius + 6),
                Y1 = CenterXY + Math.Sin(rad) * (layout.CenterRadius + 6),
                X2 = CenterXY + Math.Cos(rad) * (layout.InnerOuterRadius - 4),
                Y2 = CenterXY + Math.Sin(rad) * (layout.InnerOuterRadius - 4),
                Stroke = new SolidColorBrush(Color.FromArgb(38, primaryText.R, primaryText.G, primaryText.B)),
                StrokeThickness = 1,
                IsHitTestVisible = false
            });

            var pt = RadialHitTester.GetSectorCenterPoint(labelRadius, i, sectors.Length, layout.InnerStartAngleDeg, 360.0, true);
            var iconBrush = new SolidColorBrush(isHovered ? Colors.White : primaryText);

            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center, IsHitTestVisible = false };
            var iconElem = VectorIcons.Create(sector.IconKey, iconBrush, _isPortalDropMode ? 24 : 20, 1.85);
            stack.Children.Add(iconElem);

            var count = _currentState.Zones.FirstOrDefault(z => z.ZoneId.Equals(sector.Id, StringComparison.OrdinalIgnoreCase))?.TotalCount ?? 0;
            var title = (sector.AcceptsDrop && !sector.IsDanger && count > 0) ? $"{sector.Label} · {count}" : sector.Label;

            stack.Children.Add(new TextBlock
            {
                Text = title,
                Margin = new Thickness(0, 5, 0, 0),
                FontSize = _isPortalDropMode ? 11.5 : 10.5,
                FontWeight = isHovered ? FontWeights.Bold : FontWeights.SemiBold,
                Foreground = iconBrush,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });

            stack.Measure(new System.Windows.Size(120, 64));
            Canvas.SetLeft(stack, CenterXY + pt.X - (stack.DesiredSize.Width / 2));
            Canvas.SetTop(stack, CenterXY + pt.Y - (stack.DesiredSize.Height / 2));
            WheelCanvas.Children.Add(stack);
        }

        // 3. Outer Orbital Fan-Out Ring (non-overlapping spacing!)
        if (!_isPortalDropMode && _currentOuterItems.Count > 0 && _expandedInner >= 0)
        {
            var isWindowsMode = StandardSectors[_expandedInner].Id == "windows";
            var orbitRadius = isWindowsMode ? 236.0 : 210.0;

            for (var i = 0; i < _currentOuterItems.Count; i++)
            {
                var item = _currentOuterItems[i];
                var isHovered = i == _hoveredOuter;
                var pt = RadialHitTester.GetSectorCenterPoint(
                    orbitRadius, i, _currentOuterItems.Count, _outerStartDeg, _outerSpanDeg, centeredOnStart: false);

                var card = isWindowsMode
                    ? BuildPreviewCard(item, isHovered, ringBg, accent, primaryText, secondaryText)
                    : BuildOrbitalButton(item, isHovered, ringBg, activeFill, accent, primaryText);

                card.Measure(new System.Windows.Size(170, 128));
                Canvas.SetLeft(card, CenterXY + pt.X - (card.DesiredSize.Width / 2));
                Canvas.SetTop(card, CenterXY + pt.Y - (card.DesiredSize.Height / 2));
                WheelCanvas.Children.Add(card);
            }
        }

        // 4. Center Translucent Orb (Shows active action + 1-click Peek Portal cue)
        var orbDiameter = layout.CenterRadius * 2;
        var orb = new Border
        {
            Width = orbDiameter,
            Height = orbDiameter,
            CornerRadius = new CornerRadius(layout.CenterRadius),
            Background = new SolidColorBrush(isNight ? Color.FromArgb(242, 34, 29, 32) : Color.FromArgb(246, 255, 251, 244)),
            BorderBrush = new SolidColorBrush(_isCenterHovered ? accent : ringBorder),
            BorderThickness = new Thickness(_isCenterHovered ? 2.2 : 1.3),
            IsHitTestVisible = false
        };

        var orbStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = System.Windows.HorizontalAlignment.Center };

        if (_isPortalDropMode)
        {
            orbStack.Children.Add(new TextBlock
            {
                Text = _hoveredInner >= 0 ? DropPetals[_hoveredInner].Label : "Drop Here",
                FontSize = 11.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            orbStack.Children.Add(new TextBlock
            {
                Text = "to Studio",
                FontSize = 9.5,
                Foreground = new SolidColorBrush(secondaryText),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
        }
        else if (_isCenterHovered)
        {
            orbStack.Children.Add(VectorIcons.Create("eye", new SolidColorBrush(accent), 18, 1.8));
            orbStack.Children.Add(new TextBlock
            {
                Text = "Peek Room",
                Margin = new Thickness(0, 3, 0, 0),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(primaryText),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
        }
        else
        {
            var title = _hoveredOuter >= 0 && _hoveredOuter < _currentOuterItems.Count
                ? _currentOuterItems[_hoveredOuter].Label
                : _hoveredInner >= 0
                    ? sectors[_hoveredInner].Label
                    : "CozyPortal";

            orbStack.Children.Add(new TextBlock
            {
                Text = TrimLabel(title, 10),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(accent),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            orbStack.Children.Add(new TextBlock
            {
                Text = _isClickMode ? "Click · Esc" : "Release",
                FontSize = 9,
                Foreground = new SolidColorBrush(secondaryText),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        orb.Child = orbStack;
        Canvas.SetLeft(orb, CenterXY - layout.CenterRadius);
        Canvas.SetTop(orb, CenterXY - layout.CenterRadius);
        WheelCanvas.Children.Add(orb);
    }

    private static FrameworkElement BuildPreviewCard(
        OuterItemDef item, bool isHovered, Color bg, Color accent, Color text, Color muted)
    {
        var border = new Border
        {
            Width = 148,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(6),
            Background = new SolidColorBrush(bg),
            BorderBrush = new SolidColorBrush(isHovered ? accent : Color.FromArgb(95, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(isHovered ? 2.2 : 1.1),
            IsHitTestVisible = false
        };

        var stack = new StackPanel();
        if (item.Preview is not null)
        {
            stack.Children.Add(new Border
            {
                Height = 76,
                CornerRadius = new CornerRadius(7),
                ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromRgb(28, 24, 26)),
                Margin = new Thickness(0, 0, 0, 5),
                Child = new System.Windows.Controls.Image { Source = item.Preview, Stretch = Stretch.UniformToFill }
            });
        }

        stack.Children.Add(new TextBlock
        {
            Text = item.Label,
            FontSize = 11,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(text),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        if (!string.IsNullOrWhiteSpace(item.Subtitle))
        {
            stack.Children.Add(new TextBlock
            {
                Text = item.Subtitle,
                FontSize = 9.5,
                Foreground = new SolidColorBrush(muted),
                TextTrimming = TextTrimming.CharacterEllipsis
            });
        }

        border.Child = stack;
        return border;
    }

    private static FrameworkElement BuildOrbitalButton(
        OuterItemDef item, bool isHovered, Color bg, Color activeFill, Color accent, Color text)
    {
        var fg = new SolidColorBrush(isHovered ? Colors.White : text);
        var border = new Border
        {
            MinWidth = 74,
            MaxWidth = 104,
            Padding = new Thickness(9, 7, 9, 7),
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(isHovered ? activeFill : bg),
            BorderBrush = new SolidColorBrush(isHovered ? Colors.White : Color.FromArgb(90, accent.R, accent.G, accent.B)),
            BorderThickness = new Thickness(1.2),
            IsHitTestVisible = false
        };

        var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        stack.Children.Add(VectorIcons.Create(item.IconKey, fg, 16, 1.8));
        stack.Children.Add(new TextBlock
        {
            Text = item.Label,
            Margin = new Thickness(0, 3, 0, 0),
            FontSize = 9.8,
            FontWeight = FontWeights.SemiBold,
            Foreground = fg,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        border.Child = stack;
        return border;
    }

    private static Path CreateAnnulusPath(double innerRadius, double outerRadius, double startDeg, double endDeg)
    {
        var startRad = startDeg * (Math.PI / 180.0);
        var endRad = endDeg * (Math.PI / 180.0);
        var sweep = endDeg - startDeg;
        var isLargeArc = sweep > 180.0;

        var p1 = new Point(CenterXY + Math.Cos(startRad) * outerRadius, CenterXY + Math.Sin(startRad) * outerRadius);
        var p2 = new Point(CenterXY + Math.Cos(endRad) * outerRadius, CenterXY + Math.Sin(endRad) * outerRadius);
        var p3 = new Point(CenterXY + Math.Cos(endRad) * innerRadius, CenterXY + Math.Sin(endRad) * innerRadius);
        var p4 = new Point(CenterXY + Math.Cos(startRad) * innerRadius, CenterXY + Math.Sin(startRad) * innerRadius);

        var fig = new PathFigure { StartPoint = p1, IsClosed = true };
        fig.Segments.Add(new ArcSegment(p2, new System.Windows.Size(outerRadius, outerRadius), 0, isLargeArc, SweepDirection.Clockwise, true));
        fig.Segments.Add(new LineSegment(p3, true));
        fig.Segments.Add(new ArcSegment(p4, new System.Windows.Size(innerRadius, innerRadius), 0, isLargeArc, SweepDirection.Counterclockwise, true));

        var geom = new PathGeometry();
        geom.Figures.Add(fig);
        return new Path { Data = geom, IsHitTestVisible = false };
    }

    private static string TrimLabel(string text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        return text.Length <= maxLen ? text : text[..(maxLen - 1)] + "…";
    }
}
