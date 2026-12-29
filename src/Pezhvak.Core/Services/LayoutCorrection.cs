using System.Runtime.InteropServices;

namespace Pezhvak.Core.Services;

public sealed record Correction(int Length, string Text, uint Target);

/// <summary>Translate physical key positions, not phonetics. No global key history.</summary>
public static class LayoutCorrection
{
    public const int Limit = 512;

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyExW(uint code, uint type, nint layout);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ToUnicodeEx(uint key, uint scan, byte[] state, [Out] char[] buffer,
        int length, uint flags, nint layout);

    private static Dictionary<char, char> KeyMap(uint from, uint to)
    {
        var result = new Dictionary<char, char>();
        byte[] state = new byte[256];
        char[] buffer = new char[8];
        char? Read(uint hkl, uint scan)
        {
            nint handle = unchecked((int)hkl);
            uint vk = MapVirtualKeyExW(scan, 3, handle);
            // Bit 2: do not disturb a pending dead key in the user's keyboard state.
            return vk != 0 && ToUnicodeEx(vk, scan, state, buffer, buffer.Length, 4, handle) == 1
                && !char.IsControl(buffer[0]) ? buffer[0] : null;
        }
        foreach (byte shift in new byte[] { 0, 128 })
        {
            state[0x10] = shift;
            for (uint scan = 2; scan <= 0x56; scan++)
            {
                if (scan is > 0x35 and not 0x56) continue;
                if (Read(from, scan) is char a && Read(to, scan) is char b)
                    result.TryAdd(a, b);
            }
        }
        return result;
    }

    // Strong anchors stop a same-alphabet prefix from being swallowed. This is a
    // small, transparent heuristic, not a dictionary requirement for selected text.
    private static readonly HashSet<string> Words = new((
        "سلام درود و خوبی خوب چطوری امروز فردا صبح شب روز بخیر وقت به شما عزیز دوستان دوست من تو ما این آن یک تست متن است هست هستم برای با از در را که یا شد بود میشه لطفا ممنون مرسی خیلی عالی برنامه پژواک فارسی انگلیسی زبان تایپ درست اشتباه دنیا جهان حالت چطوره چه خبر خداحافظ خسته نباشید خوش آمدید بله نه چرا کار دارم پیام جدید می‌کنم میخوام بنویسم نام مثال کاربر سیستم ویندوز شبکه سرعت اینترنت کمک تشکر متشکرم باشه تمام " +
        "i a hi hello world how are you thank thanks good morning night evening welcome to the this that is it and or of on in at with my your we all for from test text please new ctrl alt shift tab esc html css js www http https ssh api url sql cpu gpu tcp udp dns cmd src txt pdf jpg png exe file example name dear friend code windows vpn english persian language keyboard correct message here ok yes no can do not have an email send today tomorrow what time there fine help me love you bye").Split(' '), StringComparer.OrdinalIgnoreCase);

    private static bool Known(string token) => Words.Contains(token.Trim('.', '!', '?', '؟', '،', ':', ';', '"', '(', ')'));

    private static int Suffix(string text, Dictionary<char, char> keys, Func<string,string> convert, bool heuristic)
    {
        int start = text.Length, end = text.Length;
        bool strong = false;
        while (end > 0)
        {
            while (end > 0 && text[end-1] == ' ') end--;
            if (end == 0 || (start < text.Length && ".!?؟؛:".Contains(text[end-1]))) break;
            int i = end;
            while (i > 0 && !char.IsWhiteSpace(text[i-1])) i--;
            if (i == end) break;
            string word = text[i..end];
            if (word.All(char.IsDigit)) { end = i; continue; }
            if (word.IndexOfAny(['@', '/', '\\', '_', '=', '#', ':']) >= 0 || word.TrimEnd('.').Contains('.')) break;
            if (word.Any(c => char.IsLetter(c) && !keys.ContainsKey(c))) break;
            string mapped = convert(word);
            if (mapped == word || !mapped.Any(char.IsLetter)) break;
            if (heuristic)
            {
                if (Known(word)) break;
                bool latin = word.Any(char.IsAsciiLetter);
                bool unlikely = latin && word.Count(char.IsLetter) >= 3 &&
                    (!word.Any(c => "aeiouyAEIOUY".Contains(c)) || word.Any(c => ",;[]'".Contains(c)));
                if (latin && word.All(char.IsAsciiLetterUpper) && !Known(mapped)) break;
                bool anchor = Known(mapped) || unlikely;
                if (!anchor && (start < text.Length || (latin && word.All(char.IsLetter)))) break;
                strong |= anchor;
            }
            start = i;
            end = i;
        }
        return heuristic && !strong ? text.Length : start;
    }

    public static Correction? Plan(string text, bool selected, uint active, uint[] layouts, uint? target = null)
    {
        if (text.Length is 0 or > Limit || layouts.Length < 2 ||
            (target is null && layouts.Length != 2) || (target.HasValue && !layouts.Contains(target.Value))) return null;
        if (text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t'))) return null;
        // Explorer can select the stem or the whole file. Keep the final extension literal.
        int dot = text.LastIndexOf('.');
        string extension = "";
        if (dot > 0 && text.Length - dot is >= 2 and <= 11 && text[(dot + 1)..].All(char.IsAsciiLetterOrDigit)
            && !text.Contains('@') && !text.Contains('/') && !text.Contains('\\'))
        {
            extension = text[dot..];
            text = text[..dot];
        }
        if (!selected && text.LastIndexOf('_') is int split && split >= 0 &&
            text.IndexOfAny(['@', '/', '\\']) < 0) text = text[(split + 1)..];
        char last = text.LastOrDefault(char.IsLetter);
        if (last == 0) return null;
        foreach (uint from in layouts.OrderByDescending(h => h == active))
        {
            uint to = target ?? layouts.First(h => h != from);
            if (to == from) continue;
            var keys = KeyMap(from, to);
            if (!keys.ContainsKey(last)) continue;
            bool englishToFa = (from & 1023) == 9 && (to & 65535) == 0x429;
            bool faToEnglish = (to & 1023) == 9 && (from & 65535) == 0x429;
            string Convert(string s) => new(s.Select(c => char.IsDigit(c) || char.IsWhiteSpace(c) ? c :
                keys.GetValueOrDefault(englishToFa ? char.ToLowerInvariant(c) : c, c)).ToArray());
            int i = selected ? 0 : Suffix(text, keys, Convert, englishToFa || faToEnglish);
            if (i == text.Length) return null;
            var before = text[i..];
            string after = Convert(before);
            if (after == before || !after.Any(char.IsLetter)) return null;
            return new(before.Length + extension.Length, after + extension, to);
        }
        return null;
    }
}