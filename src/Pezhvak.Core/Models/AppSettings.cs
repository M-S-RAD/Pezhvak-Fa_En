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
    public bool BackgroundAudioEnabled => LanguageDetectionEnabled || TypingDetectionEnabled || ShortcutSounds.Any(s => s.Enabled);

    public string Theme { get; set; } = "Auto";
    public string NextTheme() => Theme switch { "Light" => "Dark", "Dark" => "Auto", _ => "Light" };

    public const string DefaultShortcut = "Ctrl+Space";
    public List<ShortcutSound> ShortcutSounds { get; set; } = ShortcutSound.Defaults();
    public string CorrectionShortcut { get; set; } = DefaultShortcut;
    public LanguageProfile CorrectionSound { get; set; } = NewCorrectionSound();
    private static LanguageProfile NewCorrectionSound() => new()
    {
        Id = "correction", DisplayName = "اصلاح موفق متن", DefaultSoundId = SoundId.Correct
    };

    public bool StartOnLogin { get; set; } = true;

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
        if (Theme is not ("Dark" or "Light" or "Auto")) Theme = "Auto";
        // The old UI exposed a fixed 150 ms poll. Detect transitions much more
        // aggressively; this is the largest app-side term in the reaction time.
        CheckIntervalMs = 30;
        AudioVolumePercent = Math.Clamp(AudioVolumePercent, 0, 100);

        if (string.IsNullOrWhiteSpace(CorrectionShortcut)) CorrectionShortcut = DefaultShortcut;
        ShortcutSounds ??= ShortcutSound.Defaults();
        ShortcutSounds.RemoveAll(item => item is null);
        var ids = new HashSet<Guid>();
        foreach (var item in ShortcutSounds)
        {
            if (item.Id == Guid.Empty || !ids.Add(item.Id)) { item.Id = Guid.NewGuid(); ids.Add(item.Id); }
            item.Name ??= "";
            item.Shortcut ??= "";
            item.Sound ??= new();
            item.Sound.Id = "cue" + item.Id.ToString("N");
            item.Sound.DisplayName = "صدای میان‌بر";
            item.Sound.Layouts = [];
            string? file = SanitizeFileName(item.Sound.CustomFile);
            item.Sound.CustomFile = file != null && Path.GetFileNameWithoutExtension(file) == "custom-" + item.Sound.Id ? file : null;
            if (item.Sound.DefaultSoundId is SoundId sound && !Enum.IsDefined(sound)) item.Sound.DefaultSoundId = null;
        }
        CorrectionSound ??= NewCorrectionSound();
        CorrectionSound.Id = "correction";
        CorrectionSound.DisplayName = "اصلاح موفق متن";
        CorrectionSound.Layouts = [];
        CorrectionSound.CustomFile = SanitizeFileName(CorrectionSound.CustomFile);
        if (CorrectionSound.DefaultSoundId is SoundId id && !Enum.IsDefined(id))
            CorrectionSound.DefaultSoundId = SoundId.Correct;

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