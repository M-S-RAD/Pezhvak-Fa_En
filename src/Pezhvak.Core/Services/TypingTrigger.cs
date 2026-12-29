using Pezhvak.Core.Models;

namespace Pezhvak.Core.Services;

public enum TypingDecisionKind
{
    Play,
    SkipTypingSession,
    SkipCooldown,
    SkipUnmapped
}

public readonly record struct TypingDecision(TypingDecisionKind Kind, string? Target);

/// <summary>
/// Pure timing rules for typing-triggered playback. The caller supplies a monotonic
/// timestamp; this class never reads the clock itself so the rules stay testable.
/// </summary>
public sealed class TypingTrigger
{
    private readonly long _pauseTicks;
    private readonly long _cooldownTicks;

    private long _lastTypingKeyTicks = -1;
    private readonly Dictionary<string, long> _lastPlayTicks = new();

    public TypingTrigger(TimeSpan pause, TimeSpan cooldown)
    {
        _pauseTicks = (long)pause.Ticks;
        _cooldownTicks = (long)cooldown.Ticks;
    }

    public TypingDecision OnKey(long now, string? target)
        => Decide(now, target, deferPlay: false);

    // The worker must not consume the session until the foreground is rechecked
    // and audio has started. Ordinary key activity still extends the session.
    internal TypingDecision Decide(long now, string? target, bool deferPlay)
    {
        // A key that arrives within the typing pause belongs to the same typing
        // session. It must not start another sound, even if a language cooldown
        // has expired meanwhile.
        if (_lastTypingKeyTicks >= 0 && now - _lastTypingKeyTicks < _pauseTicks)
        {
            // Extend the session; otherwise continuous typing would eventually
            // look like a long pause and trigger a new sound.
            _lastTypingKeyTicks = now;
            return new(TypingDecisionKind.SkipTypingSession, target);
        }

        if (!deferPlay || target is null) NoteActivity(now);

        if (target is null)
            return new(TypingDecisionKind.SkipUnmapped, null);

        if (!_lastPlayTicks.TryGetValue(target!, out long lastPlay))
            lastPlay = -1;
        if (lastPlay >= 0 && now - lastPlay < _cooldownTicks)
        {
            NoteActivity(now);
            return new(TypingDecisionKind.SkipCooldown, target);
        }

        return new(TypingDecisionKind.Play, target);
    }

    /// <summary>Marks typing activity without starting a sound (used while a layout change is being handled).</summary>
    public void NoteActivity(long now)
    {
        if (now > _lastTypingKeyTicks)
            _lastTypingKeyTicks = now;
    }

    /// <summary>Records that a language sound actually started, independently per language.</summary>
    public void NotifyPlayed(string id, long now)
    {
        if (!string.IsNullOrEmpty(id))
            _lastPlayTicks[id] = now;
    }
}