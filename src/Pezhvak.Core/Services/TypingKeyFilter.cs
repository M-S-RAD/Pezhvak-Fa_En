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

    private int _ctrlCount;
    private int _altCount;
    private int _winCount;

    public void Reset()
    {
        _ctrlCount = 0;
        _altCount = 0;
        _winCount = 0;
    }

    /// <summary>
    /// Returns true when the event should be passed on; enqueue is true only for a
    /// non-modifier key-down that is a typing key with no active Ctrl/Alt/Win and
    /// without LLKHF_ALTDOWN. Modifier events update counts and never enqueue.
    /// </summary>
    public bool OnKey(int vk, bool isDown, int flags, out bool enqueue)
    {
        enqueue = false;

        if (vk is VK_CONTROL or VK_LCONTROL or VK_RCONTROL)
        {
            Adjust(ref _ctrlCount, isDown);
            return false;
        }

        if (vk is VK_MENU or VK_LMENU or VK_RMENU)
        {
            Adjust(ref _altCount, isDown);
            return false;
        }

        if (vk is VK_LWIN or VK_RWIN)
        {
            Adjust(ref _winCount, isDown);
            return false;
        }

        if (!isDown)
            return false;

        if ((flags & LLKHF_ALTDOWN) != 0 || _ctrlCount > 0 || _altCount > 0 || _winCount > 0)
            return false;

        enqueue = TypingKeys.IsTypingKeyCore(vk);
        return true;
    }

    private static void Adjust(ref int count, bool isDown)
        => count = isDown ? count + 1 : Math.Max(0, count - 1);
}
