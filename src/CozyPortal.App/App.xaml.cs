using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using CozyPortal.App.Interop;
using CozyPortal.App.Services;
using CozyPortal.App.Tray;
using CozyPortal.App.Windows;
using CozyPortal.Core.Models;
using CozyPortal.Core.Services;
using Application = System.Windows.Application;
using RoomThemeMode = CozyPortal.Core.Models.ThemeMode;

namespace CozyPortal.App;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;
    private ConfigService _configService = null!;
    private RoomConfig _config = null!;
    private RoomFileService _fileService = null!;
    private RoomFolderWatcher _folderWatcher = null!;
    private AppSearchService _searchService = null!;
    private PomodoroService _pomodoroService = null!;
    private WindowSwitcherService _windowSwitcher = null!;
    private ShortcutResolver _shortcutResolver = null!;
    private ShellThumbnailService _thumbnailService = null!;
    private TaskbarService _taskbarService = null!;
    private GlobalInputHook _inputHook = null!;
    private TrayManager _tray = null!;
    private RoomWindow _roomWindow = null!;
    private WheelWindow _wheelWindow = null!;
    private CozyStartWindow _startWindow = null!;
    private DispatcherTimer _autoThemeTimer = null!;
    private DispatcherTimer _dockStatusTimer = null!;
    private Dictionary<string, int> _lastDockCounts = new();
    private ResolvedTheme _lastResolvedTheme;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? Array.Empty<string>();
        var allowPreview = args.Any(a => a.StartsWith("--preview", StringComparison.OrdinalIgnoreCase));

        _singleInstanceMutex = new Mutex(true, "CozyPortal_SingleInstance_Mutex_v1", out var createdNew);
        if (!createdNew && !allowPreview)
        {
            System.Windows.MessageBox.Show("CozyPortal 已在系統匣執行中！按 Alt + Space 即可叫出任意門輪盤。", "CozyPortal");
            Shutdown();
            return;
        }

        _configService = new ConfigService();
        _config = _configService.LoadOrCreate();
        EnsureSkinGuideFile();

        // Support clean CLI theme override for visual verification or shortcuts
        if (args.Contains("--theme=night", StringComparer.OrdinalIgnoreCase))
        {
            _config.ThemeMode = RoomThemeMode.Night;
        }
        else if (args.Contains("--theme=day", StringComparer.OrdinalIgnoreCase))
        {
            _config.ThemeMode = RoomThemeMode.Day;
        }

        _fileService = new RoomFileService(_config);
        _folderWatcher = new RoomFolderWatcher();
        _searchService = new AppSearchService();
        _pomodoroService = new PomodoroService();
        _windowSwitcher = new WindowSwitcherService();
        _shortcutResolver = new ShortcutResolver();
        _thumbnailService = new ShellThumbnailService();
        _taskbarService = new TaskbarService();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => _taskbarService.RestoreOriginal();
        SessionEnding += (_, _) => _taskbarService.RestoreOriginal();
        _inputHook = new GlobalInputHook
        {
            TriggerMode = _config.HotkeyMode,
            ShakeToSummonEnabled = _config.ShakeToSummonEnabled,
            ReplaceWindowsKey = _config.ReplaceWindowsKey
        };
        _lastResolvedTheme = ConfigService.ResolveTheme(_config.ThemeMode);

        // Background index Start Menu apps AND silently pre-warm their icons in RAM -> instant '+' picker!
        _ = Task.Run(() =>
        {
            _searchService.RebuildAppIndex();
            var apps = _searchService.GetAllApps();
            _thumbnailService.PrewarmAppIcons(apps.Select(a => a.TargetPath), maxCount: 70);
        });

        _roomWindow = new RoomWindow(_thumbnailService, _windowSwitcher, BuildStateSnapshot);
        _wheelWindow = new WheelWindow(
            _windowSwitcher,
            _searchService,
            BuildStateSnapshot,
            (sx, sy, diameter) => _roomWindow.CapturePeekCrop(sx, sy, diameter),
            HitTestRoomAtScreenPoint);
        _startWindow = new CozyStartWindow(
            _searchService,
            _thumbnailService,
            _windowSwitcher,
            _shortcutResolver,
            BuildStateSnapshot);

        _tray = new TrayManager();

        WireEvents();

        _folderWatcher.WatchConfig(_config);
        _inputHook.Start();

        _autoThemeTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _autoThemeTimer.Tick += (_, _) =>
        {
            var resolved = ConfigService.ResolveTheme(_config.ThemeMode);
            if (resolved != _lastResolvedTheme)
            {
                _lastResolvedTheme = resolved;
                BroadcastState();
            }
        };
        _autoThemeTimer.Start();

        // Lightweight 1.6s background check for running Dock app indicator dots (pushes ONLY when counts change!)
        _dockStatusTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1600) };
        _dockStatusTimer.Tick += (_, _) => RefreshDockRunningCountsAsync();
        _dockStatusTimer.Start();

        _roomWindow.Show();
        ApplyTaskbarSetting();
        UpdateTrayVisuals();

        if (args.Contains("--preview-wheel", StringComparer.OrdinalIgnoreCase))
        {
            var cx = (int)(SystemParameters.PrimaryScreenWidth * 0.5);
            var cy = (int)(SystemParameters.PrimaryScreenHeight * 0.5);
            _wheelWindow.SummonAtScreenPoint(cx, cy, isPortalDropMode: false, clickMode: true);
            _wheelWindow.PreviewExpandSectorForDemo(6); // Expand Studio ring for crisp visual preview
        }
        else if (args.Contains("--preview-drop", StringComparer.OrdinalIgnoreCase))
        {
            var cx = (int)(SystemParameters.PrimaryScreenWidth * 0.5);
            var cy = (int)(SystemParameters.PrimaryScreenHeight * 0.5);
            _wheelWindow.SummonAtScreenPoint(cx, cy, isPortalDropMode: true, clickMode: true);
        }
        else if (args.Contains("--preview-start", StringComparer.OrdinalIgnoreCase))
        {
            _startWindow.OpenStart();
        }
        else
        {
            _tray.ShowBalloon("CozyPortal 已啟動", "短按或長按 Alt + Space 開啟輪盤；拖檔輕晃滑鼠即可隔空投遞房間");
        }
    }

    private void WireEvents()
    {
        // Global Hotkey -> WheelWindow (supports Tap-to-Lock, Hold-Flick-Release & Shake-to-Summon!)
        _inputHook.TriggerActivated += (x, y, isPortalDrop) =>
        {
            Dispatcher.BeginInvoke(() => _wheelWindow.SummonAtScreenPoint(x, y, isPortalDropMode: isPortalDrop, clickMode: false));
        };
        _inputHook.TriggerTapped += () =>
        {
            Dispatcher.BeginInvoke(() => _wheelWindow.LockClickMode());
        };
        _inputHook.TriggerHoldReleased += () =>
        {
            Dispatcher.BeginInvoke(() => _wheelWindow.ReleaseAndExecute());
        };
        _inputHook.CancelPressed += () =>
        {
            Dispatcher.BeginInvoke(() => _wheelWindow.CancelAndHide());
        };
        _inputHook.PeekModeChanged += active =>
        {
            Dispatcher.BeginInvoke(() => _wheelWindow.SetPeekMode(active));
        };
        _inputHook.SoloWinKeyPressed += () =>
        {
            Dispatcher.BeginInvoke(() => _startWindow.ToggleOpen());
        };

        _startWindow.OpenTargetRequested += path => AppSearchService.Launch(path);
        _startWindow.ShowDesktopRequested += () =>
        {
            var showed = SystemUtilityService.ToggleShowDesktop(_windowSwitcher);
            _roomWindow.PushToast(showed ? "已回到 CozyPortal 房間桌面" : "已還原先前視窗");
        };
        _startWindow.OpenZoneRequested += zoneId =>
        {
            var zone = _fileService.FindZone(zoneId);
            if (zone is not null && !string.IsNullOrWhiteSpace(zone.FolderPath))
            {
                AppSearchService.Launch(zone.FolderPath);
            }
        };
        _startWindow.CycleThemeRequested += CycleThemeMode;
        _startWindow.OpenSettingsRequested += OpenSettingsDialog;
        _startWindow.PowerActionRequested += ExecutePowerAction;

        _wheelWindow.VisibilityChanged += visible => _inputHook.SetWheelVisible(visible);

        // RoomWindow direct events
        _roomWindow.FilesDroppedOnZone += (zoneId, paths) => HandleZoneDrop(zoneId, paths, "room");
        _roomWindow.OpenFileRequested += HandleSmartOpenFile;
        _roomWindow.OpenFileNewInstanceRequested += path => AppSearchService.Launch(path);
        _roomWindow.OpenFolderRequested += path => AppSearchService.Launch(path);
        _roomWindow.TrashFileRequested += path => HandleZoneDrop("trash", new[] { path }, "room");
        _roomWindow.OpenRecycleBinRequested += SystemUtilityService.OpenRecycleBin;
        _roomWindow.CycleThemeRequested += CycleThemeMode;
        _roomWindow.CycleTaskbarRequested += CycleTaskbarMode;
        _roomWindow.OpenSettingsRequested += OpenSettingsDialog;
        _roomWindow.PowerActionRequested += ExecutePowerAction;
        _roomWindow.PinAppsRequested += PinAppsToDock;
        _roomWindow.BrowseToTargetRequested += BrowseToTarget;
        _roomWindow.CopyFileToZoneRequested += (zoneId, path) => HandleCopyToZone(zoneId, new[] { path });
        _roomWindow.RemoveFileFromZoneRequested += (zoneId, fileName) =>
        {
            var (_, msg) = _fileService.RemoveFromZone(zoneId, fileName);
            BroadcastState();
            _roomWindow.PushToast(msg);
        };
        _roomWindow.UnpinAppRequested += UnpinAppFromDock;
        _roomWindow.DockAppClicked += HandleDockAppClick;
        _roomWindow.DockAppNewWindowRequested += HandleDockAppNewWindow;
        _roomWindow.ActivateWindowRequested += handleVal =>
        {
            if (handleVal != 0) WindowSwitcherService.ActivateWindow(new IntPtr(handleVal));
        };
        _roomWindow.RequestInstalledApps += () =>
        {
            var apps = _searchService.GetAllApps();
            if (apps.Count == 0)
            {
                _searchService.RebuildAppIndex();
                apps = _searchService.GetAllApps();
            }
            _roomWindow.PushInstalledApps(apps);
        };
        _roomWindow.ToggleRainRequested += ToggleRainAmbience;
        _roomWindow.TogglePomodoroRequested += () => _pomodoroService.ToggleStartPause();
        _roomWindow.UndoRequested += PerformUndo;
        _roomWindow.SummonWheelRequested += SummonWheelClickMode;
        _roomWindow.StickyNoteUpdated += UpdateStickyNote;
        _roomWindow.StickyNoteAdded += AddStickyNote;
        _roomWindow.StickyNoteEdited += EditStickyNote;
        _roomWindow.StickyNoteDeleted += DeleteStickyNote;
        _roomWindow.BookshelfLayoutSaved += SaveBookshelfLayout;
        _roomWindow.HitboxesReported += UpdateZoneHitboxes;

        // WheelWindow portal events
        _wheelWindow.PortalFilesDropped += (zoneId, paths, origin) => HandleZoneDrop(zoneId, paths, origin);
        _wheelWindow.OpenFileRequested += HandleSmartOpenFile;
        _wheelWindow.OpenZoneFolderRequested += zoneId =>
        {
            var zone = _fileService.FindZone(zoneId);
            if (zone is not null && !string.IsNullOrWhiteSpace(zone.FolderPath))
            {
                AppSearchService.Launch(zone.FolderPath);
            }
        };
        _wheelWindow.SettingActionRequested += HandleSettingAction;
        _wheelWindow.ToolActionRequested += HandleToolAction;

        // Folder watcher & Pomodoro
        _folderWatcher.FoldersChanged += () => Dispatcher.BeginInvoke(BroadcastState);
        _pomodoroService.StateChanged += pState => Dispatcher.BeginInvoke(() => _roomWindow.PushPomodoro(pState));
        _pomodoroService.SessionCompleted += wasBreak => Dispatcher.BeginInvoke(() =>
        {
            _tray.ShowBalloon("CozyPortal 番茄鐘", wasBreak ? "休息結束，準備下一段專注！" : "專注完成！喝口水休息 5 分鐘吧");
            BroadcastState();
        });

        // System Tray events
        _tray.SummonWheelClicked += SummonWheelClickMode;
        _tray.ToggleRoomClicked += () =>
        {
            if (_roomWindow.IsVisible) _roomWindow.Hide();
            else _roomWindow.Show();
            UpdateTrayVisuals();
        };
        _tray.UndoClicked += PerformUndo;
        _tray.ThemeSelected += mode =>
        {
            _config.ThemeMode = mode;
            _lastResolvedTheme = ConfigService.ResolveTheme(_config.ThemeMode);
            _configService.Save(_config);
            BroadcastState();
        };
        _tray.TaskbarModeSelected += mode =>
        {
            _config.TaskbarMode = mode;
            _configService.Save(_config);
            ApplyTaskbarSetting();
            BroadcastState();
        };
        _tray.ToggleRainClicked += ToggleRainAmbience;
        _tray.ToggleDesktopIconsClicked += SystemUtilityService.ToggleDesktopIcons;
        _tray.OpenWorkspaceClicked += () => AppSearchService.Launch(_config.WorkspaceRoot);
        _tray.SettingsClicked += OpenSettingsDialog;
        _tray.PowerActionClicked += ExecutePowerAction;
        _tray.ExitClicked += ExitApp;
    }

    private void SummonWheelClickMode()
    {
        NativeMethods.GetCursorPos(out var pt);
        _wheelWindow.SummonAtScreenPoint(pt.X, pt.Y, isPortalDropMode: false, clickMode: true);
    }

    private void HandleZoneDrop(string zoneId, IReadOnlyList<string> paths, string origin)
    {
        var result = _fileService.HandleDrop(zoneId, paths);
        if (!result.Success)
        {
            _roomWindow.PushToast(result.ErrorMessage ?? "檔案處理失敗");
            return;
        }

        _roomWindow.PushDropFx(new DropFxPayload(result.ZoneId, result.EffectType, result.FileNames, origin));
        BroadcastState();

        var verb = result.EffectType switch
        {
            "shelve" => "已收入書櫃",
            "pin" => "已釘上軟木塞板",
            "inbox" => "已放入 Inbox",
            "trash" => "已送入資源回收筒",
            _ => "已處理"
        };
        _roomWindow.PushToast($"{verb}：{string.Join(", ", result.FileNames.Take(2))}{(result.FileNames.Count > 2 ? $" 等 {result.FileNames.Count} 項" : "")}");
    }

    private void HandleSettingAction(string action)
    {
        switch (action)
        {
            case "theme": CycleThemeMode(); break;
            case "desktop":
                var showed = SystemUtilityService.ToggleShowDesktop(_windowSwitcher);
                _roomWindow.PushToast(showed ? "已回到 CozyPortal 房間桌面" : "已還原先前視窗");
                break;
            case "taskbar": CycleTaskbarMode(); break;
            case "power": OpenPowerMenuDialog(); break;
            case "rain": ToggleRainAmbience(); break;
            case "mute": SystemUtilityService.ToggleMute(); break;
            case "volup": SystemUtilityService.VolumeStep(true); break;
            case "voldown": SystemUtilityService.VolumeStep(false); break;
            case "icons": SystemUtilityService.ToggleDesktopIcons(); break;
            case "wifi": SystemUtilityService.OpenWindowsSettings("ms-settings:network-wifi"); break;
            case "lock": SystemUtilityService.LockScreen(); break;
        }
    }

    private void HandleToolAction(string action)
    {
        switch (action)
        {
            case "screenshot":
                var captureWin = new RegionCaptureWindow();
                captureWin.RegionCaptured += pngBytes =>
                {
                    var savedPath = _fileService.SaveScreenshotToCorkboard(pngBytes);
                    var name = Path.GetFileName(savedPath);
                    _roomWindow.PushDropFx(new DropFxPayload("corkboard", "pin", new[] { name }, "tool"));
                    BroadcastState();
                    _roomWindow.PushToast($"截圖已釘上軟木塞板：{name}");
                };
                captureWin.Show();
                captureWin.Activate();
                break;

            case "colorpicker":
                var picker = new ColorPickerWindow();
                picker.ColorPicked += hex => _roomWindow.PushToast($"已複製色碼：{hex}");
                picker.Show();
                picker.Activate();
                break;

            case "quicknote":
                var noteWin = new QuickNoteWindow(_config.StickyNoteText);
                noteWin.UpdateBoardStickyRequested += UpdateStickyNote;
                noteWin.PinAsNewFileRequested += text =>
                {
                    var path = _fileService.CreateQuickNote(text, "corkboard");
                    var name = Path.GetFileName(path);
                    _roomWindow.PushDropFx(new DropFxPayload("corkboard", "pin", new[] { name }, "tool"));
                    BroadcastState();
                    _roomWindow.PushToast($"已釘上新筆記：{name}");
                };
                noteWin.Show();
                noteWin.Activate();
                break;

            case "pomodoro":
                _pomodoroService.ToggleStartPause();
                var st = _pomodoroService.CurrentState;
                _roomWindow.PushToast(st.IsRunning ? "番茄鐘專注開始！" : "番茄鐘已暫停");
                break;

            case "undo":
                PerformUndo();
                break;
        }
    }

    private void OpenPowerMenuDialog()
    {
        var win = new PowerMenuWindow();
        win.PowerActionConfirmed += ExecutePowerAction;
        win.Show();
        win.Activate();
    }

    private void ExecutePowerAction(string action)
    {
        switch (action.ToLowerInvariant())
        {
            case "open-menu":
                OpenPowerMenuDialog();
                break;
            case "sleep":
                SystemUtilityService.SleepPc();
                break;
            case "lock":
                SystemUtilityService.LockScreen();
                break;
            case "restart":
                _taskbarService.RestoreOriginal();
                SystemUtilityService.RestartPc();
                break;
            case "shutdown":
                _taskbarService.RestoreOriginal();
                SystemUtilityService.ShutdownPc();
                break;
        }
    }

    private void CycleTaskbarMode()
    {
        _config.TaskbarMode = _config.TaskbarMode switch
        {
            TaskbarMode.Normal => TaskbarMode.AutoHide,
            TaskbarMode.AutoHide => TaskbarMode.Hidden,
            _ => TaskbarMode.Normal
        };
        _configService.Save(_config);
        ApplyTaskbarSetting();
        BroadcastState();

        var label = _config.TaskbarMode switch
        {
            TaskbarMode.AutoHide => "工作列已切換為「自動隱藏」（100% 全螢幕房間）",
            TaskbarMode.Hidden => "工作列已「徹底隱藏」（關閉程式會自動還原）",
            _ => "已還原 Windows 原本工作列"
        };
        _roomWindow.PushToast(label);
    }

    private void ApplyTaskbarSetting()
    {
        _taskbarService.Apply(_config.TaskbarMode);
        _roomWindow.PositionToScreen(coverTaskbar: _config.TaskbarMode != TaskbarMode.Normal);
    }

    private void BrowseToTarget(string target)
    {
        var isDock = string.Equals(target, "dock", StringComparison.OrdinalIgnoreCase);
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = isDock ? "選擇要釘選到房間 Dock 的應用程式或捷徑" : $"選擇要加入到 {target} 的檔案或應用程式",
            Filter = isDock
                ? "應用程式與捷徑 (*.lnk;*.exe;*.url)|*.lnk;*.exe;*.url|所有檔案 (*.*)|*.*"
                : "所有檔案 (*.*)|*.*|應用程式與捷徑 (*.lnk;*.exe;*.url)|*.lnk;*.exe;*.url",
            Multiselect = true,
            DereferenceLinks = false
        };
        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0) return;

        if (isDock)
        {
            PinAppsToDock(dlg.FileNames);
        }
        else
        {
            HandleCopyToZone(target, dlg.FileNames);
        }
    }

    private void HandleCopyToZone(string zoneId, IReadOnlyList<string> paths)
    {
        var result = _fileService.CopyToZone(zoneId, paths);
        if (!result.Success)
        {
            _roomWindow.PushToast(result.ErrorMessage ?? "加入失敗");
            return;
        }

        _roomWindow.PushDropFx(new DropFxPayload(result.ZoneId, result.EffectType, result.FileNames, "room"));
        BroadcastState();

        var verb = result.ZoneId.ToLowerInvariant() switch
        {
            "bookshelf" => "已加入書櫃",
            "corkboard" => "已釘上軟木塞板",
            "inbox" => "已放入 Inbox 收件匣",
            _ => "已加入房間"
        };
        _roomWindow.PushToast($"{verb}：{string.Join(", ", result.FileNames.Take(2))}");
    }

    private void HandleSmartOpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        var ext = Path.GetExtension(path);
        var isAppShortcut = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase);

        if (isAppShortcut)
        {
            var title = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileName(path);
            var pseudoApp = new PinnedAppItem(path, title, path);
            var matches = _windowSwitcher.FindMatchingWindows(pseudoApp, _shortcutResolver);

            if (matches.Count == 1)
            {
                WindowSwitcherService.ActivateWindow(matches[0].Handle);
                return;
            }

            if (matches.Count >= 2)
            {
                var options = matches.Select(w => new DockWindowOption(w.Handle.ToInt64(), w.Title, w.ProcessName)).ToList();
                _roomWindow.PushDockWindowPicker(new DockWindowPickerPayload(path, title, path, options));
                return;
            }
        }

        AppSearchService.Launch(path);
    }

    private void HandleDockAppClick(string appId)
    {
        var app = _config.PinnedApps.FirstOrDefault(a => a.Id.Equals(appId, StringComparison.OrdinalIgnoreCase));
        if (app is null) return;

        var matches = _windowSwitcher.FindMatchingWindows(app, _shortcutResolver);
        if (matches.Count == 0)
        {
            AppSearchService.Launch(app.TargetPath);
            return;
        }

        if (matches.Count == 1)
        {
            WindowSwitcherService.ActivateWindow(matches[0].Handle);
            return;
        }

        var options = matches.Select(w => new DockWindowOption(w.Handle.ToInt64(), w.Title, w.ProcessName)).ToList();
        _roomWindow.PushDockWindowPicker(new DockWindowPickerPayload(app.Id, app.Title, app.TargetPath, options));
    }

    private void HandleDockAppNewWindow(string idOrPath)
    {
        var app = _config.PinnedApps.FirstOrDefault(a => a.Id.Equals(idOrPath, StringComparison.OrdinalIgnoreCase));
        if (app is not null)
        {
            AppSearchService.Launch(app.TargetPath);
            return;
        }

        // Also supports "＋ 開啟新視窗" when the window picker was triggered from Bookshelf / Corkboard / Inbox!
        if (!string.IsNullOrWhiteSpace(idOrPath) && File.Exists(idOrPath))
        {
            AppSearchService.Launch(idOrPath);
        }
    }

    private void RefreshDockRunningCountsAsync()
    {
        if (!_roomWindow.IsVisible || _config.PinnedApps.Count == 0) return;
        var pinnedSnapshot = _config.PinnedApps.ToList();

        _ = Task.Run(() =>
        {
            var open = _windowSwitcher.GetOpenWindows(maxCount: 48, captureThumbnails: false);
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in pinnedSnapshot)
            {
                counts[app.Id] = open.Count(w => _shortcutResolver.MatchesWindow(app, w));
            }

            // Only notify frontend if at least one count actually changed!
            var changed = counts.Count != _lastDockCounts.Count
                || counts.Any(kv => !_lastDockCounts.TryGetValue(kv.Key, out var oldVal) || oldVal != kv.Value);

            if (changed)
            {
                _lastDockCounts = counts;
                Dispatcher.BeginInvoke(() => _roomWindow.PushDockCounts(counts));
            }
        });
    }

    private void PinAppsToDock(IReadOnlyList<string> paths)
    {
        var added = 0;
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (_config.PinnedApps.Any(a => a.TargetPath.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;

            var title = Path.GetFileNameWithoutExtension(path);
            if (string.IsNullOrWhiteSpace(title)) title = Path.GetFileName(path);

            _config.PinnedApps.Add(new PinnedAppItem(Guid.NewGuid().ToString("N")[..8], title, path));
            added++;
        }

        if (added > 0)
        {
            _config.ShowAppDock = true;
            _configService.Save(_config);
            BroadcastState();
            _roomWindow.PushToast($"已將 {added} 個應用程式釘選至房間 Dock");
        }
    }

    private void UnpinAppFromDock(string id)
    {
        var removed = _config.PinnedApps.RemoveAll(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            _configService.Save(_config);
            BroadcastState();
            _roomWindow.PushToast("已從房間 Dock 移除應用程式");
        }
    }

    private void CycleThemeMode()
    {
        var current = ConfigService.ResolveTheme(_config.ThemeMode);
        _config.ThemeMode = current switch
        {
            ResolvedTheme.Day => RoomThemeMode.Sunset,
            ResolvedTheme.Sunset => RoomThemeMode.Night,
            _ => RoomThemeMode.Day
        };
        _lastResolvedTheme = ConfigService.ResolveTheme(_config.ThemeMode);
        _configService.Save(_config);
        BroadcastState();
    }

    private void ToggleRainAmbience()
    {
        _config.AmbientRainEnabled = !_config.AmbientRainEnabled;
        _configService.Save(_config);
        BroadcastState();
    }

    private void UpdateStickyNote(string text)
    {
        var cleaned = string.IsNullOrWhiteSpace(text) ? "drink water ♡" : text.Trim();
        _config.StickyNoteText = cleaned;
        if (_config.StickyNotes.Count > 0)
        {
            var first = _config.StickyNotes[0];
            _config.StickyNotes[0] = first with { Text = cleaned };
        }
        else
        {
            _config.StickyNotes.Add(new StickyNoteItem(Guid.NewGuid().ToString("N")[..8], cleaned, "#FFF19E", -2.8));
        }
        _configService.Save(_config);
        BroadcastState();
    }

    private void AddStickyNote(string text, string color)
    {
        if (_config.StickyNotes.Count >= 8)
        {
            _roomWindow.PushToast("留言板最多可貼 8 張便利貼");
            return;
        }
        var tilt = ((_config.StickyNotes.Count % 5) - 2) * 1.4;
        var note = new StickyNoteItem(
            Id: Guid.NewGuid().ToString("N")[..8],
            Text: string.IsNullOrWhiteSpace(text) ? "新便利貼..." : text.Trim(),
            Color: string.IsNullOrWhiteSpace(color) ? "#FFF19E" : color,
            TiltDeg: tilt);
        _config.StickyNotes.Add(note);
        _configService.Save(_config);
        BroadcastState();
    }

    private void EditStickyNote(string id, string? text, string? color)
    {
        var idx = _config.StickyNotes.FindIndex(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        var cur = _config.StickyNotes[idx];
        var nextText = text is not null ? (string.IsNullOrWhiteSpace(text) ? "空白紙條" : text.Trim()) : cur.Text;
        var nextColor = !string.IsNullOrWhiteSpace(color) ? color : cur.Color;
        _config.StickyNotes[idx] = cur with { Text = nextText, Color = nextColor };
        if (idx == 0) _config.StickyNoteText = nextText;

        _configService.Save(_config);
        BroadcastState();
    }

    private void DeleteStickyNote(string id)
    {
        var removed = _config.StickyNotes.RemoveAll(n => n.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            _config.StickyNoteText = _config.StickyNotes.FirstOrDefault()?.Text ?? string.Empty;
            _configService.Save(_config);
            BroadcastState();
            _roomWindow.PushToast("已撕下便利貼");
        }
    }

    private void SaveBookshelfLayout(Dictionary<string, BookshelfPlacement> layout)
    {
        _config.BookshelfLayout = new Dictionary<string, BookshelfPlacement>(layout, StringComparer.OrdinalIgnoreCase);
        _configService.Save(_config);
        BroadcastState();
    }

    private void UpdateZoneHitboxes(Dictionary<string, NormalizedRect> hitboxes)
    {
        foreach (var (zoneId, rect) in hitboxes)
        {
            var zone = _fileService.FindZone(zoneId);
            if (zone is not null) zone.Hitbox = rect;
        }
    }

    private string? HitTestRoomAtScreenPoint(int screenX, int screenY)
    {
        var (nx, ny) = _roomWindow.ScreenToNormalized(screenX, screenY);
        if (nx < 0 || ny < 0 || nx > 1 || ny > 1) return null;
        return _fileService.HitTestZone(nx, ny);
    }

    private void PerformUndo()
    {
        var (ok, msg) = _fileService.UndoLastAction();
        BroadcastState();
        _roomWindow.PushToast(msg);
    }

    private void OpenSettingsDialog()
    {
        var dlg = new SettingsWindow(_config, _configService.DiscoverSkins(_config));
        dlg.ConfigSaved += () =>
        {
            _configService.Save(_config);
            _inputHook.TriggerMode = _config.HotkeyMode;
            _inputHook.ShakeToSummonEnabled = _config.ShakeToSummonEnabled;
            _inputHook.ReplaceWindowsKey = _config.ReplaceWindowsKey;
            _lastResolvedTheme = ConfigService.ResolveTheme(_config.ThemeMode);
            ApplyTaskbarSetting();
            _folderWatcher.WatchConfig(_config);
            BroadcastState();
        };
        dlg.Show();
        dlg.Activate();
    }

    private RoomStateSnapshot BuildStateSnapshot()
    {
        return new RoomStateSnapshot(
            Config: _config,
            ResolvedTheme: ConfigService.ResolveTheme(_config.ThemeMode),
            Zones: _fileService.GetAllZoneSnapshots(),
            Pomodoro: _pomodoroService.CurrentState,
            CanUndo: _fileService.CanUndo,
            LastUndoDescription: _fileService.LastUndoDescription,
            Skins: _configService.DiscoverSkins(_config));
    }

    private void BroadcastState()
    {
        var snapshot = BuildStateSnapshot();
        _roomWindow.PushState(snapshot);
        UpdateTrayVisuals();
    }

    private void UpdateTrayVisuals()
    {
        _tray.UpdateState(
            _fileService.CanUndo,
            _fileService.LastUndoDescription,
            _roomWindow.IsVisible,
            _config.AmbientRainEnabled);
    }

    private void EnsureSkinGuideFile()
    {
        try
        {
            var skinsDir = Path.Combine(_config.WorkspaceRoot, "custom_skins");
            Directory.CreateDirectory(skinsDir);
            var readmePath = Path.Combine(skinsDir, "README_SKINS.txt");
            if (!File.Exists(readmePath))
            {
                File.WriteAllText(readmePath, """
CozyPortal 自訂房間外觀皮膚（Custom Skins）說明
================================================
在這個資料夾內建立子資料夾（例如 my_studio/），放入：
1. background.jpg（白晝底圖，建議 16:9）
2. night.jpg（選填：同透視夜晚燈光底圖）
3. skin.json：
{
  "id": "my_studio",
  "name": "My Custom Studio",
  "author": "You",
  "backgroundImage": "background.jpg",
  "nightOverlayImage": "night.jpg"
}
""");
            }
        }
        catch { }
    }

    private void ExitApp()
    {
        _autoThemeTimer?.Stop();
        _dockStatusTimer?.Stop();
        _taskbarService?.Dispose();
        _inputHook?.Dispose();
        _folderWatcher?.Dispose();
        _pomodoroService?.Dispose();
        _tray?.Dispose();
        _startWindow?.Close();
        _wheelWindow?.Close();
        _roomWindow?.Close();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }
}
