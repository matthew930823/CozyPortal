using System;
using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CozyPortal.App.Interop;

namespace CozyPortal.App.Services;

public sealed class ShellThumbnailService
{
    private static readonly Guid ShellItemImageFactoryGuid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.OrdinalIgnoreCase);

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint uStartScan, uint cScanLines, byte[] lpvBits, ref BITMAPINFOHEADER lpbmi, uint uUsage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, out SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public bool TryGetCachedAppIconPng(string fullPath, int size, out byte[]? png) =>
        _cache.TryGetValue($"icon|{fullPath}|{size}", out png);

    public bool TryGetCachedThumbnailPng(string fullPath, int size, out byte[]? png)
    {
        png = null;
        if (string.IsNullOrWhiteSpace(fullPath)) return false;
        try
        {
            var stamp = File.Exists(fullPath)
                ? File.GetLastWriteTimeUtc(fullPath).Ticks
                : Directory.Exists(fullPath) ? Directory.GetLastWriteTimeUtc(fullPath).Ticks : 0L;
            return stamp > 0 && _cache.TryGetValue($"thumb|{fullPath}|{stamp}|{size}", out png);
        }
        catch
        {
            return false;
        }
    }

    public void PrewarmAppIcons(System.Collections.Generic.IEnumerable<string> paths, int maxCount = 60)
    {
        var count = 0;
        foreach (var path in paths)
        {
            if (count >= maxCount) break;
            if (!string.IsNullOrWhiteSpace(path))
            {
                _ = GetAppIconPng(path, 64);
                count++;
            }
        }
    }

    public byte[]? GetPngThumbnail(string fullPath, int size = 180)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || (!File.Exists(fullPath) && !Directory.Exists(fullPath)))
        {
            return null;
        }

        var stamp = File.Exists(fullPath)
            ? File.GetLastWriteTimeUtc(fullPath).Ticks
            : Directory.GetLastWriteTimeUtc(fullPath).Ticks;
        var key = $"thumb|{fullPath}|{stamp}|{size}";

        if (_cache.TryGetValue(key, out var cached)) return cached;

        var png = ExtractViaShellFactory(fullPath, size, iconOnly: false) ?? ExtractViaShGetFileInfo(fullPath);
        if (png is not null)
        {
            if (_cache.Count > 240) _cache.Clear();
            _cache[key] = png;
        }
        return png;
    }

    public byte[]? GetAppIconPng(string fullPath, int size = 64)
    {
        if (string.IsNullOrWhiteSpace(fullPath) || (!File.Exists(fullPath) && !Directory.Exists(fullPath)))
        {
            return null;
        }

        var key = $"icon|{fullPath}|{size}";
        if (_cache.TryGetValue(key, out var cached)) return cached;

        var png = ExtractViaShellFactory(fullPath, size, iconOnly: true) ?? ExtractViaShGetFileInfo(fullPath);
        if (png is not null)
        {
            if (_cache.Count > 240) _cache.Clear();
            _cache[key] = png;
        }
        return png;
    }

    private static byte[]? ExtractViaShellFactory(string path, int size, bool iconOnly)
    {
        try
        {
            var hr = NativeMethods.SHCreateItemFromParsingName(path, IntPtr.Zero, ShellItemImageFactoryGuid, out var factory);
            if (hr != 0 || factory is null) return null;

            var sz = new NativeMethods.SIZE { cx = size, cy = size };
            IntPtr hBitmap = IntPtr.Zero;
            int hrImg;

            if (iconOnly)
            {
                hrImg = factory.GetImage(sz, NativeMethods.SIIGBF.IconOnly | NativeMethods.SIIGBF.BiggerSizeOk, out hBitmap);
            }
            else
            {
                hrImg = factory.GetImage(sz, NativeMethods.SIIGBF.ThumbnailOnly | NativeMethods.SIIGBF.BiggerSizeOk, out hBitmap);
                if (hrImg != 0 || hBitmap == IntPtr.Zero)
                {
                    hrImg = factory.GetImage(sz, NativeMethods.SIIGBF.ResizeToFit, out hBitmap);
                }
            }

            if (hrImg != 0 || hBitmap == IntPtr.Zero) return null;

            try
            {
                return HBitmapToTransparentPng(hBitmap);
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

    /// <summary>
    /// Reads 32-bit BGRA pixels directly from the GDI HBITMAP via GetDIBits so alpha transparency
    /// is 100% preserved (unlike WPF's CreateBitmapSourceFromHBitmap which drops alpha to black!).
    /// </summary>
    private static byte[]? HBitmapToTransparentPng(IntPtr hBitmap)
    {
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), out var bm) == 0) return null;
        if (bm.bmWidth <= 0 || bm.bmHeight <= 0) return null;

        var width = bm.bmWidth;
        var height = bm.bmHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];

        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height, // Top-down DIB
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0 // BI_RGB
        };

        var hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        // Check if bitmap actually contains any non-zero alpha; if all alphas are 0 (opaque 24/32-bit photo), set alpha to 255
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }
        if (!hasAlpha)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }

        var bmpSrc = BitmapSource.Create(
            width, height, 96, 96,
            PixelFormats.Bgra32, null, pixels, stride);
        bmpSrc.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmpSrc));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }

    private static byte[]? ExtractViaShGetFileInfo(string path)
    {
        try
        {
            var res = SHGetFileInfo(path, 0, out var sfi, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100 /* SHGFI_ICON */ | 0x0 /* SHGFI_LARGEICON */);
            if (res == IntPtr.Zero || sfi.hIcon == IntPtr.Zero) return null;

            try
            {
                var bmpSrc = Imaging.CreateBitmapSourceFromHIcon(
                    sfi.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmpSrc.Freeze();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bmpSrc));
                using var ms = new MemoryStream();
                encoder.Save(ms);
                return ms.ToArray();
            }
            finally
            {
                DestroyIcon(sfi.hIcon);
            }
        }
        catch
        {
            return null;
        }
    }
}
