using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Win32;
using CozyPortal.App.Interop;

namespace CozyPortal.App.Services;

public static class SystemUtilityService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "CozyPortal";
    private static readonly List<IntPtr> LastMinimizedForDesktop = new();

    /// <summary>
    /// Minimizes all visible non-CozyPortal windows to immediately reveal the Cozy Studio Room.
    /// Triggering again when the desktop is already clear restores those windows (like Win+D,
    /// and works reliably even when Windows Taskbar is completely hidden!).
    /// </summary>
    public static bool ToggleShowDesktop(WindowSwitcherService windowSwitcher)
    {
        var openWindows = windowSwitcher
            .GetOpenWindows(maxCount: 40, captureThumbnails: false)
            .Where(w => !NativeMethods.IsIconic(w.Handle))
            .ToList();

        if (openWindows.Count > 0)
        {
            LastMinimizedForDesktop.Clear();
            foreach (var win in openWindows)
            {
                LastMinimizedForDesktop.Add(win.Handle);
                NativeMethods.ShowWindow(win.Handle, NativeMethods.SW_SHOWMINNOACTIVE);
            }
            return true; // Showed desktop
        }

        if (LastMinimizedForDesktop.Count > 0)
        {
            // Restore in reverse Z-order so previously top-most window returns on top
            for (var i = LastMinimizedForDesktop.Count - 1; i >= 0; i--)
            {
                var hwnd = LastMinimizedForDesktop[i];
                if (NativeMethods.IsWindowVisible(hwnd) && NativeMethods.IsIconic(hwnd))
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                }
            }
            var topHwnd = LastMinimizedForDesktop[0];
            if (NativeMethods.IsWindowVisible(topHwnd))
            {
                NativeMethods.SetForegroundWindow(topHwnd);
            }
            LastMinimizedForDesktop.Clear();
            return false; // Restored previous windows
        }

        return true;
    }

    public static void ToggleDesktopIcons()
    {
        try
        {
            var progman = NativeMethods.FindWindow("Progman", null);
            var defView = NativeMethods.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);

            if (defView == IntPtr.Zero)
            {
                // On Windows 11 with active wallpaper worker, scan WorkerW windows
                NativeMethods.EnumWindows((hwnd, _) =>
                {
                    var child = NativeMethods.FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                    if (child != IntPtr.Zero)
                    {
                        defView = child;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (defView != IntPtr.Zero)
            {
                NativeMethods.SendMessage(defView, NativeMethods.WM_COMMAND, new IntPtr(0x7402), IntPtr.Zero);
            }
        }
        catch
        {
            // Safe no-op if shell layout differs
        }
    }

    public static void ToggleMute()
    {
        NativeMethods.keybd_event(NativeMethods.VK_VOLUME_MUTE, 0, 0, UIntPtr.Zero);
        NativeMethods.keybd_event(NativeMethods.VK_VOLUME_MUTE, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    public static void VolumeStep(bool up)
    {
        var vk = up ? NativeMethods.VK_VOLUME_UP : NativeMethods.VK_VOLUME_DOWN;
        NativeMethods.keybd_event(vk, 0, 0, UIntPtr.Zero);
        NativeMethods.keybd_event(vk, 0, NativeMethods.KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    [System.Runtime.InteropServices.DllImport("powrprof.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    public static void LockScreen() => NativeMethods.LockWorkStation();

    public static void SleepPc()
    {
        try
        {
            SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false);
        }
        catch { }
    }

    public static void RestartPc()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    public static void ShutdownPc()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0")
            {
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        catch { }
    }

    public static void OpenRecycleBin()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "shell:RecycleBinFolder",
                UseShellExecute = true
            });
        }
        catch
        {
            // ignore
        }
    }

    public static void OpenWindowsSettings(string uri = "ms-settings:network-wifi")
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
        }
        catch
        {
            // ignore
        }
    }

    public static void SetAutoStart(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppRunName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // ignore registry permission issues
        }
    }
}
