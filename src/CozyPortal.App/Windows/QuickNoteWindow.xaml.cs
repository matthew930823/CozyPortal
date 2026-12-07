using System;
using System.Windows;
using System.Windows.Input;

namespace CozyPortal.App.Windows;

public partial class QuickNoteWindow : Window
{
    public event Action<string>? PinAsNewFileRequested;
    public event Action<string>? UpdateBoardStickyRequested;

    public QuickNoteWindow(string initialSticky)
    {
        InitializeComponent();
        NoteBox.Text = initialSticky;
        Loaded += (_, _) =>
        {
            NoteBox.Focus();
            NoteBox.SelectAll();
        };
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void UpdateSticky_Click(object sender, RoutedEventArgs e)
    {
        var txt = NoteBox.Text.Trim();
        if (!string.IsNullOrEmpty(txt))
        {
            UpdateBoardStickyRequested?.Invoke(txt);
        }
        Close();
    }

    private void PinNewFile_Click(object sender, RoutedEventArgs e)
    {
        var txt = NoteBox.Text.Trim();
        if (!string.IsNullOrEmpty(txt))
        {
            PinAsNewFileRequested?.Invoke(txt);
        }
        Close();
    }
}
