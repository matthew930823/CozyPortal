using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using CozyPortal.App.Interop;
using CozyPortal.App.Services;
using CozyPortal.App.UI;
using CozyPortal.Core.Models;
using CozyPortal.Core.Services;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace CozyPortal.App.Windows;

public partial class CozyStartWindow : Window
{
    private readonly AppSearchService _searchService;
    private readonly ShellThumbnailService _thumbnailService;
    private readonly WindowSwitcherService _windowSwitcher;
    private readonly ShortcutResolver _shortcutResolver;
    private readonly Func<RoomStateSnapshot> _stateProvider;

    private string? _pendingPowerAction;
    private string? _pickerTargetPath;
    private Brush _titleBrush = Brushes.Black;
    private Brush _subBrush = Brushes.Gray;
    private Brush _tileBg = Brushes.White;
    private Brush _tileHoverBg = Brushes.Wheat;
    private Brush _tileBorder = Brushes.LightGray;
    private Brush _accentBrush = Brushes.Orange;

    private sealed class SearchRowVm
    {
        public required string Title { get; init; }
        public required string Subtitle { get; init; }
        public required string TargetPath { get; init; }
        public required string FallbackTag { get; init; }
        public ImageSource? Icon { get; init; }
        public Visibility FallbackVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;
        public required Brush TitleBrush { get; init; }
        public required Brush SubtitleBrush { get; init; }
    }

    public event Action<string>? OpenTargetRequested;
    public event Action? ShowDesktopRequested;
    public event Action<string>? OpenZoneRequested;
    public event Action? CycleThemeRequested;
    public event Action? OpenSettingsRequested;
    public event Action<string>? PowerActionRequested;

    public CozyStartWindow(
        AppSearchService searchService,
        ShellThumbnailService thumbnailService,
        WindowSwitcherService windowSwitcher,
        ShortcutResolver shortcutResolver,
        Func<RoomStateSnapshot> stateProvider)
    {
        InitializeComponent();
        _searchService = searchService;
        _thumbnailService = thumbnailService;
        _windowSwitcher = windowSwitcher;
        _shortcutResolver = shortcutResolver;
        _stateProvider = stateProvider;
    }

    public void ToggleOpen()
    {
        if (IsVisible)
        {
            HideStart();
        }
        else
        {
            OpenStart();
        }
    }

    public void OpenStart()
    {
        var state = _stateProvider();
        ApplyThemePalette(state.ResolvedTheme);
        PositionAboveBottomDock();

        _pendingPowerAction = null;
        FooterConfirmPanel.Visibility = Visibility.Collapsed;
        FooterNormalPanel.Visibility = Visibility.Visible;

        FooterClockText.Text = DateTime.Now.ToString("MM/dd  HH:mm");
        FooterLampBtn.Content = state.ResolvedTheme switch
        {
            ResolvedTheme.Night => "深夜燈",
            ResolvedTheme.Sunset => "夕陽燈",
            _ => "白晝光"
        };

        SearchBox.Text = string.Empty;
        SearchPlaceholder.Visibility = Visibility.Visible;
        SearchResultsList.Visibility = Visibility.Collapsed;
        WindowPickerPanel.Visibility = Visibility.Collapsed;
        _pickerTargetPath = null;
        HomePanel.Visibility = Visibility.Visible;

        PopulateZones(state);
        PopulateAppTiles(state);

        Show();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) NativeMethods.SetForegroundWindow(hwnd);
        Activate();
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);

        // Crisp 130ms upward glide entrance
        var slide = new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        SlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    public void HideStart()
    {
        _pendingPowerAction = null;
        Hide();
    }

    private void PositionAboveBottomDock()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - Width) / 2.0;
        Top = wa.Top + wa.Height - Height - 72;
        if (Top < wa.Top + 20)
        {
            Top = wa.Top + (wa.Height - Height) / 2.0;
        }
    }

    private void ApplyThemePalette(ResolvedTheme theme)
    {
        var isNight = theme == ResolvedTheme.Night;

        var cardBg = isNight ? Color.FromArgb(248, 34, 29, 34) : Color.FromArgb(250, 250, 245, 236);
        var cardBorder = isNight ? Color.FromArgb(140, 229, 169, 111) : Color.FromRgb(214, 196, 174);
        var inputBg = isNight ? Color.FromRgb(46, 40, 46) : Color.FromRgb(255, 253, 249);
        var inputBorder = isNight ? Color.FromRgb(74, 64, 72) : Color.FromRgb(226, 212, 192);
        var divider = isNight ? Color.FromRgb(64, 55, 62) : Color.FromRgb(229, 216, 198);

        _titleBrush = new SolidColorBrush(isNight ? Color.FromRgb(250, 242, 232) : Color.FromRgb(68, 51, 39));
        _subBrush = new SolidColorBrush(isNight ? Color.FromRgb(166, 154, 148) : Color.FromRgb(138, 116, 98));
        _tileBg = new SolidColorBrush(isNight ? Color.FromRgb(46, 40, 46) : Color.FromRgb(255, 253, 249));
        _tileHoverBg = new SolidColorBrush(isNight ? Color.FromRgb(66, 54, 56) : Color.FromRgb(245, 234, 220));
        _tileBorder = new SolidColorBrush(inputBorder);
        _accentBrush = new SolidColorBrush(isNight ? Color.FromRgb(229, 169, 111) : Color.FromRgb(198, 116, 74));

        MainCard.Background = new SolidColorBrush(cardBg);
        MainCard.BorderBrush = new SolidColorBrush(cardBorder);
        SearchBarBorder.Background = new SolidColorBrush(inputBg);
        SearchBarBorder.BorderBrush = new SolidColorBrush(inputBorder);
        FooterBorder.BorderBrush = new SolidColorBrush(divider);

        SearchBox.Foreground = _titleBrush;
        SearchBox.CaretBrush = _accentBrush;
        SearchPlaceholder.Foreground = _subBrush;
        ZonesHeader.Foreground = _subBrush;
        AppsHeader.Foreground = _subBrush;
        AppsHint.Foreground = _subBrush;
        FooterClockText.Foreground = _titleBrush;
        ConfirmPromptText.Foreground = _titleBrush;
        PickerTitleText.Foreground = _titleBrush;

        SearchIconSlot.Child = VectorIcons.Create("search", _accentBrush, 16, 1.9);

        StyleFooterButton(FooterLampBtn, isDanger: false, isWarn: false);
        StyleFooterButton(FooterSettingsBtn, isDanger: false, isWarn: false);
        StyleFooterButton(SleepBtn, isDanger: false, isWarn: false);
        StyleFooterButton(LockBtn, isDanger: false, isWarn: false);
        StyleFooterButton(RestartBtn, isDanger: false, isWarn: true);
        StyleFooterButton(ShutdownBtn, isDanger: true, isWarn: false);
        StyleFooterButton(ConfirmCancelBtn, isDanger: false, isWarn: false);
        StyleFooterButton(PickerBackBtn, isDanger: false, isWarn: false);
        StyleFooterButton(PickerNewWinBtn, isDanger: false, isWarn: true);
    }

    private void StyleFooterButton(System.Windows.Controls.Button btn, bool isDanger, bool isWarn)
    {
        btn.Background = _tileBg;
        btn.BorderBrush = _tileBorder;
        btn.BorderThickness = new Thickness(1);
        btn.Foreground = isDanger
            ? new SolidColorBrush(Color.FromRgb(208, 86, 74))
            : isWarn
            ? _accentBrush
            : _titleBrush;
    }

    private void PopulateZones(RoomStateSnapshot state)
    {
        ZonesGrid.Children.Clear();

        var bsCount = state.Zones.FirstOrDefault(z => z.ZoneId == "bookshelf")?.TotalCount ?? 0;
        var cbCount = state.Zones.FirstOrDefault(z => z.ZoneId == "corkboard")?.TotalCount ?? 0;
        var ibCount = state.Zones.FirstOrDefault(z => z.ZoneId == "inbox")?.TotalCount ?? 0;

        var items = new (string Icon, string Label, string Sub, Action OnClick)[]
        {
            ("home", "回到桌面", "Studio", () => { HideStart(); ShowDesktopRequested?.Invoke(); }),
            ("bookshelf", "書櫃", $"{bsCount} 項目", () => { HideStart(); OpenZoneRequested?.Invoke("bookshelf"); }),
            ("corkboard", "軟木塞板", $"{cbCount} 釘選", () => { HideStart(); OpenZoneRequested?.Invoke("corkboard"); }),
            ("inbox", "收件匣", $"{ibCount} 待辦", () => { HideStart(); OpenZoneRequested?.Invoke("inbox"); }),
        };

        foreach (var (icon, label, sub, onClick) in items)
        {
            var card = new Border
            {
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(10, 9, 10, 9),
                CornerRadius = new CornerRadius(13),
                Background = _tileBg,
                BorderBrush = _tileBorder,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var row = new DockPanel();
            var iconHost = new Viewbox { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            iconHost.Child = VectorIcons.Create(icon, _accentBrush, 18, 1.8);
            DockPanel.SetDock(iconHost, Dock.Left);
            row.Children.Add(iconHost);

            var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            textStack.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = _titleBrush });
            textStack.Children.Add(new TextBlock { Text = sub, FontSize = 10, Foreground = _subBrush });
            row.Children.Add(textStack);

            card.Child = row;
            card.MouseEnter += (_, _) => card.Background = _tileHoverBg;
            card.MouseLeave += (_, _) => card.Background = _tileBg;
            card.MouseLeftButtonUp += (_, _) => onClick();
            ZonesGrid.Children.Add(card);
        }
    }

    private void PopulateAppTiles(RoomStateSnapshot state)
    {
        AppsGrid.Children.Clear();

        var tiles = new List<(string Title, string Path)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. User's pinned Dock apps first!
        foreach (var app in state.Config.PinnedApps)
        {
            if (seen.Add(app.TargetPath))
            {
                tiles.Add((app.Title, app.TargetPath));
            }
        }

        // 2. Fill up to 15 tiles (5x3 grid) with installed Start Menu apps
        if (tiles.Count < 15)
        {
            var allApps = _searchService.GetAllApps();
            if (allApps.Count == 0)
            {
                _ = Task.Run(() =>
                {
                    _searchService.RebuildAppIndex();
                    Dispatcher.BeginInvoke(() =>
                    {
                        if (IsVisible) PopulateAppTiles(_stateProvider());
                    });
                });
            }
            else
            {
                foreach (var entry in allApps)
                {
                    if (tiles.Count >= 15) break;
                    if (seen.Add(entry.TargetPath))
                    {
                        tiles.Add((entry.Title, entry.TargetPath));
                    }
                }
            }
        }

        foreach (var (title, path) in tiles.Take(15))
        {
            var tile = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(6, 9, 6, 8),
                CornerRadius = new CornerRadius(13),
                Background = _tileBg,
                BorderBrush = _tileBorder,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = title
            };

            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            var img = new System.Windows.Controls.Image
            {
                Width = 30,
                Height = 30,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 0, 5)
            };
            LoadIconAsync(path, img);

            stack.Children.Add(img);
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                Foreground = _titleBrush,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 84,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });

            tile.Child = stack;
            tile.MouseEnter += (_, _) => tile.Background = _tileHoverBg;
            tile.MouseLeave += (_, _) => tile.Background = _tileBg;
            tile.MouseLeftButtonUp += (_, _) => HandleItemLaunch(title, path);
            AppsGrid.Children.Add(tile);
        }
    }

    private void HandleItemLaunch(string title, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        var ext = Path.GetExtension(path);
        var isApp = ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase);

        if (isApp)
        {
            var pseudoApp = new PinnedAppItem(path, title, path);
            var matches = _windowSwitcher.FindMatchingWindows(pseudoApp, _shortcutResolver);

            if (matches.Count == 1)
            {
                HideStart();
                WindowSwitcherService.ActivateWindow(matches[0].Handle);
                return;
            }

            if (matches.Count >= 2)
            {
                ShowInlineWindowPicker(title, path, matches);
                return;
            }
        }

        HideStart();
        OpenTargetRequested?.Invoke(path);
    }

    private void ShowInlineWindowPicker(string appTitle, string targetPath, IReadOnlyList<OpenWindowInfo> matches)
    {
        _pickerTargetPath = targetPath;
        PickerTitleText.Text = $"{appTitle}（{matches.Count} 個開啟中的視窗）";
        PickerWindowsStack.Children.Clear();

        foreach (var win in matches)
        {
            var rowCard = new Border
            {
                Margin = new Thickness(0, 0, 0, 7),
                Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(12),
                Background = _tileBg,
                BorderBrush = _tileBorder,
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand
            };

            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = win.Title,
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _titleBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            stack.Children.Add(new TextBlock
            {
                Text = win.ProcessName,
                FontSize = 10.5,
                Foreground = _subBrush,
                Margin = new Thickness(0, 2, 0, 0)
            });

            var handle = win.Handle;
            rowCard.Child = stack;
            rowCard.MouseEnter += (_, _) => rowCard.Background = _tileHoverBg;
            rowCard.MouseLeave += (_, _) => rowCard.Background = _tileBg;
            rowCard.MouseLeftButtonUp += (_, _) =>
            {
                HideStart();
                WindowSwitcherService.ActivateWindow(handle);
            };
            PickerWindowsStack.Children.Add(rowCard);
        }

        HomePanel.Visibility = Visibility.Collapsed;
        SearchResultsList.Visibility = Visibility.Collapsed;
        WindowPickerPanel.Visibility = Visibility.Visible;
    }

    private void PickerBack_Click(object sender, RoutedEventArgs e)
    {
        WindowPickerPanel.Visibility = Visibility.Collapsed;
        _pickerTargetPath = null;
        if (string.IsNullOrWhiteSpace(SearchBox.Text))
            HomePanel.Visibility = Visibility.Visible;
        else
            SearchResultsList.Visibility = Visibility.Visible;
        SearchBox.Focus();
    }

    private void PickerNewWin_Click(object sender, RoutedEventArgs e)
    {
        var path = _pickerTargetPath;
        HideStart();
        if (!string.IsNullOrWhiteSpace(path))
        {
            AppSearchService.Launch(path);
        }
    }

    private void LoadIconAsync(string path, System.Windows.Controls.Image targetImg)
    {
        if (_thumbnailService.TryGetCachedAppIconPng(path, 64, out var cached) && cached is not null)
        {
            targetImg.Source = BytesToBitmap(cached);
            return;
        }

        _ = Task.Run(() =>
        {
            var png = _thumbnailService.GetAppIconPng(path, 64);
            if (png is null) return;
            var bmp = BytesToBitmap(png);
            Dispatcher.BeginInvoke(() => targetImg.Source = bmp);
        });
    }

    private static BitmapSource? BytesToBitmap(byte[] pngBytes)
    {
        try
        {
            var bmp = new BitmapImage();
            using var ms = new MemoryStream(pngBytes);
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var q = SearchBox.Text;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(q) ? Visibility.Visible : Visibility.Collapsed;

        if (string.IsNullOrWhiteSpace(q))
        {
            SearchResultsList.Visibility = Visibility.Collapsed;
            WindowPickerPanel.Visibility = Visibility.Collapsed;
            HomePanel.Visibility = Visibility.Visible;
            return;
        }

        HomePanel.Visibility = Visibility.Collapsed;
        WindowPickerPanel.Visibility = Visibility.Collapsed;
        SearchResultsList.Visibility = Visibility.Visible;

        var state = _stateProvider();
        var matches = _searchService.Search(q, state.Zones, maxResults: 9);
        var rows = matches.Select(m =>
        {
            ImageSource? icon = null;
            if (_thumbnailService.TryGetCachedAppIconPng(m.TargetPath, 64, out var cached) && cached is not null)
            {
                icon = BytesToBitmap(cached);
            }
            return new SearchRowVm
            {
                Title = m.Title,
                Subtitle = m.Subtitle,
                TargetPath = m.TargetPath,
                FallbackTag = m.Kind == "app" ? "APP" : m.Kind == "zone" ? "DIR" : "DOC",
                Icon = icon,
                TitleBrush = _titleBrush,
                SubtitleBrush = _subBrush
            };
        }).ToList();

        SearchResultsList.ItemsSource = rows;
        if (rows.Count > 0) SearchResultsList.SelectedIndex = 0;
    }

    private void SearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Down && SearchResultsList.Visibility == Visibility.Visible && SearchResultsList.Items.Count > 0)
        {
            SearchResultsList.SelectedIndex = (SearchResultsList.SelectedIndex + 1) % SearchResultsList.Items.Count;
            e.Handled = true;
        }
        else if (e.Key == Key.Up && SearchResultsList.Visibility == Visibility.Visible && SearchResultsList.Items.Count > 0)
        {
            SearchResultsList.SelectedIndex = (SearchResultsList.SelectedIndex - 1 + SearchResultsList.Items.Count) % SearchResultsList.Items.Count;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && SearchResultsList.Visibility == Visibility.Visible)
        {
            LaunchSelectedSearchRow();
            e.Handled = true;
        }
    }

    private void SearchResultsList_Click(object sender, MouseButtonEventArgs e) => LaunchSelectedSearchRow();

    private void LaunchSelectedSearchRow()
    {
        if (SearchResultsList.SelectedItem is SearchRowVm row)
        {
            HandleItemLaunch(row.Title, row.TargetPath);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HideStart();
            e.Handled = true;
        }
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        if (IsVisible) HideStart();
    }

    private void LampBtn_Click(object sender, RoutedEventArgs e)
    {
        CycleThemeRequested?.Invoke();
        var state = _stateProvider();
        ApplyThemePalette(state.ResolvedTheme);
        FooterLampBtn.Content = state.ResolvedTheme switch
        {
            ResolvedTheme.Night => "深夜燈",
            ResolvedTheme.Sunset => "夕陽燈",
            _ => "白晝光"
        };
    }

    private void SettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        HideStart();
        OpenSettingsRequested?.Invoke();
    }

    private void Sleep_Click(object sender, RoutedEventArgs e)
    {
        HideStart();
        PowerActionRequested?.Invoke("sleep");
    }

    private void Lock_Click(object sender, RoutedEventArgs e)
    {
        HideStart();
        PowerActionRequested?.Invoke("lock");
    }

    private void RestartAsk_Click(object sender, RoutedEventArgs e)
    {
        _pendingPowerAction = "restart";
        ConfirmPromptText.Text = "確定要重新啟動電腦嗎？";
        ConfirmGoBtn.Content = "確認重新啟動";
        FooterNormalPanel.Visibility = Visibility.Collapsed;
        FooterConfirmPanel.Visibility = Visibility.Visible;
    }

    private void ShutdownAsk_Click(object sender, RoutedEventArgs e)
    {
        _pendingPowerAction = "shutdown";
        ConfirmPromptText.Text = "確定要立即關機嗎？";
        ConfirmGoBtn.Content = "確認關機";
        FooterNormalPanel.Visibility = Visibility.Collapsed;
        FooterConfirmPanel.Visibility = Visibility.Visible;
    }

    private void ConfirmCancel_Click(object sender, RoutedEventArgs e)
    {
        _pendingPowerAction = null;
        FooterConfirmPanel.Visibility = Visibility.Collapsed;
        FooterNormalPanel.Visibility = Visibility.Visible;
    }

    private void ConfirmGo_Click(object sender, RoutedEventArgs e)
    {
        var act = _pendingPowerAction;
        HideStart();
        if (!string.IsNullOrEmpty(act))
        {
            PowerActionRequested?.Invoke(act);
        }
    }
}
