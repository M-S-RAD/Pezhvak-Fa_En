using System.Text.Json.Serialization;

namespace Pezhvak.Core.Models;

/// <summary>
/// User configuration. Persisted as JSON below %LOCALAPPDATA%\Pezhvak\settings.json.
/// Layouts are stored as HKL values (uint) because that is the stable Windows identifier.
/// </summary>
public sealed class AppSettings
{
    /// <summary>
    /// Legacy persisted name for language-change detection. It is no longer a master
    /// switch for typing audio; keep the JSON name for settings compatibility.
    /// </summary>
    public bool AudioEnabled { get; set; } = true;

    /// <summary>Independent typing detection; enabled for new and migrated settings.</summary>
    public bool TypingDetectionEnabled { get; set; } = true;

    /// <summary>Readable alias used by the UI and new code.</summary>
    [JsonIgnore]
    public bool LanguageDetectionEnabled
    {
        get => AudioEnabled;
        set => AudioEnabled = value;
    }

    /// <summary>Background output must remain alive when either detector is enabled.</summary>
    [JsonIgnore]
    public bool BackgroundAudioEnabled => LanguageDetectionEnabled || TypingDetectionEnabled;

    public bool StartOnLogin { get; set; }

    public bool StartMinimized { get; set; }

    public bool StartInTray { get; set; } = true;

    public bool CloseWindowToTray { get; set; } = true;

    public int CheckIntervalMs { get; set; } = 30;

    public int AudioVolumePercent { get; set; } = 100;

    public bool LayoutsInitialized { get; set; }

    public List<LanguageProfile> LanguageProfiles { get; set; } = new();

    public List<uint> PersianLayouts { get; set; } = new();

    public List<uint> EnglishLayouts { get; set; } = new();

    /// <summary>File name inside %LOCALAPPDATA%\Pezhvak\Sounds (never a user path).</summary>
    public string? PersianCustomFile { get; set; }

    public string? EnglishCustomFile { get; set; }

    public void Normalize()
    {
        // The old UI exposed a fixed 150 ms poll. Detect transitions much more
        // aggressively; this is the largest app-side term in the reaction time.
        CheckIntervalMs = 30;
        AudioVolumePercent = Math.Clamp(AudioVolumePercent, 0, 100);

        if (LanguageProfiles is null)
            LanguageProfiles = new List<LanguageProfile>();

        LanguageProfiles = LanguageProfiles
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Id))
            .GroupBy(p => p.Id!.Trim())
            .Select(g =>
            {
                var p = g.First();
                p.Id = p.Id.Trim();
                p.DisplayName = string.IsNullOrWhiteSpace(p.DisplayName) ? p.Id : p.DisplayName.Trim();
                p.Layouts = p.Layouts.Distinct().ToList();
                p.CustomFile = SanitizeFileName(p.CustomFile);
                return p;
            })
            .ToList();

        PersianLayouts = PersianLayouts.Distinct().ToList();
        var claimedByPersian = new HashSet<uint>(PersianLayouts);
        EnglishLayouts = EnglishLayouts.Where(h => !claimedByPersian.Contains(h)).Distinct().ToList();

        PersianCustomFile = SanitizeFileName(PersianCustomFile);
        EnglishCustomFile = SanitizeFileName(EnglishCustomFile);
    }

    private static string? SanitizeFileName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (name.Length > 255)
            return null;

        // Settings store a bare file name only. Reject anything that could point
        // outside the Sounds folder (including ".." and absolute paths).
        if (name is "." or "..")
            return null;

        if (Path.IsPathRooted(name))
            return null;

        if (name.Any(c => c == '\\' || c == '/'))
            return null;

        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;

        return name;
    }
}