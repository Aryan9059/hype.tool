using System.Runtime.InteropServices;

namespace Hype.Tool;

internal static class DisplayManager
{
    private static int LowHz => Settings.Current.LowRefreshRate;

    private const int EnumCurrentSettings = -1;
    private const uint DmDisplayFrequency = 0x400000;
    private const uint CdsUpdateRegistry = 0x1;
    private const int DispChangeSuccessful = 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettingsEx(string? deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    private static DevMode NewDevMode() => new() { dmDeviceName = "", dmFormName = "", dmSize = (ushort)Marshal.SizeOf<DevMode>() };

    public static int GetCurrentHz()
    {
        var mode = NewDevMode();
        return EnumDisplaySettings(null, EnumCurrentSettings, ref mode) ? (int)mode.dmDisplayFrequency : 0;
    }

    public static bool IsLowRefreshRate()
    {
        var hz = GetCurrentHz();
        return hz > 0 && hz <= LowHz;
    }

    public static int SetLowRefreshRate(bool low)
    {
        var current = NewDevMode();
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref current))
            throw new InvalidOperationException("Unable to read the current display mode.");

        var target = low ? LowHz : HighestHz(current);
        if (target == (int)current.dmDisplayFrequency)
            return target;

        current.dmDisplayFrequency = (uint)target;
        current.dmFields = DmDisplayFrequency;
        var result = ChangeDisplaySettingsEx(null, ref current, IntPtr.Zero, CdsUpdateRegistry, IntPtr.Zero);
        if (result != DispChangeSuccessful)
            throw new InvalidOperationException($"Windows could not switch the display to {target} Hz (code {result}).");

        return target;
    }

    private static int HighestHz(DevMode current)
    {
        var best = (int)current.dmDisplayFrequency;
        var mode = NewDevMode();
        for (var i = 0; EnumDisplaySettings(null, i, ref mode); i++)
        {
            if (mode.dmPelsWidth == current.dmPelsWidth && mode.dmPelsHeight == current.dmPelsHeight &&
                mode.dmBitsPerPel == current.dmBitsPerPel && (int)mode.dmDisplayFrequency > best)
                best = (int)mode.dmDisplayFrequency;
        }

        return best;
    }
}
