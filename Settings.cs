using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Input;

namespace Hype.Tool;

public enum ItemKind
{
    WindowsProxy,
    EnvironmentProxy,
    ClaudeProxy,
    GitProxy,
    RefreshRate,
    ColorPicker,
    KeyboardLock,
    RecycleBin,
    GlobeIcon,
    OpenFolder
}

public sealed class PanelItem
{
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";

    public PanelItem Clone() => (PanelItem)MemberwiseClone();
}

public sealed class ProxySettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 8080;
    public string Username { get; set; } = "";

    // Encrypted for the current Windows user, so the file never holds the plain password.
    public string ProtectedPassword { get; set; } = "";

    [JsonIgnore]
    public string Password
    {
        get
        {
            if (ProtectedPassword.Length == 0)
                return "";

            try
            {
                var data = ProtectedData.Unprotect(Convert.FromBase64String(ProtectedPassword), null, DataProtectionScope.CurrentUser);
                return Encoding.UTF8.GetString(data);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                return "";
            }
        }
        set => ProtectedPassword = value.Length == 0
            ? ""
            : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
    }

    [JsonIgnore]
    public bool IsConfigured => Host.Length > 0;

    [JsonIgnore]
    public string HostPort => $"{Host}:{Port}";

    [JsonIgnore]
    public string Url
    {
        get
        {
            if (!IsConfigured)
                return "";

            var credentials = "";
            if (Username.Length > 0)
            {
                credentials = Uri.EscapeDataString(Username);
                if (Password.Length > 0)
                    credentials += ":" + Uri.EscapeDataString(Password);
                credentials += "@";
            }

            return $"http://{credentials}{HostPort}";
        }
    }
}

public sealed class Settings
{
    public ProxySettings Proxy { get; set; } = new();
    public List<PanelItem> Items { get; set; } = DefaultItems();

    // Opened by the Open Folder item.
    public string FolderPath { get; set; } = "";
    public int LowRefreshRate { get; set; } = 60;
    public string ColorPickerHotkey { get; set; } = "Win+Shift+C";

    // Remembered so the globe comes back after Explorer or Windows restarts.
    public bool GlobeIcon { get; set; }

    public static string FilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "hype.tool", "settings.json");

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private static Settings? current;

    public static Settings Current => current ??= Load();

    public static string DefaultName(ItemKind kind) => kind switch
    {
        ItemKind.WindowsProxy => "Settings Proxy",
        ItemKind.EnvironmentProxy => "EV Proxy",
        ItemKind.ClaudeProxy => "Claude Proxy",
        ItemKind.GitProxy => "Git Proxy",
        ItemKind.RefreshRate => "Low Refresh Rate",
        ItemKind.ColorPicker => "Color Picker",
        ItemKind.KeyboardLock => "Lock Keyboard",
        ItemKind.RecycleBin => "Recycle Bin",
        ItemKind.GlobeIcon => "Globe Icon",
        ItemKind.OpenFolder => "Open Folder",
        _ => kind.ToString()
    };

    private static List<PanelItem> DefaultItems() => Enum.GetValues<ItemKind>()
        .Select(kind => new PanelItem { Kind = kind, Name = DefaultName(kind) })
        .ToList();

    private static Settings Load()
    {
        if (!File.Exists(FilePath))
            return new Settings();

        try
        {
            var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
            loaded.Proxy ??= new ProxySettings();
            loaded.Items ??= DefaultItems();
            return loaded;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file so the next save doesn't destroy it.
            try { File.Copy(FilePath, FilePath + ".invalid", true); } catch (IOException) { }
            return new Settings();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, Json));
        File.Move(temporary, FilePath, true);
        current = this;
    }

    // Accepts text such as "Win+Shift+C". Needs at least one modifier and exactly one key.
    public static bool TryParseHotkey(string text, out uint modifiers, out uint key)
    {
        modifiers = 0;
        key = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            var modifier = part.ToLowerInvariant() switch
            {
                "alt" => 0x1u,
                "ctrl" or "control" => 0x2u,
                "shift" => 0x4u,
                "win" => 0x8u,
                _ => 0u
            };

            if (modifier != 0)
            {
                modifiers |= modifier;
                continue;
            }

            var name = part.Length == 1 && char.IsDigit(part[0]) ? "D" + part : part;
            if (key != 0 || int.TryParse(name, out _) || !Enum.TryParse<Key>(name, true, out var parsed))
                return false;

            key = (uint)KeyInterop.VirtualKeyFromKey(parsed);
        }

        return modifiers != 0 && key != 0;
    }
}
