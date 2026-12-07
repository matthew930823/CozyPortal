using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CozyPortal.App.Interop;
using Color = System.Windows.Media.Color;

namespace CozyPortal.App.Windows;

public partial class ColorPickerWindow : Window
{
    private string _currentHex = "#FFFFFF";
    public event Action<string>? ColorPicked;

    public ColorPickerWindow()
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

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e) => Close();

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var pos = e.GetPosition(PickerCanvas);
        Canvas.SetLeft(LoupeCard, pos.X + 18);
        Canvas.SetTop(LoupeCard, pos.Y + 18);

        NativeMethods.GetCursorPos(out var pt);
        try
        {
            using var pixel = new Bitmap(1, 1);
            using (var g = Graphics.FromImage(pixel))
            {
                g.CopyFromScreen(pt.X, pt.Y, 0, 0, new System.Drawing.Size(1, 1));
            }
            var c = pixel.GetPixel(0, 0);
            _currentHex = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            HexText.Text = _currentHex;
            ColorSwatch.Background = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        }
        catch
        {
            // ignore protected screen pixel
        }
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(_currentHex);
        }
        catch
        {
            // ignore clipboard lock
        }
        ColorPicked?.Invoke(_currentHex);
        Close();
    }
}
