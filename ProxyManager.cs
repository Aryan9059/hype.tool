using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace Hype.Tool;

internal static class ProxyManager
{
    private static ProxySettings Proxy => Settings.Current.Proxy;
    private static string ProxyUrl => Proxy.Url;
    private const string InternetSettingsKey = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const int InternetOptionSettingsChanged = 39;
    private const int InternetOptionRefresh = 37;

    [DllImport("wininet.dll", SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    public static bool IsWindowsProxyEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, false);
        return Convert.ToInt32(key?.GetValue("ProxyEnable", 0) ?? 0) == 1;
    }

    public static void SetWindowsProxy(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(InternetSettingsKey, true)
            ?? throw new InvalidOperationException("Unable to open Windows Internet Settings.");

        if (Proxy.IsConfigured)
            key.SetValue("ProxyServer", Proxy.HostPort, RegistryValueKind.String);
        key.SetValue("ProxyEnable", enabled ? 1 : 0, RegistryValueKind.DWord);
        InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
        InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
    }

    public static bool IsEnvironmentProxyEnabled()
    {
        var env = Environment.GetEnvironmentVariable("HTTP_PROXY", EnvironmentVariableTarget.User);
        var envHttps = Environment.GetEnvironmentVariable("HTTPS_PROXY", EnvironmentVariableTarget.User);
        return Proxy.IsConfigured && env == ProxyUrl && envHttps == ProxyUrl;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam,
        uint flags, uint timeout, out IntPtr result);

    public static void SetEnvironmentProxy(bool enabled)
    {
        var names = new[] { "HTTP_PROXY", "HTTPS_PROXY", "http_proxy", "https_proxy" };

        // Write the registry directly and broadcast once; Environment.SetEnvironmentVariable
        // broadcasts after every variable, which blocks on unresponsive windows.
        using (var key = Registry.CurrentUser.CreateSubKey("Environment", true)
            ?? throw new InvalidOperationException("Unable to open the user environment."))
        {
            foreach (var name in names)
                SetOrDelete(key, name, enabled ? ProxyUrl : null);

            SetOrDelete(key, "NODE_USE_ENV_PROXY", enabled ? "1" : null);
        }

        const uint HwndBroadcast = 0xFFFF, WmSettingChange = 0x1A, AbortIfHung = 0x2;
        SendMessageTimeout((IntPtr)HwndBroadcast, WmSettingChange, IntPtr.Zero, "Environment",
            AbortIfHung, 500, out _);
    }

    private static void SetOrDelete(RegistryKey key, string name, string? value)
    {
        if (value is null)
            key.DeleteValue(name, false);
        else
            key.SetValue(name, value, RegistryValueKind.String);
    }

    public static bool IsClaudeProxyEnabled()
    {
        var path = ClaudeSettingsPath;
        if (!Proxy.IsConfigured || !File.Exists(path))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("env", out var env) || env.ValueKind != JsonValueKind.Object)
                return false;

            return env.TryGetProperty("HTTP_PROXY", out var http) &&
                   env.TryGetProperty("HTTPS_PROXY", out var https) &&
                   http.GetString() == ProxyUrl &&
                   https.GetString() == ProxyUrl;
        }
        catch
        {
            return false;
        }
    }

    public static void SetClaudeProxy(bool enabled)
    {
        var path = ClaudeSettingsPath;
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        JsonObject root;
        if (File.Exists(path))
        {
            var parsed = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path));
            root = parsed as System.Text.Json.Nodes.JsonObject
                ?? throw new InvalidDataException("Claude Code settings.json must contain a JSON object.");
        }
        else
        {
            root = new System.Text.Json.Nodes.JsonObject();
        }

        var env = root["env"] as System.Text.Json.Nodes.JsonObject;
        if (env is null)
        {
            if (root["env"] is not null && root["env"]!.GetValueKind() != JsonValueKind.Object)
                throw new InvalidDataException("The env property in Claude Code settings.json is not an object.");

            if (enabled)
            {
                env = new System.Text.Json.Nodes.JsonObject();
                root["env"] = env;
            }
        }

        if (env is not null)
        {
            // Disabling blanks the values instead of removing the keys.
            var names = new[] { "HTTP_PROXY", "HTTPS_PROXY", "http_proxy", "https_proxy" };
            foreach (var name in names)
                env[name] = enabled ? ProxyUrl : "";
        }

        if (File.Exists(path))
            File.Copy(path, path + ".bak", true);

        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    private static string ClaudeSettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "settings.json");

    // Git reads http.proxy for both HTTP and HTTPS remotes; there is no https.proxy setting.
    // GitHub Desktop's bundled Git reads the same global config, and http.proxy beats the
    // http_proxy/https_proxy variables Desktop inherits or derives from the Windows proxy.
    private const string GitProxyKey = "http.proxy";

    public static bool IsGitProxyEnabled()
    {
        try
        {
            var (exitCode, output, _) = RunGit("config", "--global", "--get", GitProxyKey);
            return Proxy.IsConfigured && exitCode == 0 && output.Trim() == ProxyUrl;
        }
        catch
        {
            return false;
        }
    }

    public static void SetGitProxy(bool enabled)
    {
        // Off writes an empty value rather than removing the key: empty means "connect directly",
        // whereas with no key Git falls back to any proxy variables in its environment.
        var (exitCode, _, error) = RunGit("config", "--global", "--replace-all", GitProxyKey, enabled ? ProxyUrl : "");

        if (exitCode != 0)
            throw new InvalidOperationException(error.Length > 0 ? error : $"git config failed with exit code {exitCode}.");
    }

    public static bool IsProxyReachable()
    {
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync(Proxy.Host, Proxy.Port).Wait(1500) && client.Connected;
        }
        catch
        {
            return false;
        }
    }

    // Saves new settings and moves every place that was using the old proxy over to the new one.
    public static void ApplySettings(Settings updated)
    {
        var old = Proxy;
        if (old.Url == updated.Proxy.Url)
        {
            updated.Save();
            return;
        }

        var windows = IsWindowsProxyEnabled() && IsWindowsProxyServer(old.HostPort);
        var environment = IsEnvironmentProxyEnabled();
        var claude = IsClaudeProxyEnabled();
        var git = IsGitProxyEnabled();

        updated.Save();
        var on = updated.Proxy.IsConfigured;
        if (windows) SetWindowsProxy(on);
        if (environment) SetEnvironmentProxy(on);
        if (claude) SetClaudeProxy(on);
        if (git) SetGitProxy(on);
    }

    private static bool IsWindowsProxyServer(string hostPort)
    {
        using var key = Registry.CurrentUser.OpenSubKey(InternetSettingsKey, false);
        return key?.GetValue("ProxyServer") as string == hostPort;
    }

    private static (int ExitCode, string Output, string Error) RunGit(params string[] arguments)
    {
        var info = new ProcessStartInfo("git")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);

        Process process;
        try
        {
            process = Process.Start(info) ?? throw new InvalidOperationException("Unable to start Git.");
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("Git was not found on PATH.");
        }

        using (process)
        {
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();

            if (!process.WaitForExit(5000))
            {
                process.Kill();
                throw new TimeoutException("Git did not respond.");
            }

            return (process.ExitCode, output.Result, error.Result.Trim());
        }
    }
}
