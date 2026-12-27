namespace Pezhvak.Core.Services;

/// <summary>
/// Pure typing-key predicate. Kept separate from the hook so it can be tested on
/// any OS without Win32 input.
/// </summary>
public static class TypingKeys
{
    public static bool IsTypingKey(int vk) => IsTypingKey(vk, false);

    public static bool IsTypingKey(int vk, bool ctrlOrAltOrWinDown)
        => !ctrlOrAltOrWinDown && IsTypingKeyCore(vk);

    public static bool IsTypingKeyCore(int vk)
    {
        // Only typing/writing keys: letters, digits, common punctuation, and
        // keypad digits. Space, Enter, Backspace/Delete, modifiers, arrows,
        // function/navigation keys, keypad operators and other editing keys are
        // excluded.
        return (vk >= 0x30 && vk <= 0x39)
            || (vk >= 0x41 && vk <= 0x5A)
            || (vk >= 0x60 && vk <= 0x69)
            || vk == 0xBA || vk == 0xBB || vk == 0xBC || vk == 0xBD
            || vk == 0xBE || vk == 0xDB || vk == 0xDC || vk == 0xC0 || vk == 0xC2;
    }
}
