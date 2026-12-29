namespace Pezhvak.Core.Services;

// A bit per configured chord, not a history of pressed keys. Modifier bits match Win32 MOD_*.
public sealed class ShortcutMatcher
{
    private readonly Dictionary<(int Key, int Mods), Guid> _bindings = new();
    private readonly HashSet<int> _held = new();
    public bool HasBindings => _bindings.Count != 0;
    public void Add(int key, int modifiers, Guid id)
    {
        if ((modifiers & 11) != 0 && key > 0) _bindings.TryAdd((key, modifiers), id);
    }
    public Guid? Match(int key, int modifiers, bool down, bool injected)
    {
        if (injected) return null;
        if (!down) { _held.Remove(key); return null; }
        if (!_bindings.TryGetValue((key, modifiers), out var id) || !_held.Add(key)) return null;
        return id;
    }
}
