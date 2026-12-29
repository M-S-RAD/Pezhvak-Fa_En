using System.Runtime.InteropServices;
using System.Text;
using Pezhvak.Core.Services;
using static Pezhvak.App.CorrectionEditor;

namespace Pezhvak.App;

// Short single-line Win32 Edit controls, including Explorer's in-place rename field.
// Use only system-marshalled messages. Never read a whole document or type blindly.
internal static class NativeEdit
{
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern int GetWindowLongW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(nint hwnd, StringBuilder name, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint w, StringBuilder buffer, uint flags, uint timeout, out nint result);

    private static nint Focus(uint thread)
    {
        var info = new GuiInfo { Size = Marshal.SizeOf<GuiInfo>() };
        return GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
    }

    internal static Result? Try(nint window, uint thread, uint active, uint[] layouts, uint? target, CancellationToken token)
    {
        var h = Focus(thread);
        var name = new StringBuilder(96);
        if (h == 0 || GetClassNameW(h, name, name.Capacity) == 0 || !name.ToString().Equals("Edit", StringComparison.OrdinalIgnoreCase)) return null;
        bool Current() => !token.IsCancellationRequested && GetForegroundWindow() == window && Focus(thread) == h && IsWindowEnabled(h);
        bool Msg(uint m, nint a, nint b, out nint result) => SendMessageTimeoutW(h,m,a,b,2,250,out result) != 0;
        bool Safe() => Current() && (GetWindowLongW(h,-16) & 0x820) == 0 && Msg(0xD2,0,0,out var mask) && mask == 0;
        if (!Safe()) return Result.Protected;
        if ((GetWindowLongW(h,-16) & 4) != 0 || !Msg(14,0,0,out var size) || size > LayoutCorrection.Limit) return null;
        string? Read()
        {
            var buffer = new StringBuilder(LayoutCorrection.Limit + 1);
            return Safe() && SendMessageTimeoutW(h,13,buffer.Capacity,buffer,2,250,out _) != 0 ? buffer.ToString() : null;
        }
        if (!Msg(0xB0,0,0,out var sel)) return null;
        int start = (int)sel & 65535, end = ((int)sel >> 16) & 65535;
        var text = Read();
        if (text == null || text.Length != size || end > size || start > end) return null;
        var plan = LayoutCorrection.Plan(text[(start == end ? 0 : start)..end], start != end, active, layouts, target);
        if (plan == null) return Result.Uncertain;
        int first = end - plan.Length;
        if (Read() != text || !Msg(0xB0,0,0,out var now) || now != sel || !Safe() || !Released()) return Result.Changed;
        if (!Msg(0xB1,first,end,out _) || !Msg(0xB0,0,0,out var check) || check != (first | end << 16) ||
            Read() != text || !Safe() || !Released()) return Result.Changed;
        if (!Replace(h, plan.Text)) return Result.Unverified;
        return Read() == text[..first] + plan.Text + text[end..] ? Result.Success : Result.Unverified;
    }
}
