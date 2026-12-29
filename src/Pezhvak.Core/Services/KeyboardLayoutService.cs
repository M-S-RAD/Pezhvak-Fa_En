using System.Threading;
using Pezhvak.Core.Native;

namespace Pezhvak.Core.Services;

public sealed class LayoutChangedEventArgs : EventArgs
{
    public LayoutChangedEventArgs(uint hkl, string displayName, long version = 0, DateTime? detectedAt = null)
    {
        Hkl = hkl;
        DisplayName = displayName;
        Version = version;
        DetectedAt = detectedAt ?? DateTime.Now;
    }

    public uint Hkl { get; }

    public string DisplayName { get; }

    /// <summary>Increments once for every genuine committed layout transition.</summary>
    public long Version { get; }

    public DateTime DetectedAt { get; }
}

/// <summary>
/// A single foreground-window/layout sample. Window and thread identity are kept
/// alongside HKL so a focus change cannot be mistaken for a layout transition.
/// </summary>
public readonly record struct KeyboardLayoutSnapshot(
    IntPtr Window,
    uint ThreadId,
    uint Hkl,
    bool IsStable)
{
    public bool HasWindow => Window != IntPtr.Zero && ThreadId != 0;
}

/// <summary>
/// Detects the keyboard layout of the foreground window by polling Win32 layout APIs.
/// Focus changes are re-baselined silently. A real layout transition must be observed
/// twice on the same window/thread before it is committed; this closes the race where
/// a tab close, minimize, desktop click or taskbar activation changes focus during a
/// poll. The audio playback path is not changed by this confirmation poll.
/// </summary>
public sealed class KeyboardLayoutService : IDisposable
{
    private readonly System.Threading.Timer? _timer;
    private readonly Func<uint> _hklProvider;
    private readonly Func<KeyboardLayoutSnapshot>? _snapshotProvider;
    private readonly object _gate = new();
    private readonly object _pollGate = new();
    private readonly bool _useFakeHkl;
    private IntPtr _lastForegroundWindow;
    private uint _lastThreadId;
    private uint _lastHkl;
    private long _version;
    private long _focusGeneration;
    private bool _hasBaseline;
    private bool _needsBaseline;
    private KeyboardLayoutSnapshot? _pending;
    private bool _disposed;
    private readonly Func<long> _nowMs = () => Environment.TickCount64;
    private long _settleUntilMs;
    private const int ActivationGraceMs = 350;

    public KeyboardLayoutService(int intervalMs = 30)
        : this(ReadForegroundHkl, enableTimer: true, intervalMs, useFakeHkl: false, ReadForegroundSnapshot)
    {
    }

    /// <summary>
    /// Test seam: supplies the foreground layout and optionally disables the timer.
    /// The fake-HKL seam intentionally keeps the original immediate-transition behavior
    /// so timing-rule tests remain deterministic.
    /// </summary>
    public KeyboardLayoutService(Func<uint> currentHkl, bool enableTimer, int intervalMs = 150)
        : this(currentHkl, enableTimer, intervalMs, useFakeHkl: true, snapshotProvider: null)
    {
    }

    /// <summary>
    /// Test seam for focus/window races. The snapshot provider is also used by Start,
    /// so no native Win32 call is needed in tests.
    /// </summary>
    internal KeyboardLayoutService(
        Func<KeyboardLayoutSnapshot> snapshotProvider,
        bool enableTimer,
        int intervalMs = 150,
        Func<long>? nowMs = null)
        : this(() => snapshotProvider().Hkl, enableTimer, intervalMs, useFakeHkl: false, snapshotProvider)
    {
        if (nowMs is not null) _nowMs = nowMs;
    }

    private KeyboardLayoutService(
        Func<uint> currentHkl,
        bool enableTimer,
        int intervalMs,
        bool useFakeHkl,
        Func<KeyboardLayoutSnapshot>? snapshotProvider)
    {
        _hklProvider = currentHkl ?? throw new ArgumentNullException(nameof(currentHkl));
        _snapshotProvider = snapshotProvider;
        _useFakeHkl = useFakeHkl;
        IntervalMs = Math.Clamp(intervalMs, 20, 500);
        _timer = enableTimer
            ? new System.Threading.Timer(_ => Poll(), null, IntervalMs, IntervalMs)
            : null;
    }

    public int IntervalMs { get; }

    public event EventHandler<LayoutChangedEventArgs>? Changed;

    /// <summary>Last committed layout; focus-only changes do not raise Changed.</summary>
    public uint CommittedHkl
    {
        get { lock (_gate) return _lastHkl; }
    }

    /// <summary>Monotonic version of the last committed transition (0 before the first).</summary>
    public long Version
    {
        get { lock (_gate) return _version; }
    }

    /// <summary>
    /// Increments on every focus/window/thread/no-foreground change, even when the
    /// layout does not change. Typing signals capture this so stale signals cannot
    /// play after a focus change.
    /// </summary>
    public long FocusGeneration
    {
        get { lock (_gate) return _focusGeneration; }
    }

    /// <summary>Reads the current foreground layout. Returns 0 when unavailable/unstable.</summary>
    public uint CurrentHkl()
    {
        if (_useFakeHkl)
            return _hklProvider();

        var snapshot = CurrentSnapshot();
        return snapshot.IsStable ? snapshot.Hkl : 0;
    }

    /// <summary>Returns the same validated snapshot used by the polling state machine.</summary>
    public KeyboardLayoutSnapshot CurrentSnapshot()
    {
        if (_useFakeHkl)
            return new KeyboardLayoutSnapshot(IntPtr.Zero, 0, _hklProvider(), IsStable: true);

        try
        {
            return _snapshotProvider?.Invoke() ?? ReadForegroundSnapshot();
        }
        catch
        {
            return new KeyboardLayoutSnapshot(IntPtr.Zero, 0, 0, IsStable: false);
        }
    }

    private static KeyboardLayoutSnapshot ReadForegroundSnapshot()
    {
        var sample = NativeMethods.ReadForegroundLayout();
        return new KeyboardLayoutSnapshot(sample.Window, sample.ThreadId, sample.Hkl, sample.Stable);
    }

    private static uint ReadForegroundHkl()
    {
        var snapshot = ReadForegroundSnapshot();
        return snapshot.IsStable ? snapshot.Hkl : 0;
    }

    public string DisplayName(uint hkl) => LayoutCatalog.GetDisplayName(hkl);

    /// <summary>Records the initial state without raising Changed (no startup sound).</summary>
    public void Start()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _version = 0;
            _settleUntilMs = 0;
            _pending = null;
            _needsBaseline = false;

            if (_useFakeHkl)
            {
                _lastForegroundWindow = IntPtr.Zero;
                _lastThreadId = 0;
                _lastHkl = _hklProvider();
                _hasBaseline = true;
                return;
            }

            try
            {
                var snapshot = _snapshotProvider?.Invoke() ?? ReadForegroundSnapshot();
                if (!snapshot.HasWindow || !snapshot.IsStable || snapshot.Hkl == 0)
                {
                    _lastForegroundWindow = snapshot.Window;
                    _lastThreadId = snapshot.ThreadId;
                    _lastHkl = 0;
                    _hasBaseline = false;
                    _needsBaseline = true;
                    return;
                }

                SetBaselineLocked(snapshot);
            }
            catch
            {
                _lastForegroundWindow = IntPtr.Zero;
                _lastThreadId = 0;
                _lastHkl = 0;
                _hasBaseline = false;
                _needsBaseline = true;
            }
        }
    }

    public void Poll()
    {
        // Timer callbacks can run concurrently on the thread pool. Serialize the whole
        // detect/commit/raise sequence so events cannot be delivered out of order.
        lock (_pollGate)
        {
            bool raised = false;
            uint hkl = 0;
            long version = 0;
            DateTime detectedAt = DateTime.Now;

            lock (_gate)
            {
                if (_disposed)
                    return;

                try
                {
                    if (_useFakeHkl)
                    {
                        hkl = _hklProvider();
                        if (hkl == 0)
                            return;

                        if (!_hasBaseline || _lastHkl == 0)
                        {
                            _lastHkl = hkl;
                            _hasBaseline = true;
                            return;
                        }

                        if (hkl != _lastHkl)
                        {
                            _lastHkl = hkl;
                            _version++;
                            version = _version;
                            detectedAt = DateTime.Now;
                            raised = true;
                        }
                    }
                    else
                    {
                        var snapshot = _snapshotProvider?.Invoke() ?? ReadForegroundSnapshot();

                        // No foreground window, or a focus change during the Win32 read:
                        // invalidate the next sample as a baseline. Never commit from an
                        // unstable sample, because its HKL may belong to another window.
                        if (!snapshot.IsStable || !snapshot.HasWindow)
                        {
                            _focusGeneration++;
                            _pending = null;
                            _needsBaseline = true;
                            return;
                        }

                        // A zero HKL is a transient/unavailable layout read. Keep the last
                        // committed state, but do not let a partial transition become pending.
                        if (snapshot.Hkl == 0)
                        {
                            if (snapshot.Window != _lastForegroundWindow || snapshot.ThreadId != _lastThreadId)
                            {
                                _needsBaseline = true;
                                _focusGeneration++;
                            }
                            _pending = null;
                            return;
                        }

                        // A new foreground window/thread, or returning from no foreground,
                        // is always a silent re-baseline. In particular, do not compare the
                        // new window's layout with the previous window's layout.
                        if (_needsBaseline || !_hasBaseline ||
                            snapshot.Window != _lastForegroundWindow ||
                            snapshot.ThreadId != _lastThreadId)
                        {
                            _focusGeneration++;
                            _settleUntilMs = _nowMs() + ActivationGraceMs;
                            SetBaselineLocked(snapshot);
                            return;
                        }

                        // Windows may restore an app's HKL well after its HWND is stable.
                        // Never extend this grace interval on each poll or mute typing.
                        if (_nowMs() < _settleUntilMs)
                        {
                            SetBaselineLocked(snapshot);
                            return;
                        }

                        if (snapshot.Hkl == _lastHkl)
                        {
                            _pending = null;
                            return;
                        }

                        // Require the same new HKL on two consecutive samples. This rejects
                        // transient layout/focus races without adding a time-based debounce.
                        if (_pending is { } pending &&
                            pending.Window == snapshot.Window &&
                            pending.ThreadId == snapshot.ThreadId &&
                            pending.Hkl == snapshot.Hkl)
                        {
                            _lastHkl = snapshot.Hkl;
                            _version++;
                            version = _version;
                            detectedAt = DateTime.Now;
                            _pending = null;
                            raised = true;
                        }
                        else
                        {
                            _pending = snapshot;
                        }

                        hkl = snapshot.Hkl;
                    }
                }
                catch
                {
                    _pending = null;
                    return;
                }
            }

            if (raised)
                Changed?.Invoke(this, new LayoutChangedEventArgs(hkl, DisplayName(hkl), version, detectedAt));
        }
    }

    private void SetBaselineLocked(KeyboardLayoutSnapshot snapshot)
    {
        _lastForegroundWindow = snapshot.Window;
        _lastThreadId = snapshot.ThreadId;
        _lastHkl = snapshot.Hkl;
        _hasBaseline = true;
        _needsBaseline = false;
        _pending = null;
    }

    /// <summary>Helper signal for WM_INPUTLANGCHANGE aimed at the app's own thread.</summary>
    public void NotifyExternalChange() => Poll();

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;

            _disposed = true;
            _pending = null;
        }

        _timer?.Dispose();
    }
}
