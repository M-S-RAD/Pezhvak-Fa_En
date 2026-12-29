using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;
using Pezhvak.App.Views;
using static Pezhvak.App.CorrectionEditor;

namespace Pezhvak.App;

internal sealed class CorrectionController : IDisposable
{
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(nint hwnd, int id, uint mod, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(nint hwnd, int id);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern nint GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint hwnd, System.Text.StringBuilder name, int size);
    private delegate void FocusCallback(nint hook, uint evt, nint hwnd, int obj, int child, uint thread, uint time);
    [DllImport("user32.dll")] private static extern nint SetWinEventHook(uint first, uint last, nint module, FocusCallback callback, uint pid, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(nint hook);

    private readonly HwndSource _source = new(new HwndSourceParameters("Pezhvak.Correction") { ParentWindow = -3 });
    private readonly Action<string> _notice;
    private readonly Action _success;
    private readonly FocusCallback _focus;
    private readonly nint _hook;
    private readonly CancellationTokenSource _stop = new();
    private int _id;
    private bool _busy;
    private (nint Window, uint Pid) _last;
    public string? Registered { get; private set; }

    public CorrectionController(Action<string> notice, Action success)
    {
        _notice = notice;
        _success = success;
        _source.AddHook(Message);
        // Keep only the foreground HWND/PID, not titles, keys or text, for the tray command.
        _focus = (_, _, window, _, _, _, _) => Remember(window);
        _hook = SetWinEventHook(3, 3, 0, _focus, 0, 0, 0);
        Remember(GetForegroundWindow());
    }

    private static bool Shell(nint window)
    {
        var name = new System.Text.StringBuilder(80);
        GetClassName(window, name, name.Capacity);
        return window == GetShellWindow() || name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow" or "TopLevelWindowForOverflowXamlIsland" or "#32768";
    }

    private void Remember(nint window)
    {
        if (window == 0 || Shell(window)) return;
        GetWindowThreadProcessId(window, out uint pid);
        if (pid != Environment.ProcessId) _last = (window, pid);
    }

    public bool Bind(string shortcut)
    {
        if (Registered == shortcut) return true;
        if (!Parse(shortcut, out var key, out var mod)) return false;
        int id = _id == 71 ? 72 : 71;
        if (!RegisterHotKey(_source.Handle, id, mod | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(key))) return false;
        if (_id != 0) UnregisterHotKey(_source.Handle, _id);
        _id = id;
        Registered = shortcut;
        return true;
    }

    internal static bool Parse(string shortcut, out Key key, out uint mod)
    {
        key = Key.None;
        mod = 0;
        string[] parts = shortcut.Split('+');
        if (parts.Length < 2 || !Enum.TryParse<Key>(parts[^1], out key) || !Allowed(key)) return false;
        foreach (string part in parts[..^1])
            mod |= part switch { "Ctrl" => 2u, "Alt" => 1u, "Shift" => 4u, "Win" => 8u, _ => 0u };
        return (mod & 11) != 0;
    }

    internal static string? Capture(Key key, ModifierKeys mods)
    {
        if (!Allowed(key) || (mods & ~ModifierKeys.Shift) == 0) return null;
        return (mods.HasFlag(ModifierKeys.Control) ? "Ctrl+" : "")
            + (mods.HasFlag(ModifierKeys.Alt) ? "Alt+" : "")
            + (mods.HasFlag(ModifierKeys.Shift) ? "Shift+" : "")
            + (mods.HasFlag(ModifierKeys.Windows) ? "Win+" : "") + key;
    }

    public static bool Allowed(Key key) => key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9
        or >= Key.F1 and <= Key.F24 or Key.Space or Key.Insert or Key.Pause;

    private nint Message(nint window, int msg, nint wp, nint lp, ref bool handled)
    {
        if (msg == 0x0312 && wp == _id)
        {
            handled = true;
            nint current = GetForegroundWindow();
            GetWindowThreadProcessId(current, out uint pid);
            Run(current, pid, false);
        }
        return 0;
    }

    public void FromTray() => Run(_last.Window, _last.Pid, true);

    private async void Run(nint window, uint pid, bool tray)
    {
        if (_busy || _stop.IsCancellationRequested) return;
        _busy = true;
        try
        {
            await Task.Delay(tray ? 100 : 20);
            if (window == 0 || pid == Environment.ProcessId || IsIconic(window) || Shell(window))
            {
                _notice("ابتدا نشانگر را در ویرایشگر متن قرار دهید.");
                return;
            }
            uint thread = GetWindowThreadProcessId(window, out var now);
            if (now != pid || thread == 0) return;
            if (tray && GetForegroundWindow() != window)
            {
                var front = GetForegroundWindow();
                GetWindowThreadProcessId(front, out var owner);
                if (front != 0 && owner != Environment.ProcessId && !Shell(front)) return;
                SetForegroundWindow(window);
                await Task.Delay(100);
            }
            if (GetForegroundWindow() != window || _stop.IsCancellationRequested) return;
            uint active = (uint)(long)GetKeyboardLayout(thread);
            var layouts = LayoutCatalog.DiscoverAll();
            if (layouts.Count < 2) { _notice("دست‌کم دو چیدمان صفحه‌کلید لازم است."); return; }
            uint? target = null;
            if (layouts.Count > 2)
            {
                var picker = new LayoutPicker(layouts);
                if (picker.ShowDialog() != true) return;
                target = picker.Target;
                SetForegroundWindow(window);
                await Task.Delay(100);
            }
            if (GetForegroundWindow() != window || _stop.IsCancellationRequested ||
                GetWindowThreadProcessId(window, out var finalPid) != thread || finalPid != pid) return;
            var ids = layouts.Select(l => l.Hkl).ToArray();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            limit.CancelAfter(3500);
            var token = limit.Token;
            var result = await Task.Run(() => TryCorrect(window, active, ids, target, token)).WaitAsync(token);
            switch (result)
            {
                case Result.Success: _success(); break;
                case Result.Changed: _notice("انتخاب یا فوکوس تغییر کرد. بخش اشتباه را انتخاب و دوباره امتحان کنید."); break;
                case Result.Protected: _notice("این کادر محافظت‌شده یا فقط‌خواندنی است."); break;
                case Result.Uncertain: _notice("بخش اشتباه مشخص نیست. فقط همان بخش را در یک خط انتخاب کنید."); break;
                case Result.Unverified: _notice("نتیجه قابل بررسی نیست. پیش از تکرار، متن را ببینید."); break;
                case Result.Unsupported: _notice("برای این کادر از تبدیل دستی در سایر قابلیت‌ها استفاده کنید."); break;
            }
        }
        catch (Exception)
        {
            // Provider errors can contain text. Never persist exception messages here.
            if (!_stop.IsCancellationRequested) _notice("ویرایشگر پاسخ نداد. تبدیل دستی در «سایر قابلیت‌ها» در دسترس است.");
        }
        finally { _busy = false; }
    }

    public void Dispose()
    {
        _stop.Cancel();
        if (_hook != 0) UnhookWinEvent(_hook);
        if (_id != 0) UnregisterHotKey(_source.Handle, _id);
        _source.Dispose();
    }
}