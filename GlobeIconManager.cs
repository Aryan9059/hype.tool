using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Hype.Tool;

// Replaces the taskbar's network icon with a globe, using native/globe.cpp inside Explorer.
internal static class GlobeIconManager
{
    private const string EventPrefix = @"Local\hype.tool.GlobeIcon.";
    private static readonly Guid Clsid = new("6E0A3C52-8D0B-4B57-9F43-2B6C1D7A5E10");
    private static readonly object Gate = new();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? title);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("Windows.UI.Xaml.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int InitializeXamlDiagnosticsEx(string endPoint, uint processId, string diagnosticsDll,
        string tapDll, Guid tapClsid, string? data);

    // The events belong to Explorer, so they disappear when it restarts.
    public static bool IsEnabled()
    {
        if (!EventWaitHandle.TryOpenExisting(EventPrefix + "Active", out var active))
            return false;

        using (active)
            return active.WaitOne(0);
    }

    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            if (IsEnabled() == enabled)
                return;

            if (EventWaitHandle.TryOpenExisting(EventPrefix + (enabled ? "On" : "Off"), out var signal))
            {
                using (signal)
                    signal.Set();
            }
            else
            {
                Inject();
            }

            for (var i = 0; i < 100; i++)
            {
                if (IsEnabled() == enabled)
                    return;
                Thread.Sleep(100);
            }

            throw new TimeoutException(enabled
                ? "The taskbar network icon could not be found."
                : "The taskbar network icon could not be restored.");
        }
    }

    private static void Inject()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero)
            throw new InvalidOperationException("The taskbar is not running.");

        GetWindowThreadProcessId(taskbar, out var processId);
        var dll = ExtractDll();

        // Each XAML connection has a numbered name; try them until one exists.
        const int NotFound = unchecked((int)0x80070490);
        var result = NotFound;
        for (var i = 1; i <= 1000 && result == NotFound; i++)
            result = InitializeXamlDiagnosticsEx($"VisualDiagConnection{i}", processId, "", dll, Clsid, null);

        if (result < 0)
            throw new InvalidOperationException($"Could not connect to the taskbar (0x{result:X8}).");
    }

    // Explorer keeps the DLL open, so it runs from a copy named after its contents.
    private static string ExtractDll()
    {
        using var resource = typeof(GlobeIconManager).Assembly.GetManifestResourceStream("globe.dll")
            ?? throw new InvalidOperationException("This build does not include globe.dll.");
        var bytes = new byte[resource.Length];
        resource.ReadExactly(bytes);

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "hype.tool");
        var path = Path.Combine(folder, $"globe-{Convert.ToHexString(SHA256.HashData(bytes))[..12]}.dll");
        Directory.CreateDirectory(folder);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            File.WriteAllBytes(path, bytes);

        foreach (var old in Directory.GetFiles(folder, "globe-*.dll"))
        {
            if (old == path)
                continue;
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // still in use
        }

        return path;
    }
}
