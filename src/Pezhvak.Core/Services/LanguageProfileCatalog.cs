using Pezhvak.Core.Models;

namespace Pezhvak.Core.Services;

/// <summary>
/// Builds and migrates language profiles. The app has no hard-coded two-language
/// limit: every installed keyboard language gets a profile, and the user chooses
/// its default/custom sound.
/// </summary>
public static class LanguageProfileCatalog
{
    public static string KeyForLcid(uint lcid) =>
        lcid == 0x0429 ? "fa" :
        lcid is 0x0409 or 0x0809 ? "en" :
        $"lcid-{lcid:X4}";

    public static string DisplayForLcid(uint lcid) =>
        lcid == 0x0429 ? "فارسی" :
        lcid is 0x0409 or 0x0809 ? "English" :
        $"زبان 0x{lcid:X4}";

    public static void Initialize(AppSettings settings)
    {
        MigrateLegacy(settings);
        if (settings.LanguageProfiles.Count == 0)
            AssignDefaults(settings);
        else
            EnsureForDetected(settings);
        settings.Normalize();
    }

    public static void MigrateLegacy(AppSettings settings)
    {
        if (settings.LanguageProfiles is { Count: > 0 })
            return;

        bool hasOld = settings.PersianLayouts.Count > 0
            || settings.EnglishLayouts.Count > 0
            || !string.IsNullOrWhiteSpace(settings.PersianCustomFile)
            || !string.IsNullOrWhiteSpace(settings.EnglishCustomFile);
        if (!hasOld)
            return;

        var profiles = new List<LanguageProfile>();
        if (settings.PersianLayouts.Count > 0 || !string.IsNullOrWhiteSpace(settings.PersianCustomFile))
        {
            profiles.Add(new LanguageProfile
            {
                Id = "fa",
                DisplayName = "فارسی",
                DefaultSoundId = SoundId.Persian,
                CustomFile = settings.PersianCustomFile,
                Layouts = settings.PersianLayouts.Distinct().ToList()
            });
        }

        if (settings.EnglishLayouts.Count > 0 || !string.IsNullOrWhiteSpace(settings.EnglishCustomFile))
        {
            profiles.Add(new LanguageProfile
            {
                Id = "en",
                DisplayName = "English",
                DefaultSoundId = SoundId.English,
                CustomFile = settings.EnglishCustomFile,
                Layouts = settings.EnglishLayouts.Distinct().ToList()
            });
        }

        settings.LanguageProfiles = profiles;
    }

    public static void AssignDefaults(AppSettings settings)
    {
        var discovered = LayoutCatalog.DiscoverAll();
        var profiles = new List<LanguageProfile>();

        foreach (var group in discovered.GroupBy(i => KeyForLcid(i.Lcid)))
        {
            var first = group.First();
            bool isFa = group.Key == "fa";
            bool isEn = group.Key == "en";
            profiles.Add(new LanguageProfile
            {
                Id = group.Key,
                DisplayName = isFa ? "فارسی" : isEn ? "English" : first.DisplayName,
                DefaultSoundId = isFa ? SoundId.Persian : isEn ? SoundId.English : null,
                Layouts = group.Select(i => i.Hkl).Distinct().ToList()
            });
        }

        if (profiles.Count == 0)
        {
            profiles.Add(new LanguageProfile { Id = "fa", DisplayName = "فارسی", DefaultSoundId = SoundId.Persian });
            profiles.Add(new LanguageProfile { Id = "en", DisplayName = "English", DefaultSoundId = SoundId.English });
        }

        settings.LanguageProfiles = profiles;
    }

    public static void EnsureForDetected(AppSettings settings)
    {
        var discovered = LayoutCatalog.DiscoverAll();
        foreach (var group in discovered.GroupBy(i => KeyForLcid(i.Lcid)))
        {
            if (settings.LanguageProfiles.Any(p => p.Id == group.Key))
                continue;

            var first = group.First();
            settings.LanguageProfiles.Add(new LanguageProfile
            {
                Id = group.Key,
                DisplayName = group.Key == "fa" ? "فارسی" : group.Key == "en" ? "English" : first.DisplayName,
                DefaultSoundId = null,
                Layouts = group.Select(i => i.Hkl).Distinct().ToList()
            });
        }
    }

    public static void ResetLayouts(AppSettings settings)
    {
        var discovered = LayoutCatalog.DiscoverAll();
        foreach (var profile in settings.LanguageProfiles)
        {
            profile.Layouts = discovered
                .Where(i => KeyForLcid(i.Lcid) == profile.Id)
                .Select(i => i.Hkl)
                .Distinct()
                .ToList();
        }
        settings.Normalize();
    }
}
