using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Pezhvak.Core.Models;
using Pezhvak.Core.Native;

namespace Pezhvak.Core.Services;

/// <summary>
/// Global low-level keyboard detector used only to decide that a typing session
/// started. The hook itself is tiny: it filters typing keys and enqueues a signal.
/// A dedicated consumer thread applies the typing rules and calls the audio engine.
/// No key values, text, window titles, or passwords are stored or logged.
/// </summary>
public sealed class TypingDetectionService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private readonly TypingKeyFilter _filter = new();

    private readonly record struct KeySignal(
        long Now,
        uint Hkl,
        long Version,
        IntPtr Window,
        uint ThreadId,
        bool Stable,
        long FocusGeneration);

    private readonly object _gate = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly TypingTrigger _trigger;
    private readonly Func<uint> _currentHkl;
    private readonly Func<KeyboardLayoutSnapshot>? _currentSnapshot;
    private readonly Func<long>? _currentFocusGeneration;
    private readonly Func<uint> _currentCommittedHkl;
    private readonly Func<long> _currentVersion;
    private readonly Func<uint, LanguageProfile?> _resolve;
    private readonly Func<bool> _audioEnabled;
    private readonly Func<LanguageProfile, bool> _play;
    private readonly Action<string>? _log;

    private readonly ConcurrentQueue<KeySignal> _signals = new();
    private readonly NativeMethods.LowLevelKeyboardProc _hookProc;
    private IntPtr _hook;
    private Thread? _consumer;
    private bool _enabled;
    private bool _disposed;
    private long _suppressedVersion = -1;

    public TypingDetectionService(
        Func<uint> currentHkl,
        Func<uint> currentCommittedHkl,
        Func<long> currentVersion,
        Func<uint, LanguageProfile?> resolve,
        Func<bool> audioEnabled,
        Func<LanguageProfile, bool> play,
        Action<string>? log,
        TimeSpan? pause = null,
        TimeSpan? cooldown = null,
        Func<KeyboardLayoutSnapshot>? currentSnapshot = null,
        Func<long>? currentFocusGeneration = null)
    {
        _currentHkl = currentHkl;
        _currentSnapshot = currentSnapshot;
        _currentFocusGeneration = currentFocusGeneration;
        _currentCommittedHkl = currentCommittedHkl;
        _currentVersion = currentVersion;
        _resolve = resolve;
        _audioEnabled = audioEnabled;
        _play = play;
        _log = log;
        _trigger = new TypingTrigger(
            pause ?? TimeSpan.FromSeconds(10),
            cooldown ?? TimeSpan.FromSeconds(10));
        _hookProc = HookProc;
    }

    public bool IsEnabled
    {
        get { lock (_gate) return _enabled; }
    }

    /// <summary>Installs or removes the global keyboard hook and its consumer.</summary>
    public bool SetEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (_disposed)
                return false;

            if (enabled == _enabled)
                return true;

            if (enabled)
            {
                // Never inherit modifier/focus state from a previous hook instance.
                _filter.Reset();
                _hook = NativeMethods.SetWindowsHookEx(
                    WH_KEYBOARD_LL,
                    _hookProc,
                    NativeMethods.GetModuleHandle(null),
                    0);
                if (_hook == IntPtr.Zero)
                {
                    _log?.Invoke("تشخیص تایپ نمی‌تواند Hook سراسری نصب کند.");
                    return false;
                }

                _enabled = true;
                _suppressedVersion = -1;
                while (_signals.TryDequeue(out _))
                {
                }

                StartConsumerLocked();
                return true;
            }

            _enabled = false;
            _filter.Reset();
            if (_hook != IntPtr.Zero)
                NativeMethods.UnhookWindowsHookEx(_hook);

            _hook = IntPtr.Zero;
        }

        // Join outside the lock: the consumer needs the same lock while draining.
        _consumer?.Join(2000);
        lock (_gate)
        {
            _consumer = null;
            while (_signals.TryDequeue(out _))
            {
            }
        }

        return true;
    }

    /// <summary>
    /// Called by the language-change path before playback. Signals belonging to
    /// this transition are not played as typing sounds, preventing the same
    /// language change from producing a language sound plus a typing sound.
    /// </summary>
    public void BeginLanguageTransition(long version)
    {
        lock (_gate)
            _suppressedVersion = version;
    }

    public void EndLanguageTransition(long version)
    {
        lock (_gate)
        {
            if (_suppressedVersion == version)
                _suppressedVersion = -1;
        }
    }

    private void StartConsumerLocked()
    {
        if (_consumer is { IsAlive: true })
            return;

        _consumer = new Thread(ConsumerLoop)
        {
            IsBackground = true,
            Name = "Pezhvak.TypingConsumer"
        };
        _consumer.Start();
    }

    private void ConsumerLoop()
    {
        while (true)
        {
            KeySignal signal;
            lock (_gate)
            {
                if (_disposed || !_enabled)
                    return;

                if (!_signals.TryDequeue(out signal))
                {
                    // Release the lock while waiting; the hook only enqueues.
                    Thread.Sleep(1);
                    continue;
                }
            }

            try
            {
                ProcessSignal(signal);
            }
            catch
            {
                // A typing callback must never take down the consumer.
            }
        }
    }

    private void ProcessSignal(KeySignal signal)
    {
        if (!signal.Stable)
            return;

        uint foreground;
        long version;
        long focusGeneration;
        try
        {
            focusGeneration = _currentFocusGeneration?.Invoke() ?? 0;
            if (focusGeneration != signal.FocusGeneration)
                return;

            if (_currentSnapshot is not null)
            {
                var current = _currentSnapshot();
                // A key captured in one window must not play in another window after
                // Alt+Tab, a tab close, minimize, or a taskbar activation.
                if (!current.IsStable ||
                    current.Window != signal.Window ||
                    current.ThreadId != signal.ThreadId ||
                    current.Hkl != signal.Hkl)
                    return;

                foreground = current.Hkl;
            }
            else
            {
                foreground = _currentHkl();
            }

            // Keep the committed-layout dependency in the constructor for compatibility,
            // but typing deliberately uses the current foreground HKL. This lets typing
            // detection work independently while a language transition is confirming.
            _ = _currentCommittedHkl();
            version = _currentVersion();
        }
        catch
        {
            return;
        }

        // Drop signals from an older layout, focus generation, or a transition that
        // has already committed.
        if (signal.Hkl != foreground || signal.Version != version)
            return;

        lock (_gate)
        {
            if (_disposed || !_enabled)
                return;

            if (_suppressedVersion == signal.Version)
                return;
        }

        if (!_audioEnabled())
        {
            _trigger.NoteActivity(signal.Now);
            return;
        }

        LanguageProfile? target;
        try
        {
            target = _resolve(foreground);
        }
        catch
        {
            target = null;
        }

        if (target is null)
            return;

        var decision = _trigger.OnKey(signal.Now, target.Id);
        switch (decision.Kind)
        {
            case TypingDecisionKind.Play when decision.Target is string id:
                // Final guard immediately before the (synchronous) playback start.
                // A focus change after this point cannot be preempted without an
                // AudioEngine cancel/generation API, but a stale signal cannot play.
                try
                {
                    if (_currentFocusGeneration?.Invoke() != signal.FocusGeneration)
                        return;

                    if (_currentSnapshot is not null)
                    {
                        var final = _currentSnapshot();
                        if (!final.IsStable ||
                            final.Window != signal.Window ||
                            final.ThreadId != signal.ThreadId ||
                            final.Hkl != signal.Hkl)
                            return;
                    }
                }
                catch
                {
                    return;
                }

                if (string.Equals(id, target.Id, StringComparison.Ordinal) && _play(target))
                {
                    _trigger.NotifyPlayed(target.Id, signal.Now);
                    _log?.Invoke($"تشخیص تایپ: صدای {target.DisplayName} پخش شد.");
                }
                else
                {
                    _log?.Invoke($"تشخیص تایپ: پخش صدای {target.DisplayName} ممکن نشد.");
                }
                break;

            case TypingDecisionKind.SkipCooldown:
                _log?.Invoke($"تشخیص تایپ: پخش {target.DisplayName} به‌دلیل بازهٔ ۱۰ ثانیهٔ آخرین پخش تایپ انجام نشد.");
                break;

            case TypingDecisionKind.SkipUnmapped:
                // Unmapped layouts are intentionally silent; no log per key.
                break;
        }
    }
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && lParam != IntPtr.Zero &&
                (wParam == (IntPtr)WM_KEYDOWN ||
                 wParam == (IntPtr)WM_KEYUP ||
                 wParam == (IntPtr)WM_SYSKEYDOWN ||
                 wParam == (IntPtr)WM_SYSKEYUP))
            {
                var key = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                bool isDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;

                if (!_filter.OnKey(key.vkCode, isDown, key.flags, out bool enqueue))
                    return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

                if (!enqueue)
                    return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

                // Capture window identity, layout, focus generation and the
                // committed generation together. No key value, text, window title,
                // or other private data is retained.
                KeyboardLayoutSnapshot? snapshot = _currentSnapshot?.Invoke();
                uint hkl = snapshot?.Hkl ?? _currentHkl();
                long version = _currentVersion();
                long focusGeneration = _currentFocusGeneration?.Invoke() ?? 0;
                // Stopwatch.Elapsed.Ticks uses TimeSpan ticks (100 ns), matching
                // TypingTrigger's TimeSpan.Ticks-based timeline.
                long now = _clock.Elapsed.Ticks;
                if (hkl != 0 && (snapshot is null || snapshot.Value.IsStable))
                {
                    _signals.Enqueue(new KeySignal(
                        now,
                        hkl,
                        version,
                        snapshot?.Window ?? IntPtr.Zero,
                        snapshot?.ThreadId ?? 0,
                        snapshot?.IsStable ?? true,
                        focusGeneration));
                }
            }
        }
        catch
        {
            // The hook callback must never block or break input.
        }

        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public static bool IsTypingKey(int vk) => TypingKeys.IsTypingKey(vk);

    public static bool IsTypingKey(int vk, bool ctrlOrAltOrWinDown)
        => TypingKeys.IsTypingKey(vk, ctrlOrAltOrWinDown);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _enabled = false;
            _disposed = true;
            if (_hook != IntPtr.Zero)
                NativeMethods.UnhookWindowsHookEx(_hook);

            _hook = IntPtr.Zero;
        }

        _consumer?.Join(2000);
        lock (_gate)
        {
            _consumer = null;
            while (_signals.TryDequeue(out _))
            {
            }
        }
    }
}