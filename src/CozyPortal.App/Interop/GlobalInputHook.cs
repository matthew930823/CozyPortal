using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using CozyPortal.Core.Math;
using CozyPortal.Core.Models;

namespace CozyPortal.App.Interop;

public sealed class GlobalInputHook : IDisposable
{
    private const long TapThresholdMs = 210;
    private const double TapMaxMovePx = 26.0;
    private const long MouseSampleIntervalMs = 14; // ~70Hz max sampling in hook -> zero CPU/mouse lag

    private readonly NativeMethods.HookProc _keyboardProc;
    private readonly NativeMethods.HookProc _mouseProc;
    private readonly DispatcherTimer _watchdog;
    private readonly ShakeDetector _shakeDetector = new(minSegmentPx: 30, windowMs: 420, requiredReversals: 3);

    private IntPtr _keyboardHookId = IntPtr.Zero;
    private IntPtr _mouseHookId = IntPtr.Zero;

    private bool _triggerHeld;
    private bool _wheelVisibleExternal;
    private bool _peekHeld;
    private long _triggerStartTick;
    private int _triggerStartX;
    private int _triggerStartY;
    private bool _isLeftButtonDown;
    private long _lastMouseSampleMs;
    private bool _winKeyDown;
    private bool _winComboUsed;
    private bool _disposed;

    public HotkeyTriggerMode TriggerMode { get; set; } = HotkeyTriggerMode.AltSpace;
    public bool ShakeToSummonEnabled { get; set; } = true;
    public bool ReplaceWindowsKey { get; set; } = true;

    public void SetWheelVisible(bool visible)
    {
        _wheelVisibleExternal = visible;
        if (!visible)
        {
            _peekHeld = false;
        }
    }

    public event Action<int, int, bool>? TriggerActivated;
    public event Action? TriggerTapped;
    public event Action? TriggerHoldReleased;
    public event Action? CancelPressed;
    public event Action<bool>? PeekModeChanged;
    public event Action? SoloWinKeyPressed;

    public GlobalInputHook()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
        _watchdog = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _watchdog.Tick += OnWatchdogTick;
    }

    public void Start()
    {
        if (_keyboardHookId != IntPtr.Zero) return;

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);

        _keyboardHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
        _mouseHookId = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
        _watchdog.Start();
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();
            var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            var vk = (int)kb.vkCode;
            var isDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
            var isUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;
            var isInjected = (kb.flags & NativeMethods.LLKHF_INJECTED) != 0;

            // 0. Safe Solo-Win Key Replacement (preserves Win+E, Win+V, Win+L, Win+Shift+S, Win+Arrow!)
            if (ReplaceWindowsKey && !isInjected && vk != NativeMethods.VK_MASK_DUMMY)
            {
                var isWinKey = vk == NativeMethods.VK_LWIN || vk == NativeMethods.VK_RWIN;
                if (isWinKey)
                {
                    if (isDown && !_winKeyDown)
                    {
                        _winKeyDown = true;
                        _winComboUsed = NativeMethods.IsCtrlDown() || NativeMethods.IsAltDown() || NativeMethods.IsShiftDown();
                    }
                    else if (isUp && _winKeyDown)
                    {
                        _winKeyDown = false;
                        var wasCombo = _winComboUsed;
                        _winComboUsed = false;
                        if (!wasCombo && !_triggerHeld)
                        {
                            // Swallow physical Win UP and atomically inject [0xE8 down -> 0xE8 up -> Win up]
                            // so Explorer cleanly cancels the native Start Menu while releasing Win state!
                            NativeMethods.SendMaskAndReleaseWin((ushort)vk);
                            DispatchAsync(() => SoloWinKeyPressed?.Invoke());
                            return new IntPtr(1);
                        }
                    }
                }
                else if (_winKeyDown && isDown)
                {
                    // Another key pressed while Win is held -> native Win+combo shortcut; do NOT hijack!
                    _winComboUsed = true;
                }
            }

            // 1. Drag-Aware Instant Portal Drop: single Space tap while dragging a file!
            if (isDown && vk == NativeMethods.VK_SPACE && _isLeftButtonDown && !_wheelVisibleExternal)
            {
                if (NativeMethods.FindWindow("SysDragImage", null) != IntPtr.Zero)
                {
                    NativeMethods.GetCursorPos(out var pt);
                    DispatchAsync(() => TriggerActivated?.Invoke(pt.X, pt.Y, true));
                    return new IntPtr(1);
                }
            }

            // 2. Primary Trigger Modes
            if (TriggerMode == HotkeyTriggerMode.AltSpace)
            {
                if (isDown && vk == NativeMethods.VK_SPACE && NativeMethods.IsAltDown())
                {
                    if (!_triggerHeld)
                    {
                        ActivateTrigger(isPortalDrop: _isLeftButtonDown);
                    }
                    return new IntPtr(1);
                }

                if (isUp && _triggerHeld && (vk == NativeMethods.VK_SPACE || vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU || vk == NativeMethods.VK_MENU))
                {
                    ReleaseTrigger();
                }
            }
            else if (TriggerMode == HotkeyTriggerMode.CtrlAlt)
            {
                if (isDown && (vk == NativeMethods.VK_LCONTROL || vk == NativeMethods.VK_RCONTROL || vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU))
                {
                    var ctrl = (vk == NativeMethods.VK_LCONTROL || vk == NativeMethods.VK_RCONTROL) || NativeMethods.IsCtrlDown();
                    var alt = (vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU) || NativeMethods.IsAltDown();
                    if (ctrl && alt && !_triggerHeld)
                    {
                        ActivateTrigger(isPortalDrop: _isLeftButtonDown);
                    }
                }
                else if (isUp && _triggerHeld && (vk == NativeMethods.VK_LCONTROL || vk == NativeMethods.VK_RCONTROL || vk == NativeMethods.VK_LMENU || vk == NativeMethods.VK_RMENU))
                {
                    ReleaseTrigger();
                }
            }

            // 3. Secondary controls while Wheel is visible
            if (_triggerHeld || _wheelVisibleExternal)
            {
                if (vk == NativeMethods.VK_ESCAPE && isDown)
                {
                    _triggerHeld = false;
                    SetPeek(false);
                    DispatchAsync(() => CancelPressed?.Invoke());
                }
                else if (vk == NativeMethods.VK_SPACE && TriggerMode != HotkeyTriggerMode.AltSpace)
                {
                    if (isDown && !_peekHeld) SetPeek(true);
                    else if (isUp && _peekHeld) SetPeek(false);
                }
            }
        }

        return NativeMethods.CallNextHookEx(_keyboardHookId, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();

            // Fast O(1) tracking of Left Button state (zero GetAsyncKeyState syscalls on WM_MOUSEMOVE!)
            if (msg == 0x0201 /* WM_LBUTTONDOWN */)
            {
                _isLeftButtonDown = true;
                if (_winKeyDown) _winComboUsed = true;
                _shakeDetector.Reset();
            }
            else if (msg == NativeMethods.WM_RBUTTONDOWN)
            {
                if (_winKeyDown) _winComboUsed = true;
            }
            else if (msg == 0x0202 /* WM_LBUTTONUP */)
            {
                _isLeftButtonDown = false;
                _shakeDetector.Reset();
            }
            else if (msg == 0x0200 /* WM_MOUSEMOVE */)
            {
                // ZERO Win32 calls during normal movement! Only run pure integer shake math at <=70Hz while LBUTTON held.
                if (_isLeftButtonDown && ShakeToSummonEnabled && !_wheelVisibleExternal)
                {
                    var now = Environment.TickCount64;
                    if (now - _lastMouseSampleMs >= MouseSampleIntervalMs)
                    {
                        _lastMouseSampleMs = now;
                        var ptX = Marshal.ReadInt32(lParam);     // MSLLHOOKSTRUCT.pt.X (offset 0, zero struct copy)
                        var ptY = Marshal.ReadInt32(lParam, 4);  // MSLLHOOKSTRUCT.pt.Y (offset 4)
                        if (_shakeDetector.FeedSample(ptX, now))
                        {
                            // Only check SysDragImage off-hook on the rare instant a real 3-reversal shake occurs!
                            DispatchAsync(() =>
                            {
                                if (NativeMethods.FindWindow("SysDragImage", null) != IntPtr.Zero)
                                {
                                    TriggerActivated?.Invoke(ptX, ptY, true);
                                }
                            });
                        }
                    }
                }
            }
            else if (TriggerMode == HotkeyTriggerMode.MiddleMouse)
            {
                if (msg == NativeMethods.WM_MBUTTONDOWN && !_triggerHeld)
                {
                    ActivateTrigger(isPortalDrop: _isLeftButtonDown);
                    return new IntPtr(1);
                }
                if (msg == NativeMethods.WM_MBUTTONUP && _triggerHeld)
                {
                    ReleaseTrigger();
                    return new IntPtr(1);
                }
            }
            else if (TriggerMode == HotkeyTriggerMode.XButton1)
            {
                var mouseData = (uint)Marshal.ReadInt32(lParam, 8);
                var xBtn = (mouseData >> 16) & 0xFFFF;
                if (xBtn == 1)
                {
                    if (msg == NativeMethods.WM_XBUTTONDOWN && !_triggerHeld)
                    {
                        ActivateTrigger(isPortalDrop: _isLeftButtonDown);
                        return new IntPtr(1);
                    }
                    if (msg == NativeMethods.WM_XBUTTONUP && _triggerHeld)
                    {
                        ReleaseTrigger();
                        return new IntPtr(1);
                    }
                }
            }
            else if ((_triggerHeld || _wheelVisibleExternal) && msg == NativeMethods.WM_MBUTTONDOWN)
            {
                SetPeek(!_peekHeld);
                return new IntPtr(1);
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
    }

    private void OnWatchdogTick(object? sender, EventArgs e)
    {
        if (_winKeyDown && !NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) && !NativeMethods.IsKeyDown(NativeMethods.VK_RWIN))
        {
            // Recovers cleanly if Win+L locked the workstation and swallowed physical Win KEYUP
            _winKeyDown = false;
            _winComboUsed = false;
        }

        if (!_triggerHeld) return;

        var stillHeld = TriggerMode switch
        {
            HotkeyTriggerMode.AltSpace => NativeMethods.IsAltDown() && NativeMethods.IsKeyDown(NativeMethods.VK_SPACE),
            HotkeyTriggerMode.CtrlAlt => NativeMethods.IsCtrlDown() && NativeMethods.IsAltDown(),
            HotkeyTriggerMode.MiddleMouse => NativeMethods.IsKeyDown(NativeMethods.VK_MBUTTON),
            HotkeyTriggerMode.XButton1 => NativeMethods.IsKeyDown(NativeMethods.VK_XBUTTON1),
            _ => false
        };

        if (!stillHeld)
        {
            ReleaseTrigger();
        }
    }

    private void ActivateTrigger(bool isPortalDrop)
    {
        _triggerHeld = true;
        _triggerStartTick = Environment.TickCount64;
        NativeMethods.GetCursorPos(out var pt);
        _triggerStartX = pt.X;
        _triggerStartY = pt.Y;
        var x = pt.X;
        var y = pt.Y;
        DispatchAsync(() => TriggerActivated?.Invoke(x, y, isPortalDrop));
    }

    private void ReleaseTrigger()
    {
        if (!_triggerHeld) return;
        _triggerHeld = false;

        var elapsedMs = Environment.TickCount64 - _triggerStartTick;
        NativeMethods.GetCursorPos(out var pt);
        var moved = double.Hypot(pt.X - _triggerStartX, pt.Y - _triggerStartY);

        if (elapsedMs < TapThresholdMs && moved < TapMaxMovePx)
        {
            DispatchAsync(() => TriggerTapped?.Invoke());
        }
        else
        {
            SetPeek(false);
            DispatchAsync(() => TriggerHoldReleased?.Invoke());
        }
    }

    private void SetPeek(bool active)
    {
        if (_peekHeld == active) return;
        _peekHeld = active;
        DispatchAsync(() => PeekModeChanged?.Invoke(active));
    }

    private static void DispatchAsync(Action action) => ThreadPool.QueueUserWorkItem(_ => action());

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdog.Stop();

        if (_keyboardHookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHookId);
            _keyboardHookId = IntPtr.Zero;
        }
        if (_mouseHookId != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookId);
            _mouseHookId = IntPtr.Zero;
        }
    }
}
