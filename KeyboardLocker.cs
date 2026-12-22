using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Hype.Tool;

internal static class KeyboardLocker
{
    private const int WhKeyboardLl = 13;
    private const uint LlkhfInjected = 0x10;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    // Held in a field so the delegate isn't collected while the hook is installed.
    private static readonly HookProc Proc = Callback;
    private static IntPtr hook;

    public static bool IsLocked => hook != IntPtr.Zero;

    public static void SetLocked(bool locked)
    {
        if (locked == IsLocked)
            return;

        if (locked)
        {
            using var module = Process.GetCurrentProcess().MainModule;
            hook = SetWindowsHookEx(WhKeyboardLl, Proc, GetModuleHandle(module?.ModuleName), 0);
            if (hook == IntPtr.Zero)
                throw new InvalidOperationException("Could not lock the keyboard.");
        }
        else
        {
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }
    }

    private static IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            if ((info.flags & LlkhfInjected) == 0)
                return (IntPtr)1;
        }

        return CallNextHookEx(hook, nCode, wParam, lParam);
    }
}
