using System.Text;
using Pezhvak.Core.Native;

namespace Pezhvak.Core.Services;

public static class LayoutCatalog
{
    /// <summary>
    /// Lists keyboard layouts installed for the current user/session. Only handles and
    /// Windows-provided locale names are used; no input text is read.
    /// </summary>
    public static IReadOnlyList<KeyboardLayoutInfo> DiscoverAll()
    {
        // The application is Windows-only, but keeping discovery inert on other
        // hosts lets the pure settings/layout/mixer self-tests run in CI.
        if (!OperatingSystem.IsWindows())
            return Array.Empty<KeyboardLayoutInfo>();

        int count = NativeMethods.GetKeyboardLayoutList(0, Array.Empty<IntPtr>());
        if (count <= 0)
            return Array.Empty<KeyboardLayoutInfo>();

        var handles = new IntPtr[count];
        if (NativeMethods.GetKeyboardLayoutList(count, handles) <= 0)
            return Array.Empty<KeyboardLayoutInfo>();

        var result = new List<KeyboardLayoutInfo>(count);
        var seen = new HashSet<uint>();
        foreach (var handle in handles)
        {
            if (handle == IntPtr.Zero)
                continue;

            uint hkl = (uint)(long)handle;
            if (!seen.Add(hkl))
                continue;

            uint lcid = hkl & 0xFFFF;
            result.Add(new KeyboardLayoutInfo(hkl, lcid, GetDisplayName(hkl)));
        }

        result.Sort((a, b) =>
        {
            int cmp = b.Lcid.CompareTo(a.Lcid);
            return cmp != 0 ? cmp : a.Hkl.CompareTo(b.Hkl);
        });

        return result;
    }

    public static string GetDisplayName(uint hkl)
    {
        uint lcid = hkl & 0xFFFF;

        if (lcid == 0x0429)
            return "فارسی";

        if (lcid == 0x0409)
            return "English (United States)";

        if (lcid == 0x0809)
            return "English (United Kingdom)";

        if (!OperatingSystem.IsWindows())
            return $"Layout 0x{hkl:X8}";

        string english = GetInfo(lcid, 0x1002);
        if (!string.IsNullOrWhiteSpace(english))
            return $"English ({english})";

        string slang = GetInfo(lcid, 0x03);
        return string.IsNullOrWhiteSpace(slang) ? $"Layout 0x{hkl:X8}" : slang;
    }

    private static string GetInfo(uint lcid, int type)
    {
        var buffer = new StringBuilder(256);
        return NativeMethods.GetLocaleInfo(lcid, type, buffer, buffer.Capacity) > 0
            ? buffer.ToString()
            : string.Empty;
    }
}