using System.Runtime.InteropServices;
using System.Text;

namespace Pezhvak.Core.Native;

/// <summary>
/// Minimal Win32 surface used by Pezhvak. Only the keyboard layout of the foreground
/// window and hook modifier state are read here, never the input text.
/// </summary>
internal static class NativeMethods
{
    public const uint WM_INPUTLANGCHANGE = 0x0050;
    public const int LOCALE_SLANGUAGE = 0x03;
    public const int WH_KEYBOARD_LL = 13;
    public const int WM_KEYDOWN = 0x0100;

    public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    public struct KBDLLHOOKSTRUCT
    {
        public int vkCode;
        public int scanCode;
        public int flags;
        public int time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll")]
    public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    public static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    internal static int ShortcutModifiers(int flags) =>
        ((flags & 0x20) != 0 || GetAsyncKeyState(0x12) < 0 ? 1 : 0) |
        (GetAsyncKeyState(0x11) < 0 ? 2 : 0) | (GetAsyncKeyState(0x10) < 0 ? 4 : 0) |
        (GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0 ? 8 : 0);

    // Only the state of shortcut modifiers; never read text or query letter keys.
    internal static bool ShortcutHeld() => GetAsyncKeyState(0x11) < 0 || GetAsyncKeyState(0x12) < 0
        || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    public static extern IntPtr GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    public static extern int GetKeyboardLayoutList(int nCount, [Out] IntPtr[] pqlKind);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern int GetLocaleInfo(uint lcid, int lcType, StringBuilder lpwd, int cch);

    public static uint ThreadIdOfForegroundWindow()
    {
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
            return 0;

        return GetWindowThreadProcessId(foreground, out _);
    }

    /// <summary>
    /// Reads a foreground window, its input thread and that thread's layout as one
    /// validated sample. The foreground handle is checked again after GetKeyboardLayout.
    /// A focus change during the read is marked unstable instead of returning a layout
    /// belonging to a different window.
    /// </summary>
    public static (IntPtr Window, uint ThreadId, uint Hkl, bool Stable) ReadForegroundLayout()
    {
        IntPtr before = GetForegroundWindow();
        if (before == IntPtr.Zero)
            return (IntPtr.Zero, 0, 0, true);

        uint thread = GetWindowThreadProcessId(before, out _);
        if (thread == 0)
            return (before, 0, 0, true);

        IntPtr layout = KeyboardLayoutForThread(thread);
        IntPtr after = GetForegroundWindow();
        uint afterThread = after == before ? thread : GetWindowThreadProcessId(after, out _);
        bool stable = after == before && afterThread == thread;

        if (!stable)
            return (after, afterThread, 0, false);

        uint hkl = layout == IntPtr.Zero ? 0 : (uint)(long)layout;
        return (before, thread, hkl, true);
    }

    public static uint KeyboardLayoutForForegroundWindow()
        => ReadForegroundLayout().Hkl;

    public static IntPtr KeyboardLayoutForThread(uint threadId)
    {
        if (threadId == 0)
            return IntPtr.Zero;

        return GetKeyboardLayout(threadId);
    }
}