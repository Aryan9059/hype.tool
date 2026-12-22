using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Color = System.Windows.Media.Color;
using System.Windows.Threading;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;

namespace Hype.Tool;

public partial class MainWindow : Window
{
    private bool loading;
    private bool allowClose;
    private bool closing;
    private bool statusShown;
    private readonly DispatcherTimer statusTimer = new() { Interval = TimeSpan.FromSeconds(5) };

    private readonly DispatcherTimer trafficTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private long lastRx, lastTx;
    private DateTime lastSample;

    public DateTime LastHidden { get; private set; } = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        ItemsScroll.MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 260);
        trafficTimer.Tick += (_, _) => UpdateTraffic();
        statusTimer.Tick += (_, _) => HideStatus();
        BuildPanel();
    }

    public void AllowClose()
    {
        allowClose = true;
        Close();
    }

    public void ShowFlyout()
    {
        ReloadState();
        closing = false;
        HideStatus(false);
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width;
        if (!IsVisible)
        {
            MainCard.BeginAnimation(OpacityProperty, null);
            MainSlide.BeginAnimation(TranslateTransform.YProperty, null);
            Show();
            UpdateLayout();
            Top = area.Bottom - 52 - ActualHeight;
        }
        Activate();
        Animate(MainCard, MainSlide, 1, 0);

        lastSample = default;
        TrafficText.Text = "↓ 0 B/s   ↑ 0 B/s";
        UpdateTraffic();
        trafficTimer.Start();
    }

    private static (long Rx, long Tx) ReadCounters()
    {
        long rx = 0, tx = 0;
        foreach (var nic in System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != System.Net.NetworkInformation.OperationalStatus.Up ||
                nic.NetworkInterfaceType is System.Net.NetworkInformation.NetworkInterfaceType.Loopback
                    or System.Net.NetworkInformation.NetworkInterfaceType.Tunnel)
                continue;

            try
            {
                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
            catch
            {
                // adapter without statistics; skip it
            }
        }
        return (rx, tx);
    }

    private static string FormatRate(double bytesPerSecond) => bytesPerSecond switch
    {
        >= 1024 * 1024 => $"{bytesPerSecond / (1024 * 1024):0.0} MB/s",
        >= 1024 => $"{bytesPerSecond / 1024:0} KB/s",
        _ => $"{bytesPerSecond:0} B/s"
    };

    private void UpdateTraffic()
    {
        try
        {
            var (rx, tx) = ReadCounters();
            var now = DateTime.UtcNow;
            var seconds = (now - lastSample).TotalSeconds;
            if (lastSample != default && seconds > 0 && rx >= lastRx && tx >= lastTx)
                TrafficText.Text = $"↓ {FormatRate((rx - lastRx) / seconds)}   ↑ {FormatRate((tx - lastTx) / seconds)}";
            lastRx = rx;
            lastTx = tx;
            lastSample = now;
        }
        catch
        {
            // keep the last reading
        }
    }

    private void ShowStatus(string message, bool error = false)
    {
        StatusText.Text = message;
        StatusCard.BorderBrush = error ? new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0x00)) : (SolidColorBrush)FindResource("Accent");
        statusTimer.Stop();
        statusTimer.Start();

        if (!statusShown)
        {
            statusShown = true;
            StatusCard.Visibility = Visibility.Visible;
            Animate(StatusCard, StatusSlide, 1, 0);
        }
    }

    private void HideStatus(bool animate = true)
    {
        statusTimer.Stop();
        if (!statusShown)
            return;

        statusShown = false;
        if (!animate || !IsVisible)
        {
            StatusCard.BeginAnimation(OpacityProperty, null);
            StatusSlide.BeginAnimation(TranslateTransform.YProperty, null);
            StatusCard.Visibility = Visibility.Collapsed;
            return;
        }

        Animate(StatusCard, StatusSlide, 0, 12, () =>
        {
            if (!statusShown)
                StatusCard.Visibility = Visibility.Collapsed;
        });
    }

    private static void Animate(UIElement element, TranslateTransform slide, double opacity, double offset, Action? completed = null, int ms = 220)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(ms);
        var fade = new DoubleAnimation(opacity, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
        if (completed is not null)
            fade.Completed += (_, _) => completed();

        element.BeginAnimation(OpacityProperty, fade);
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, duration) { EasingFunction = ease });
    }

    private void HideFlyout()
    {
        if (!IsVisible || closing)
            return;

        trafficTimer.Stop();
        closing = true;
        LastHidden = DateTime.Now;
        Animate(MainCard, MainSlide, 0, 16, () =>
        {
            if (!closing)
                return;
            closing = false;
            Hide();
        }, 160);
    }

    private readonly Dictionary<ItemKind, List<CheckBox>> toggles = new();

    public void BuildPanel()
    {
        var settings = Settings.Current;
        ItemsGrid.Children.Clear();
        toggles.Clear();
        foreach (var item in settings.Items)
            ItemsGrid.Children.Add(BuildCard(item));

        // Without its switch there would be no way to unlock the keyboard.
        if (!toggles.ContainsKey(ItemKind.KeyboardLock))
            KeyboardLocker.SetLocked(false);

        ReloadState();
    }

    private Border BuildCard(PanelItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock
        {
            Text = item.Name,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0)
        });

        FrameworkElement control = item.Kind switch
        {
            ItemKind.ColorPicker => ActionButton("Pick", () => ((App)System.Windows.Application.Current).StartColorPicker()),
            ItemKind.RecycleBin => ActionButton("Open", () => System.Diagnostics.Process.Start("explorer.exe", "shell:RecycleBinFolder")),
            ItemKind.OpenFolder => ActionButton("Open", OpenFolder),
            _ => Toggle(item.Kind)
        };
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);

        return new Border { Style = (Style)FindResource("Card"), Child = grid, MinHeight = 52 };
    }

    private Button ActionButton(string text, Action action)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("ActionButton") };
        button.Click += (_, _) =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                ShowStatus(ex.Message, true);
            }
        };
        return button;
    }

    private CheckBox Toggle(ItemKind kind)
    {
        var toggle = new CheckBox { Style = (Style)FindResource("SwitchToggle") };
        if (kind == ItemKind.GitProxy)
            toggle.ToolTip = "Git command line and GitHub Desktop";
        else if (kind == ItemKind.GlobeIcon)
            toggle.ToolTip = "Show a globe instead of the taskbar network icon";

        RoutedEventHandler changed = (_, _) => ToggleChanged(kind, toggle);
        toggle.Checked += changed;
        toggle.Unchecked += changed;

        if (!toggles.TryGetValue(kind, out var list))
            toggles[kind] = list = new List<CheckBox>();
        list.Add(toggle);
        return toggle;
    }

    public void ReloadState()
    {
        loading = true;
        foreach (var (kind, list) in toggles)
        {
            var on = kind switch
            {
                ItemKind.WindowsProxy => ProxyManager.IsWindowsProxyEnabled(),
                ItemKind.EnvironmentProxy => ProxyManager.IsEnvironmentProxyEnabled(),
                ItemKind.ClaudeProxy => ProxyManager.IsClaudeProxyEnabled(),
                ItemKind.GitProxy => ProxyManager.IsGitProxyEnabled(),
                ItemKind.RefreshRate => DisplayManager.IsLowRefreshRate(),
                ItemKind.KeyboardLock => KeyboardLocker.IsLocked,
                ItemKind.GlobeIcon => GlobeIconManager.IsEnabled(),
                _ => false
            };
            foreach (var toggle in list)
                toggle.IsChecked = on;
        }
        loading = false;
    }

    private async void ToggleChanged(ItemKind kind, CheckBox toggle)
    {
        if (loading)
            return;

        var enabled = toggle.IsChecked == true;
        var needsProxy = kind is ItemKind.WindowsProxy or ItemKind.EnvironmentProxy or ItemKind.ClaudeProxy or ItemKind.GitProxy;
        if (enabled && needsProxy && !Settings.Current.Proxy.IsConfigured)
        {
            ReloadState();
            ShowStatus("Set up your proxy in Settings first.", true);
            return;
        }

        toggle.IsEnabled = false;
        try
        {
            switch (kind)
            {
                case ItemKind.WindowsProxy:
                    ProxyManager.SetWindowsProxy(enabled);
                    ShowStatus(enabled ? "Windows proxy enabled." : "Windows proxy disabled.");
                    break;

                case ItemKind.EnvironmentProxy:
                    await Task.Run(() => ProxyManager.SetEnvironmentProxy(enabled));
                    ShowStatus(enabled
                        ? "User environment variables updated. Restart terminals and apps to apply."
                        : "User proxy environment variables removed. Restart terminals and apps to apply.");
                    break;

                case ItemKind.ClaudeProxy:
                    ProxyManager.SetClaudeProxy(enabled);
                    ShowStatus(enabled
                        ? "Claude Code proxy added to settings.json."
                        : "Claude Code proxy removed from settings.json.");
                    break;

                case ItemKind.GitProxy:
                    var reachable = await Task.Run(() =>
                    {
                        ProxyManager.SetGitProxy(enabled);
                        return !enabled || ProxyManager.IsProxyReachable();
                    });

                    if (!reachable)
                        ShowStatus("Git proxy on, but the proxy isn't reachable from this network. Git and GitHub Desktop will fail until you turn it off or connect to it.", true);
                    else
                        ShowStatus(enabled
                            ? "Git and GitHub Desktop now use the proxy."
                            : "Git and GitHub Desktop now connect directly.");
                    break;

                case ItemKind.RefreshRate:
                    var hz = await Task.Run(() => DisplayManager.SetLowRefreshRate(enabled));
                    ShowStatus($"Refresh rate set to {hz} Hz.");
                    break;

                case ItemKind.GlobeIcon:
                    await Task.Run(() => GlobeIconManager.SetEnabled(enabled));
                    Settings.Current.GlobeIcon = enabled;
                    Settings.Current.Save();
                    ShowStatus(enabled ? "Taskbar network icon is now a globe." : "Taskbar network icon restored.");
                    break;

                case ItemKind.KeyboardLock:
                    KeyboardLocker.SetLocked(enabled);
                    ShowStatus(enabled ? "Keyboard locked. Trackpad still works." : "Keyboard unlocked.");
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowError(ex);
        }
        finally
        {
            toggle.IsEnabled = true;
        }
    }

    private void OpenFolder()
    {
        var folder = Environment.ExpandEnvironmentVariables(Settings.Current.FolderPath);
        if (folder.Length == 0)
        {
            ShowStatus("Choose a folder in Settings first.", true);
            return;
        }

        if (!System.IO.Directory.Exists(folder))
        {
            ShowStatus("Folder not found.", true);
            return;
        }

        System.Diagnostics.Process.Start("explorer.exe", $"\"{folder}\"");
    }

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        ((App)System.Windows.Application.Current).OpenSettings();

    private void ShowError(Exception ex)
    {
        ReloadState();
        ShowStatus(ex.Message, true);
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (allowClose || !IsVisible)
            return;

        HideFlyout();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (allowClose)
            return;

        e.Cancel = true;
        HideFlyout();
    }
}
