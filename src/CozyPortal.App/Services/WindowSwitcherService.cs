using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CozyPortal.App.Interop;

namespace CozyPortal.App.Services;

public sealed class OpenWindowInfo
{
    public required IntPtr Handle { get; init; }
    public required string Title { get; init; }
    public required string ProcessName { get; init; }
    public string? ExecutablePath { get; init; }
    public ImageSource? AppIcon { get; set; }
    public BitmapSource? LiveThumbnail { get; set; }
}

public sealed class WindowSwitcherService
{
    private readonly int _ownProcessId = Environment.ProcessId;
    private readonly ConcurrentDictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<IntPtr, (BitmapSource Thumb, long CapturedAtMs)> _thumbCache = new();
    private const long ThumbCacheTtlMs = 2200;

    public BitmapSource? GetCachedThumbnail(IntPtr hwnd)
    {
        if (_thumbCache.TryGetValue(hwnd, out var entry) && Environment.TickCount64 - entry.CapturedAtMs < 15_000)
        {
            return entry.Thumb;
        }
        return null;
    }

    public Task PopulateThumbnailsAsync(IReadOnlyList<OpenWindowInfo> windows, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            var now = Environment.TickCount64;
            foreach (var win in windows)
            {
                if (ct.IsCancellationRequested) break;
                if (_thumbCache.TryGetValue(win.Handle, out var cached) && now - cached.CapturedAtMs < ThumbCacheTtlMs)
                {
                    win.LiveThumbnail = cached.Thumb;
                    continue;
                }

                var bmp = CaptureWindowThumbnail(win.Handle, 220, 132);
                if (bmp is not null)
                {
                    win.LiveThumbnail = bmp;
                    _thumbCache[win.Handle] = (bmp, Environment.TickCount64);
                }
            }
        }, ct);
    }

    public IReadOnlyList<OpenWindowInfo> GetOpenWindows(int maxCount = 8, bool captureThumbnails = true)
    {
        var shellWindow = NativeMethods.GetShellWindow();
        var list = new List<OpenWindowInfo>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (list.Count >= maxCount) return false;
            if (hwnd == IntPtr.Zero || hwnd == shellWindow) return true;
            if (!NativeMethods.IsWindowVisible(hwnd)) return true;

            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0) return true;

            // Exclude cloaked Windows 10/11 UWP suspended windows
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            var len = NativeMethods.GetWindowTextLength(hwnd);
            if (len <= 0) return true;

            var sb = new StringBuilder(len + 1);
            NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
            var title = sb.ToString().Trim();
            if (string.IsNullOrWhiteSpace(title)) return true;

            var classSb = new StringBuilder(128);
            NativeMethods.GetClassName(hwnd, classSb, classSb.Capacity);
            var cls = classSb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == _ownProcessId) return true;

            string procName = "App";
            string? exePath = null;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
                exePath = proc.MainModule?.FileName;
            }
            catch
            {
                // Elevated process MainModule may be inaccessible; still allow switching!
            }

            var item = new OpenWindowInfo
            {
                Handle = hwnd,
                Title = title,
                ProcessName = procName,
                ExecutablePath = exePath,
                AppIcon = GetCachedIcon(exePath),
                LiveThumbnail = captureThumbnails ? CaptureWindowThumbnail(hwnd, 220, 132) : GetCachedThumbnail(hwnd)
            };

            list.Add(item);
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public IReadOnlyList<OpenWindowInfo> FindMatchingWindows(CozyPortal.Core.Models.PinnedAppItem app, ShortcutResolver resolver)
    {
        var all = GetOpenWindows(maxCount: 48, captureThumbnails: false);
        return all.Where(w => resolver.MatchesWindow(app, w)).ToList();
    }

    public byte[]? CaptureWindowThumbnailPng(IntPtr hwnd, int targetWidth = 240, int targetHeight = 144)
    {
        var bmpSrc = CaptureWindowThumbnail(hwnd, targetWidth, targetHeight);
        if (bmpSrc is null) return null;

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmpSrc));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    public static void ActivateWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }
        else
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);
        }

        NativeMethods.SetForegroundWindow(hwnd);
    }

    public static BitmapSource? CaptureWindowThumbnail(IntPtr hwnd, int targetWidth = 220, int targetHeight = 132)
    {
        if (hwnd == IntPtr.Zero || NativeMethods.IsIconic(hwnd)) return null;
        if (!NativeMethods.GetWindowRect(hwnd, out var rect)) return null;
        if (rect.Width < 32 || rect.Height < 32) return null;

        try
        {
            using var fullBmp = new Bitmap(rect.Width, rect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(fullBmp))
            {
                var hdc = g.GetHdc();
                try
                {
                    if (!NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT))
                    {
                        return null;
                    }
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            // Preserve aspect ratio while fitting inside thumbnail card
            var scale = Math.Min((double)targetWidth / rect.Width, (double)targetHeight / rect.Height);
            var w = Math.Max(1, (int)Math.Round(rect.Width * scale));
            var h = Math.Max(1, (int)Math.Round(rect.Height * scale));

            using var thumb = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var tg = Graphics.FromImage(thumb))
            {
                tg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
                tg.DrawImage(fullBmp, 0, 0, w, h);
            }

            var hBitmap = thumb.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }
        catch
        {
            return null;
        }
    }

    public static BitmapSource? CaptureCroppedRegion(IntPtr hwnd, int centerLocalX, int centerLocalY, int diameterPx)
    {
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect)) return null;
        if (rect.Width <= 0 || rect.Height <= 0) return null;

        try
        {
            using var fullBmp = new Bitmap(rect.Width, rect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(fullBmp))
            {
                var hdc = g.GetHdc();
                try
                {
                    if (!NativeMethods.PrintWindow(hwnd, hdc, NativeMethods.PW_RENDERFULLCONTENT))
                    {
                        return null;
                    }
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            var radius = diameterPx / 2;
            using var crop = new Bitmap(diameterPx, diameterPx, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var cg = Graphics.FromImage(crop))
            {
                cg.Clear(System.Drawing.Color.FromArgb(255, 244, 236, 224));
                var srcX = centerLocalX - radius;
                var srcY = centerLocalY - radius;
                cg.DrawImage(
                    fullBmp,
                    new Rectangle(0, 0, diameterPx, diameterPx),
                    new Rectangle(srcX, srcY, diameterPx, diameterPx),
                    GraphicsUnit.Pixel);
            }

            var hBitmap = crop.GetHbitmap();
            try
            {
                var src = Imaging.CreateBitmapSourceFromHBitmap(
                    hBitmap,
                    IntPtr.Zero,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            finally
            {
                NativeMethods.DeleteObject(hBitmap);
            }
        }
        catch
        {
            return null;
        }
    }

    private ImageSource? GetCachedIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath)) return null;
        if (_iconCache.TryGetValue(exePath, out var cached)) return cached;

        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon is null) return null;
            var src = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            src.Freeze();
            _iconCache[exePath] = src;
            return src;
        }
        catch
        {
            _iconCache[exePath] = null;
            return null;
        }
    }
}
