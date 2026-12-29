using Pezhvak.Core.Services;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using static System.Windows.Automation.Text.TextPatternRangeEndpoint;

namespace Pezhvak.App;

// Run on an MTA worker, never in a keyboard hook or on the WPF dispatcher.
internal static class CorrectionEditor
{
    [DllImport("user32.dll")] internal static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint window, out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeoutW(nint hwnd, uint message, nint wParam, string text,
        uint flags, uint timeout, out nint result);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint hwnd, uint flag);

    // Win64 INPUT: DWORD type followed by the aligned 32-byte union.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(10)] public ushort Unicode;
        [FieldOffset(12)] public uint Flags;
    }

    private static bool TypeText(string text)
    {
        var strokes = new Input[text.Length * 2];
        for (int i = 0; i < strokes.Length; i++)
        {
            uint flags = i % 2 == 0 ? 4u : 6u; // Unicode, then Unicode | KEYUP
            strokes[i] = new Input { Type = 1, Unicode = text[i / 2], Flags = flags };
        }
        return SendInput((uint)strokes.Length, strokes, Marshal.SizeOf<Input>()) == strokes.Length;
    }

    internal static bool Released() => !new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 1, 2 }
        .Any(k => GetAsyncKeyState(k) < 0);

    private static TextPatternRange? Selection(TextPattern pattern)
    {
        var ranges = pattern.GetSelection();
        return ranges.Length == 1 ? ranges[0] : null;
    }

    private static bool SameRange(TextPattern pattern, TextPatternRange expected) =>
        Selection(pattern) is { } actual && actual.CompareEndpoints(Start, expected, Start) == 0 &&
        actual.CompareEndpoints(End, expected, End) == 0;

    private static string Before(TextPattern pattern, TextPatternRange caret, int length)
    {
        var range = caret.Clone();
        range.MoveEndpointByRange(End, caret, Start);
        range.MoveEndpointByUnit(Start, TextUnit.Character, -length);
        // Chromium can walk through the previous field on a large negative move.
        var field = pattern.DocumentRange;
        if (range.CompareEndpoints(Start, field, Start) < 0)
            range.MoveEndpointByRange(Start, field, Start);
        return range.GetText(length + 1);
    }

    internal enum Result { Success, Protected, Uncertain, Unsupported, Changed, Unverified }
    internal static bool Replace(nint handle, string text) => SendMessageTimeoutW(handle, 0xC2, 1, text, 2, 600, out _) != 0;

    internal static Result TryCorrect(nint window, uint active, uint[] layouts, uint? target, CancellationToken token)
    {
        for (int i = 0; i < 60 && !Released(); i++) Thread.Sleep(15);
        if (!Released() || token.IsCancellationRequested || GetForegroundWindow() != window) return Result.Changed;
        var thread = GetWindowThreadProcessId(window, out uint pid);
        if (thread == 0 || pid == Environment.ProcessId) return Result.Changed;
        if (NativeEdit.Try(window, thread, active, layouts, target, token) is Result direct) return direct;
        var element = AutomationElement.FocusedElement;
        // Chromium may expose a temporary Pane while its accessibility tree starts.
        for (int i = 0; i < 12 && element != null && element.Current.FrameworkId == "Chrome" &&
            !element.Current.HasKeyboardFocus && !element.Current.IsPassword; i++)
        {
            if (GetForegroundWindow() != window || token.IsCancellationRequested) return Result.Changed;
            Thread.Sleep(30);
            element = AutomationElement.FocusedElement;
        }
        if (element == null || !element.Current.HasKeyboardFocus || !element.Current.IsEnabled) return Result.Unsupported;
        if (element.Current.IsPassword) return Result.Protected;
        // Browser editables, including contenteditable, can advertise Group or Custom, not Edit.
        // Establish top-level ownership for out-of-process UIA providers instead of trusting the PID alone.
        if (element.Current.ProcessId != pid)
        {
            var node = element;
            for (int i = 0; i < 24 && node != null && node.Current.NativeWindowHandle == 0; i++)
                node = TreeWalker.RawViewWalker.GetParent(node);
            if (node == null || GetAncestor(node.Current.NativeWindowHandle, 2) != window) return Result.Unsupported;
        }
        var value = element.TryGetCurrentPattern(ValuePattern.Pattern, out var v) ? v as ValuePattern : null;
        if (value?.Current.IsReadOnly == true) return Result.Protected;
        if (!element.TryGetCurrentPattern(TextPattern.Pattern, out var p) || p is not TextPattern pattern) return Result.Unsupported;
        var original = Selection(pattern);
        if (original == null) return Result.Unsupported;
        var ro = original.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
        if (ro is true) return Result.Protected;
        if (ro is not false && value == null) return Result.Unsupported;
        bool selected = original.CompareEndpoints(Start, original, End) != 0;
        string text = selected ? original.GetText(LayoutCorrection.Limit + 1) : Before(pattern, original, LayoutCorrection.Limit);
        if (text.Length > LayoutCorrection.Limit || text.Any(char.IsControl) && selected) return Result.Uncertain;
        var plan = LayoutCorrection.Plan(text, selected, active, layouts, target);
        if (plan == null || (!selected && plan.Length == LayoutCorrection.Limit)) return Result.Uncertain;
        bool Focused() => !token.IsCancellationRequested && GetForegroundWindow() == window &&
            !element.Current.IsPassword && element.Current.HasKeyboardFocus &&
            Automation.Compare(element, AutomationElement.FocusedElement) && GetForegroundWindow() == window;
        var range = original.Clone();
        if (!selected) range.MoveEndpointByUnit(Start, TextUnit.Character, -plan.Length);
        string expected = text[^plan.Length..];
        if (range.GetText(plan.Length + 1) != expected || !SameRange(pattern, original) || !Focused()) return Result.Changed;
        if (!selected)
        {
            range.Select();
            for (int i = 0; i < 10 && Focused() && !SameRange(pattern, range); i++)
            {
                if (!SameRange(pattern, original)) return Result.Changed;
                Thread.Sleep(16);
            }
        }
        if (!SameRange(pattern, range) || range.GetText(plan.Length + 1) != expected || !Released() || !Focused())
            return Result.Changed;
        if (!Environment.Is64BitProcess || !SameRange(pattern, range) || !Focused() || !Released()) return Result.Changed;
        if (!TypeText(plan.Text)) return Result.Unverified;
        // A queued input is not confirmation. Do not retry writes after a timeout.
        for (int i = 0; i < 16 && Focused(); i++)
        {
            var caret = Selection(pattern);
            if (caret != null && caret.CompareEndpoints(Start, caret, End) == 0 &&
                Before(pattern, caret, plan.Text.Length) == plan.Text) return Result.Success;
            Thread.Sleep(20);
        }
        return Result.Unverified;
    }
}
