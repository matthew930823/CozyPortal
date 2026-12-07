using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using CozyPortal.Core.Models;

namespace CozyPortal.App.Tray;

public sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _undoItem;
    private readonly ToolStripMenuItem _toggleRoomItem;
    private readonly ToolStripMenuItem _rainItem;
    private Icon? _generatedIcon;

    public event Action? SummonWheelClicked;
    public event Action? ToggleRoomClicked;
    public event Action? UndoClicked;
    public event Action<ThemeMode>? ThemeSelected;
    public event Action<TaskbarMode>? TaskbarModeSelected;
    public event Action? ToggleRainClicked;
    public event Action? ToggleDesktopIconsClicked;
    public event Action? OpenWorkspaceClicked;
    public event Action? SettingsClicked;
    public event Action<string>? PowerActionClicked;
    public event Action? ExitClicked;

    public TrayManager()
    {
        _generatedIcon = CreatePortalTrayIcon();

        var menu = new ContextMenuStrip();

        menu.Items.Add("召喚放射輪盤 (Alt + Space)", null, (_, _) => SummonWheelClicked?.Invoke());
        _toggleRoomItem = new ToolStripMenuItem("暫時隱藏桌底房間", null, (_, _) => ToggleRoomClicked?.Invoke());
        menu.Items.Add(_toggleRoomItem);

        _undoItem = new ToolStripMenuItem("復原上一次拖放", null, (_, _) => UndoClicked?.Invoke())
        {
            Enabled = false
        };
        menu.Items.Add(_undoItem);
        menu.Items.Add(new ToolStripSeparator());

        var themeMenu = new ToolStripMenuItem("房間光影模式");
        themeMenu.DropDownItems.Add("Day (暖白晝陽光)", null, (_, _) => ThemeSelected?.Invoke(ThemeMode.Day));
        themeMenu.DropDownItems.Add("Sunset (黃昏橘金)", null, (_, _) => ThemeSelected?.Invoke(ThemeMode.Sunset));
        themeMenu.DropDownItems.Add("Night (深夜檯燈)", null, (_, _) => ThemeSelected?.Invoke(ThemeMode.Night));
        themeMenu.DropDownItems.Add("Auto (依時間自動)", null, (_, _) => ThemeSelected?.Invoke(ThemeMode.Auto));
        menu.Items.Add(themeMenu);

        var taskbarMenu = new ToolStripMenuItem("Windows 底下工作列");
        taskbarMenu.DropDownItems.Add("保留顯示 (Normal)", null, (_, _) => TaskbarModeSelected?.Invoke(TaskbarMode.Normal));
        taskbarMenu.DropDownItems.Add("自動隱藏 (AutoHide)", null, (_, _) => TaskbarModeSelected?.Invoke(TaskbarMode.AutoHide));
        taskbarMenu.DropDownItems.Add("徹底隱藏 (Hidden · 關閉自動還原)", null, (_, _) => TaskbarModeSelected?.Invoke(TaskbarMode.Hidden));
        menu.Items.Add(taskbarMenu);

        _rainItem = new ToolStripMenuItem("窗外微雨白噪音", null, (_, _) => ToggleRainClicked?.Invoke());
        menu.Items.Add(_rainItem);

        menu.Items.Add("切換 Windows 原生桌面圖示", null, (_, _) => ToggleDesktopIconsClicked?.Invoke());
        menu.Items.Add("開啟 CozyPortal 資料夾", null, (_, _) => OpenWorkspaceClicked?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("設定...", null, (_, _) => SettingsClicked?.Invoke());
        var powerMenu = new ToolStripMenuItem("電源");
        powerMenu.DropDownItems.Add("睡眠 (Sleep)", null, (_, _) => PowerActionClicked?.Invoke("sleep"));
        powerMenu.DropDownItems.Add("鎖定螢幕 (Lock)", null, (_, _) => PowerActionClicked?.Invoke("lock"));
        powerMenu.DropDownItems.Add("重新啟動 (Restart)...", null, (_, _) => PowerActionClicked?.Invoke("open-menu"));
        powerMenu.DropDownItems.Add("關機 (Shut Down)...", null, (_, _) => PowerActionClicked?.Invoke("open-menu"));
        menu.Items.Add(powerMenu);
        menu.Items.Add("結束 CozyPortal", null, (_, _) => ExitClicked?.Invoke());

        _notifyIcon = new NotifyIcon
        {
            Icon = _generatedIcon,
            Text = "CozyPortal — Alt + Space 開啟輪盤 · 拖檔輕晃投遞房間",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => SummonWheelClicked?.Invoke();
    }

    public void UpdateState(bool canUndo, string? undoDesc, bool roomVisible, bool rainOn)
    {
        _undoItem.Enabled = canUndo;
        _undoItem.Text = canUndo && !string.IsNullOrWhiteSpace(undoDesc)
            ? $"復原：{undoDesc}"
            : "復原上一次拖放";
        _toggleRoomItem.Text = roomVisible ? "暫時隱藏桌底房間" : "顯示桌底房間";
        _rainItem.Checked = rainOn;
    }

    public void ShowBalloon(string title, string message)
    {
        _notifyIcon.ShowBalloonTip(2400, title, message, ToolTipIcon.Info);
    }

    private static Icon CreatePortalTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var outerBrush = new LinearGradientBrush(
            new Rectangle(2, 2, 28, 28),
            Color.FromArgb(234, 178, 118),
            Color.FromArgb(198, 116, 74),
            45f);
        g.FillEllipse(outerBrush, 2, 2, 28, 28);

        using var innerBrush = new SolidBrush(Color.FromArgb(42, 34, 30));
        g.FillEllipse(innerBrush, 8, 8, 16, 16);

        using var dotBrush = new SolidBrush(Color.FromArgb(255, 245, 224));
        g.FillEllipse(dotBrush, 13, 13, 6, 6);

        var hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _generatedIcon?.Dispose();
    }
}
