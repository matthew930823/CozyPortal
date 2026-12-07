using System;
using System.Windows;
using System.Windows.Input;

namespace CozyPortal.App.Windows;

public partial class PowerMenuWindow : Window
{
    private string? _pendingAction;
    public event Action<string>? PowerActionConfirmed;

    public PowerMenuWindow()
    {
        InitializeComponent();
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        try { Close(); } catch { }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Sleep_Click(object sender, RoutedEventArgs e)
    {
        PowerActionConfirmed?.Invoke("sleep");
        Close();
    }

    private void Lock_Click(object sender, RoutedEventArgs e)
    {
        PowerActionConfirmed?.Invoke("lock");
        Close();
    }

    private void RestartAsk_Click(object sender, RoutedEventArgs e)
    {
        _pendingAction = "restart";
        ConfirmLabel.Text = "確定要重新啟動電腦嗎？尚未儲存的檔案請先存檔。";
        ConfirmExecBtn.Content = "確認重新啟動";
        MainButtonsPanel.Visibility = Visibility.Collapsed;
        ConfirmPanel.Visibility = Visibility.Visible;
    }

    private void ShutdownAsk_Click(object sender, RoutedEventArgs e)
    {
        _pendingAction = "shutdown";
        ConfirmLabel.Text = "確定要立即關機嗎？尚未儲存的檔案請先存檔。";
        ConfirmExecBtn.Content = "確認關機";
        MainButtonsPanel.Visibility = Visibility.Collapsed;
        ConfirmPanel.Visibility = Visibility.Visible;
    }

    private void BackToMenu_Click(object sender, RoutedEventArgs e)
    {
        _pendingAction = null;
        ConfirmPanel.Visibility = Visibility.Collapsed;
        MainButtonsPanel.Visibility = Visibility.Visible;
    }

    private void ConfirmExec_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_pendingAction))
        {
            PowerActionConfirmed?.Invoke(_pendingAction);
        }
        Close();
    }
}
