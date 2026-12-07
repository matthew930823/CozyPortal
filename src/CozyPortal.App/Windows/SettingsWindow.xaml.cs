using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using CozyPortal.App.Services;
using CozyPortal.Core.Models;
using RoomThemeMode = CozyPortal.Core.Models.ThemeMode;

namespace CozyPortal.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly RoomConfig _config;

    public event Action? ConfigSaved;

    public SettingsWindow(RoomConfig config, IReadOnlyList<SkinManifest> skins)
    {
        InitializeComponent();
        _config = config;

        SelectComboByTag(HotkeyCombo, config.HotkeyMode.ToString());
        SelectComboByTag(ThemeCombo, config.ThemeMode.ToString());
        SelectComboByTag(TaskbarCombo, config.TaskbarMode.ToString());

        SkinCombo.ItemsSource = skins;
        SkinCombo.SelectedValue = config.ActiveSkin;

        DockCheck.IsChecked = config.ShowAppDock;
        ReplaceWinKeyCheck.IsChecked = config.ReplaceWindowsKey;
        ShakeCheck.IsChecked = config.ShakeToSummonEnabled;
        SoundCheck.IsChecked = config.SoundEnabled;
        RainCheck.IsChecked = config.AmbientRainEnabled;
        AutoStartCheck.IsChecked = config.AutoStartWithWindows;

        BookshelfPathBox.Text = GetZonePath("bookshelf");
        CorkboardPathBox.Text = GetZonePath("corkboard");
        InboxPathBox.Text = GetZonePath("inbox");
    }

    private string GetZonePath(string zoneId) =>
        _config.Zones.FirstOrDefault(z => z.Id.Equals(zoneId, StringComparison.OrdinalIgnoreCase))?.FolderPath ?? string.Empty;

    private void SetZonePath(string zoneId, string path)
    {
        var zone = _config.Zones.FirstOrDefault(z => z.Id.Equals(zoneId, StringComparison.OrdinalIgnoreCase));
        if (zone is not null && !string.IsNullOrWhiteSpace(path))
        {
            zone.FolderPath = path.Trim();
            Directory.CreateDirectory(zone.FolderPath);
        }
    }

    private static void SelectComboByTag(System.Windows.Controls.ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    private static string? BrowseFolder(string initialPath)
    {
        using var dlg = new System.Windows.Forms.FolderBrowserDialog
        {
            SelectedPath = Directory.Exists(initialPath) ? initialPath : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            UseDescriptionForTitle = true,
            Description = "選擇綁定給家具熱區的資料夾"
        };
        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dlg.SelectedPath : null;
    }

    private void BrowseBookshelf_Click(object sender, RoutedEventArgs e)
    {
        var picked = BrowseFolder(BookshelfPathBox.Text);
        if (picked is not null) BookshelfPathBox.Text = picked;
    }

    private void BrowseCorkboard_Click(object sender, RoutedEventArgs e)
    {
        var picked = BrowseFolder(CorkboardPathBox.Text);
        if (picked is not null) CorkboardPathBox.Text = picked;
    }

    private void BrowseInbox_Click(object sender, RoutedEventArgs e)
    {
        var picked = BrowseFolder(InboxPathBox.Text);
        if (picked is not null) InboxPathBox.Text = picked;
    }

    private void OpenSkins_Click(object sender, RoutedEventArgs e)
    {
        var dir = Path.Combine(_config.WorkspaceRoot, "custom_skins");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
    }

    private void ToggleDesktopIcons_Click(object sender, RoutedEventArgs e) => SystemUtilityService.ToggleDesktopIcons();

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (HotkeyCombo.SelectedItem is ComboBoxItem hk && Enum.TryParse<HotkeyTriggerMode>(hk.Tag?.ToString(), out var hkMode))
        {
            _config.HotkeyMode = hkMode;
        }
        if (ThemeCombo.SelectedItem is ComboBoxItem th && Enum.TryParse<RoomThemeMode>(th.Tag?.ToString(), out var thMode))
        {
            _config.ThemeMode = thMode;
        }
        if (TaskbarCombo.SelectedItem is ComboBoxItem tb && Enum.TryParse<TaskbarMode>(tb.Tag?.ToString(), out var tbMode))
        {
            _config.TaskbarMode = tbMode;
        }
        if (SkinCombo.SelectedValue is string skinId && !string.IsNullOrWhiteSpace(skinId))
        {
            _config.ActiveSkin = skinId;
        }

        _config.ShowAppDock = DockCheck.IsChecked == true;
        _config.ReplaceWindowsKey = ReplaceWinKeyCheck.IsChecked == true;
        _config.ShakeToSummonEnabled = ShakeCheck.IsChecked == true;
        _config.SoundEnabled = SoundCheck.IsChecked == true;
        _config.AmbientRainEnabled = RainCheck.IsChecked == true;
        _config.AutoStartWithWindows = AutoStartCheck.IsChecked == true;

        SetZonePath("bookshelf", BookshelfPathBox.Text);
        SetZonePath("corkboard", CorkboardPathBox.Text);
        SetZonePath("inbox", InboxPathBox.Text);

        SystemUtilityService.SetAutoStart(_config.AutoStartWithWindows);
        ConfigSaved?.Invoke();
        Close();
    }
}
