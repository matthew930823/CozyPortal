using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Point = System.Windows.Point;

namespace CozyPortal.App.Windows;

public partial class RegionCaptureWindow : Window
{
    private Point _startPoint;
    private bool _selecting;

    public event Action<byte[]>? RegionCaptured;

    public RegionCaptureWindow()
    {
        InitializeComponent();
        Left = SystemParameters.VirtualScreenLeft;
        Top = SystemParameters.VirtualScreenTop;
        Width = SystemParameters.VirtualScreenWidth;
        Height = SystemParameters.VirtualScreenHeight;
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _selecting = true;
        _startPoint = e.GetPosition(OverlayCanvas);
        Canvas.SetLeft(SelectionRect, _startPoint.X);
        Canvas.SetTop(SelectionRect, _startPoint.Y);
        SelectionRect.Width = 0;
        SelectionRect.Height = 0;
        SelectionRect.Visibility = Visibility.Visible;
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_selecting) return;
        var cur = e.GetPosition(OverlayCanvas);
        var x = Math.Min(_startPoint.X, cur.X);
        var y = Math.Min(_startPoint.Y, cur.Y);
        var w = Math.Abs(cur.X - _startPoint.X);
        var h = Math.Abs(cur.Y - _startPoint.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = w;
        SelectionRect.Height = h;
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_selecting) return;
        _selecting = false;
        ReleaseMouseCapture();

        var cur = e.GetPosition(OverlayCanvas);
        var x = Math.Min(_startPoint.X, cur.X);
        var y = Math.Min(_startPoint.Y, cur.Y);
        var w = Math.Abs(cur.X - _startPoint.X);
        var h = Math.Abs(cur.Y - _startPoint.Y);

        if (w < 8 || h < 8)
        {
            Close();
            return;
        }

        // Convert DIPs to device pixels
        var dpi = VisualTreeHelper.GetDpi(this);
        var px = (int)Math.Round((Left + x) * dpi.DpiScaleX);
        var py = (int)Math.Round((Top + y) * dpi.DpiScaleY);
        var pw = Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX));
        var ph = Math.Max(1, (int)Math.Round(h * dpi.DpiScaleY));

        Hide();
        System.Threading.Thread.Sleep(45); // Ensure dim overlay clears before capture

        try
        {
            using var bmp = new Bitmap(pw, ph, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                g.CopyFromScreen(px, py, 0, 0, new System.Drawing.Size(pw, ph));
            }
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            RegionCaptured?.Invoke(ms.ToArray());
        }
        catch
        {
            // Ignore capture failure cleanly
        }
        finally
        {
            Close();
        }
    }
}
