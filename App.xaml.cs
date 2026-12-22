using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using Application = System.Windows.Application;

namespace Hype.Tool;

public partial class App : Application
{
    private const int HotkeyId = 0x5048;
    private const int WmHotkey = 0x0312;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    private HwndSource? taskbarSource;
    private uint taskbarCreated;
    private DateTime globeApplied;

    private NotifyIcon? trayIcon;
    private MainWindow? mainWindow;
    private HwndSource? hotkeySource;
    private bool pickerOpen;
    private SettingsWindow? settingsWindow;

    private Mutex? singleInstance;

    private void Application_Startup(object sender, StartupEventArgs e)
    {
        singleInstance = new Mutex(true, "hype.tool.SingleInstance", out var created);
        if (!created)
        {
            Shutdown();
            return;
        }

        mainWindow = new MainWindow();
        trayIcon = new NotifyIcon
        {
            Text = "hype.tool",
            Icon = LoadIcon(),
            Visible = true
        };
        trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
                ShowWindow();
        };
        MigrateOldSettings();
        InitAutostart();
        var menu = new ContextMenuStrip();
        var autostartItem = new ToolStripMenuItem("Start with Windows") { Checked = IsAutostartEnabled() };
        autostartItem.Click += (_, _) =>
        {
            try
            {
                SetAutostart(!autostartItem.Checked);
            }
            catch
            {
                // registry unavailable; leave the state as it was
            }
            autostartItem.Checked = IsAutostartEnabled();
        };
        menu.Items.Add(autostartItem);
        menu.Items.Add("Settings", null, (_, _) => OpenSettings());
        menu.Items.Add("Exit", null, (_, _) => ShutdownApp());
        trayIcon.ContextMenuStrip = menu;

        hotkeySource = new HwndSource(new HwndSourceParameters("HypeToolHotkeys") { ParentWindow = new IntPtr(-3) });
        hotkeySource.AddHook(HotkeyHook);
        RegisterPickerHotkey();

        // Explorer announces a new taskbar to top-level windows only, so this can't share the message-only one.
        taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        taskbarSource = new HwndSource(new HwndSourceParameters("HypeToolTaskbar") { WindowStyle = 0 });
        taskbarSource.AddHook(TaskbarHook);
        ApplyGlobe(TimeSpan.Zero);
    }

    private IntPtr TaskbarHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == (int)taskbarCreated)
            ApplyGlobe(TimeSpan.FromSeconds(3));
        return IntPtr.Zero;
    }

    // Shows the globe again if it was on before Explorer or this app restarted.
    private async void ApplyGlobe(TimeSpan delay)
    {
        if (!Settings.Current.GlobeIcon || GlobeIconManager.IsEnabled())
            return;

        try
        {
            // If Explorer went down right after the last attempt, don't risk a restart loop.
            if (DateTime.UtcNow - globeApplied < TimeSpan.FromSeconds(60))
            {
                Settings.Current.GlobeIcon = false;
                Settings.Current.Save();
                trayIcon?.ShowBalloonTip(3000, "hype.tool", "Globe icon turned off because Explorer restarted.", ToolTipIcon.Warning);
                return;
            }

            globeApplied = DateTime.UtcNow;
            await Task.Delay(delay);
            await Task.Run(() => GlobeIconManager.SetEnabled(true));
        }
        catch (Exception ex)
        {
            trayIcon?.ShowBalloonTip(3000, "hype.tool", ex.Message, ToolTipIcon.Warning);
        }
    }

    // Returns false if the shortcut is set but another app already owns it.
    private bool RegisterPickerHotkey()
    {
        if (hotkeySource is null)
            return true;

        UnregisterHotKey(hotkeySource.Handle, HotkeyId);
        const uint NoRepeat = 0x4000;
        return !Settings.TryParseHotkey(Settings.Current.ColorPickerHotkey, out var modifiers, out var key)
            || RegisterHotKey(hotkeySource.Handle, HotkeyId, modifiers | NoRepeat, key);
    }

    public void OpenSettings()
    {
        if (settingsWindow is not null)
        {
            settingsWindow.Activate();
            return;
        }

        settingsWindow = new SettingsWindow();
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    public void SaveSettings(Settings updated)
    {
        try
        {
            ProxyManager.ApplySettings(updated);

            // Without its switch there would be no way to bring the normal icon back.
            if (!updated.GlobeIcon)
                GlobeIconManager.SetEnabled(false);
        }
        finally
        {
            mainWindow?.BuildPanel();
        }

        if (!RegisterPickerHotkey())
            trayIcon?.ShowBalloonTip(3000, "hype.tool", $"{updated.ColorPickerHotkey} is used by another app.", ToolTipIcon.Warning);
    }

    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AutostartName = "hype.tool";
    private const string SettingsKeyPath = @"Software\hype.tool";
    private const string OldAutostartName = "PhiToolkit";
    private const string OldSettingsKeyPath = @"Software\PhiToolkit";

    private static bool IsAutostartEnabled()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKeyPath);
        return key?.GetValue(AutostartName) is string;
    }

    private static void SetAutostart(bool enabled)
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (enabled && Environment.ProcessPath is { } path)
            key.SetValue(AutostartName, $"\"{path}\"");
        else
            key.DeleteValue(AutostartName, false);
    }

    // Carries the autostart choice over from the app's old name, then removes the old entries.
    private static void MigrateOldSettings()
    {
        try
        {
            using (var old = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(OldSettingsKeyPath))
            {
                if (old?.GetValue("AutostartInitialized") is null)
                    return;
            }

            using var run = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKeyPath);
            if (run.GetValue(OldAutostartName) is not null)
            {
                SetAutostart(true);
                run.DeleteValue(OldAutostartName, false);
            }

            using var settings = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(SettingsKeyPath);
            settings.SetValue("AutostartInitialized", 1);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(OldSettingsKeyPath, false);
        }
        catch
        {
            // autostart is optional
        }
    }

    // Enables autostart on first run only, so turning it off from the tray menu sticks.
    private static void InitAutostart()
    {
        try
        {
            using var settings = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(SettingsKeyPath);
            if (settings.GetValue("AutostartInitialized") is null)
            {
                SetAutostart(true);
                settings.SetValue("AutostartInitialized", 1);
            }
            else if (IsAutostartEnabled())
            {
                SetAutostart(true); // refresh the path if the exe moved
            }
        }
        catch
        {
            // autostart is optional
        }
    }

    private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            StartColorPicker();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public async void StartColorPicker()
    {
        if (pickerOpen)
            return;

        pickerOpen = true;
        try
        {
            mainWindow?.Hide();
            await Task.Delay(200);

            var screen = SystemInformation.VirtualScreen;
            using var snapshot = new System.Drawing.Bitmap(screen.Width, screen.Height, PixelFormat.Format32bppArgb);
            using (var g = System.Drawing.Graphics.FromImage(snapshot))
                g.CopyFromScreen(screen.Location, System.Drawing.Point.Empty, screen.Size);

            new ColorPickerWindow(snapshot, screen, OnColorPicked).Show();
        }
        catch
        {
            pickerOpen = false;
        }
    }

    private void OnColorPicked(string? hex)
    {
        pickerOpen = false;
        if (hex is null)
            return;

        try
        {
            System.Windows.Clipboard.SetText(hex);
            trayIcon?.ShowBalloonTip(1500, "hype.tool", $"Copied {hex}", ToolTipIcon.None);
        }
        catch (COMException)
        {
            trayIcon?.ShowBalloonTip(1500, "hype.tool", "Could not access the clipboard.", ToolTipIcon.Warning);
        }
    }

    private static System.Drawing.Icon LoadIcon()
    {
        var path = Environment.ProcessPath;
        return (path is not null ? System.Drawing.Icon.ExtractAssociatedIcon(path) : null)
            ?? System.Drawing.SystemIcons.Application;
    }

    private void ShowWindow()
    {
        if (mainWindow is null)
            return;

        if (mainWindow.IsVisible || (DateTime.Now - mainWindow.LastHidden).TotalMilliseconds < 300)
            return;

        mainWindow.ShowFlyout();
    }

    private void ShutdownApp()
    {
        if (trayIcon is not null)
        {
            trayIcon.Visible = false;
            trayIcon.Dispose();
        }

        mainWindow?.AllowClose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        KeyboardLocker.SetLocked(false);
        if (hotkeySource is not null)
        {
            UnregisterHotKey(hotkeySource.Handle, HotkeyId);
            hotkeySource.Dispose();
        }

        taskbarSource?.Dispose();
        trayIcon?.Dispose();
        singleInstance?.Dispose();
        base.OnExit(e);
    }
}
