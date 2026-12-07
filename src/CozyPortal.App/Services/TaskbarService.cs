using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using CozyPortal.App.Interop;
using CozyPortal.Core.Models;

namespace CozyPortal.App.Services;

/// <summary>
/// Crash-safe Windows 11 Taskbar controller supporting Normal, AutoHide, and Hidden modes.
/// Captures the user's original taskbar state at startup and unconditionally restores it on exit or crash.
/// </summary>
public sealed class TaskbarService : IDisposable
{
    private readonly DispatcherTimer _keepHiddenTimer;
    private readonly int _originalAppBarState;
    private TaskbarMode _currentMode = TaskbarMode.Normal;
    private bool _modified;
    private bool _disposed;

    public TaskbarMode CurrentMode => _currentMode;

    public TaskbarService()
    {
        _originalAppBarState = QueryCurrentAppBarState();

        _keepHiddenTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1200)
        };
        _keepHiddenTimer.Tick += (_, _) =>
        {
            if (_currentMode == TaskbarMode.Hidden)
            {
                SetAllTaskbarWindowsVisibility(visible: false);
            }
        };
    }

    public void Apply(TaskbarMode mode)
    {
        _currentMode = mode;

        switch (mode)
        {
            case TaskbarMode.Normal:
                _keepHiddenTimer.Stop();
                SetAllTaskbarWindowsVisibility(visible: true);
                if (_modified)
                {
                    SetAppBarState(_originalAppBarState);
                    _modified = false;
                }
                break;

            case TaskbarMode.AutoHide:
                _keepHiddenTimer.Stop();
                _modified = true;
                SetAllTaskbarWindowsVisibility(visible: true);
                SetAppBarState(NativeMethods.ABS_AUTOHIDE);
                break;

            case TaskbarMode.Hidden:
                _modified = true;
                // Reclaim WorkArea height cleanly so maximized apps leave no blank strip at bottom
                SetAppBarState(NativeMethods.ABS_AUTOHIDE);
                SetAllTaskbarWindowsVisibility(visible: false);
                _keepHiddenTimer.Start();
                break;
        }
    }

    /// <summary>Restores the user's exact original Windows taskbar visibility and auto-hide state.</summary>
    public void RestoreOriginal()
    {
        try
        {
            _keepHiddenTimer.Stop();
            if (!_modified) return;
            SetAllTaskbarWindowsVisibility(visible: true);
            SetAppBarState(_originalAppBarState);
            _modified = false;
            _currentMode = TaskbarMode.Normal;
        }
        catch
        {
            // Best-effort safety restore even during unhandled crash teardown
        }
    }

    private static int QueryCurrentAppBarState()
    {
        try
        {
            var abd = CreateAppBarData();
            return NativeMethods.SHAppBarMessage(NativeMethods.ABM_GETSTATE, ref abd).ToInt32();
        }
        catch
        {
            return NativeMethods.ABS_NORMAL;
        }
    }

    private static void SetAppBarState(int state)
    {
        try
        {
            var abd = CreateAppBarData();
            abd.lParam = new IntPtr(state);
            NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETSTATE, ref abd);
        }
        catch
        {
            // Ignore shell refusal gracefully
        }
    }

    private static NativeMethods.APPBARDATA CreateAppBarData()
    {
        return new NativeMethods.APPBARDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.APPBARDATA>(),
            hWnd = NativeMethods.FindWindow("Shell_TrayWnd", null)
        };
    }

    private static void SetAllTaskbarWindowsVisibility(bool visible)
    {
        var cmd = visible ? NativeMethods.SW_SHOW : NativeMethods.SW_HIDE;
        foreach (var hwnd in FindAllTaskbarWindows())
        {
            NativeMethods.ShowWindow(hwnd, cmd);
        }
    }

    private static IReadOnlyList<IntPtr> FindAllTaskbarWindows()
    {
        var handles = new List<IntPtr>();
        var main = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (main != IntPtr.Zero) handles.Add(main);

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var sb = new StringBuilder(64);
            NativeMethods.GetClassName(hwnd, sb, sb.Capacity);
            if (sb.ToString() == "Shell_SecondaryTrayWnd")
            {
                handles.Add(hwnd);
            }
            return true;
        }, IntPtr.Zero);

        return handles;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        RestoreOriginal();
    }
}
