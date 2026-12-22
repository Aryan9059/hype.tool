using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Button = System.Windows.Controls.Button;
using TextBox = System.Windows.Controls.TextBox;

namespace Hype.Tool;

public partial class SettingsWindow : Window
{
    private readonly List<PanelItem> items;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public SettingsWindow()
    {
        InitializeComponent();

        // Dark title bar to match the panel.
        SourceInitialized += (_, _) =>
        {
            var dark = 1;
            _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
        };

        var settings = Settings.Current;
        items = settings.Items.Select(item => item.Clone()).ToList();
        HostBox.Text = settings.Proxy.Host;
        PortBox.Text = settings.Proxy.Port.ToString();
        UserBox.Text = settings.Proxy.Username;
        PasswordBox.Password = settings.Proxy.Password;
        FolderBox.Text = settings.FolderPath;
        RefreshBox.Text = settings.LowRefreshRate.ToString();
        HotkeyBox.Text = settings.ColorPickerHotkey;
        BuildRows();
    }

    private void BuildRows()
    {
        ItemRows.Children.Clear();
        for (var i = 0; i < items.Count; i++)
            ItemRows.Children.Add(BuildRow(i));

        // Each item appears once; only the ones not on the panel can be added.
        AddButtons.Children.Clear();
        foreach (var kind in Enum.GetValues<ItemKind>())
        {
            if (items.Any(item => item.Kind == kind))
                continue;

            var name = Settings.DefaultName(kind);
            var button = SmallButton("+ " + name, () =>
            {
                items.Add(new PanelItem { Kind = kind, Name = name });
                BuildRows();
            });
            button.Margin = new Thickness(0, 0, 8, 8);
            AddButtons.Children.Add(button);
        }
        AddLabel.Visibility = AddButtons.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FrameworkElement BuildRow(int index)
    {
        var item = items[index];
        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal };
        DockPanel.SetDock(buttons, Dock.Right);
        buttons.Children.Add(IconButton("\uE70E", "Move up", () => Move(index, -1)));
        buttons.Children.Add(IconButton("\uE70D", "Move down", () => Move(index, 1)));
        buttons.Children.Add(IconButton("\uE74D", "Remove", () =>
        {
            items.RemoveAt(index);
            BuildRows();
        }));

        var name = Field(item.Name, "Name", text => item.Name = text);
        var row = new DockPanel();
        row.Children.Add(buttons);

        row.Children.Add(name);
        row.Margin = new Thickness(0, 0, 0, 6);
        return row;
    }

    private void Move(int index, int step)
    {
        var other = index + step;
        if (other < 0 || other >= items.Count)
            return;

        (items[index], items[other]) = (items[other], items[index]);
        BuildRows();
    }

    private TextBox Field(string text, string hint, Action<string> changed)
    {
        var box = new TextBox { Text = text, ToolTip = hint, Style = (Style)FindResource("Field") };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    private Button SmallButton(string text, Action action)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("ActionButton") };
        button.Click += (_, _) => action();
        return button;
    }

    private Button IconButton(string glyph, string hint, Action action)
    {
        var button = new Button
        {
            Style = (Style)FindResource("IconButton"),
            ToolTip = hint,
            Content = new TextBlock
            {
                Text = glyph,
                FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")
            }
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog();
        if (dialog.ShowDialog(this) == true)
            FolderBox.Text = dialog.FolderName;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private string? Validate(out int port, out int hz)
    {
        hz = 0;
        var host = HostBox.Text.Trim();
        if (!int.TryParse(PortBox.Text, out port) || port is < 1 or > 65535)
            return "Port must be a number from 1 to 65535.";
        if (host.Length > 0 && Uri.CheckHostName(host) == UriHostNameType.Unknown)
            return "Host must be a name or IP address only, without http:// or a port.";
        if (!int.TryParse(RefreshBox.Text, out hz) || hz is < 1 or > 1000)
            return "Refresh rate must be a whole number of Hz.";
        var hotkey = HotkeyBox.Text.Trim();
        if (hotkey.Length > 0 && !Settings.TryParseHotkey(hotkey, out _, out _))
            return "Shortcut needs a modifier and a key, such as Win+Shift+C.";
        if (items.Any(item => string.IsNullOrWhiteSpace(item.Name)))
            return "Every panel item needs a name.";
        return null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var error = Validate(out var port, out var hz);
        if (error is not null)
        {
            ErrorText.Text = error;
            return;
        }

        try
        {
            var updated = new Settings
            {
                Items = items,
                FolderPath = FolderBox.Text.Trim(),
                LowRefreshRate = hz,
                ColorPickerHotkey = HotkeyBox.Text.Trim(),
                GlobeIcon = Settings.Current.GlobeIcon && items.Any(item => item.Kind == ItemKind.GlobeIcon),
                Proxy = new ProxySettings
                {
                    Host = HostBox.Text.Trim(),
                    Port = port,
                    Username = UserBox.Text.Trim(),
                    Password = PasswordBox.Password
                }
            };
            ((App)System.Windows.Application.Current).SaveSettings(updated);
            Close();
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
        }
    }
}
