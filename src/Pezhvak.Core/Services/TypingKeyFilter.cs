using System;

namespace Pezhvak.Core.Services;

/// <summary>
/// Stateful low-level-key filter. Tracks Ctrl/Alt/Win separately by physical side
/// (left/right/generic) because the low-level hook reports VK_LCONTROL 0xA2,
/// VK_RCONTROL 0xA3, VK_LMENU 0xA4, VK_RMENU 0xA5, etc. A single boolean per
/// modifier loses the state when one side is released while the other is down.
/// Also honors LLKHF_ALTDOWN, so an Alt-generated key without an observed Alt
/// down event is not treated as typing.
/// </summary>
public sealed class TypingKeyFilter
{
    private const int LLKHF_ALTDOWN = 0x20;

    private const int VK_CONTROL = 0x11;
    private const int VK_LCONTROL = 0xA2;
    private const int VK_RCONTROL = 0xA3;
    private const int VK_MENU = 0x12;
    private const int VK_LMENU = 0xA4;
    private const int VK_RMENU = 0xA5;
    private const int VK_LWIN = 0x5B;
    private const int VK_RWIN = 0x5C;

    // One bit per side or generic modifier; auto-repeat never adds a second hold.
    private int _held;

    public void Reset() => _held = 0;

    /// <summary>
    /// Returns true when the event should be passed on; enqueue is true only for a
    /// non-modifier key-down that is a typing key with no active Ctrl/Alt/Win and
    /// without LLKHF_ALTDOWN. Modifier events update the held mask and never enqueue.
    /// </summary>
    public bool OnKey(int vk, bool isDown, int flags, out bool enqueue, bool? shortcutHeld = null)
    {
        enqueue = false;

        int bit = vk switch
        {
            VK_CONTROL => 1, VK_LCONTROL => 2, VK_RCONTROL => 4,
            VK_MENU => 8, VK_LMENU => 16, VK_RMENU => 32,
            VK_LWIN => 64, VK_RWIN => 128, _ => 0
        };
        if (bit != 0)
        {
            _held = isDown ? _held | bit : _held & ~bit;
            return false;
        }

        if (!isDown)
            return false;

        // For a writing key, the modifiers predate this hook callback. A live
        // state sample repairs missing up/down notifications after lock or UAC.
        if (shortcutHeld == false) _held = 0;
        const int Injected = 0x10;
        if ((flags & (LLKHF_ALTDOWN | Injected)) != 0 || shortcutHeld == true || _held != 0)
            return false;

        enqueue = TypingKeys.IsTypingKeyCore(vk);
        return true;
    }
}
