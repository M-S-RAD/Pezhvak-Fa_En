namespace Pezhvak.Core.Services;

public static class LayoutResolver
{
    /// <summary>
    /// Resolves an HKL to a sound target using the user's explicit layout assignments.
    /// Unknown layouts map to <see cref="SoundTarget.None"/> and therefore stay silent.
    /// </summary>
    public static LanguageProfile? Resolve(uint hkl, IEnumerable<LanguageProfile> profiles)
    {
        foreach (var profile in profiles)
        {
            if (profile.Layouts.Contains(hkl))
                return profile;
        }

        return null;
    }

    public static SoundTarget Resolve(uint hkl, IEnumerable<uint> persian, IEnumerable<uint> english)
    {
        var p = persian as IReadOnlyCollection<uint> ?? persian.ToArray();
        var e = english as IReadOnlyCollection<uint> ?? english.ToArray();

        if (p.Contains(hkl))
            return SoundTarget.Persian;

        if (e.Contains(hkl))
            return SoundTarget.English;

        return SoundTarget.None;
    }
}