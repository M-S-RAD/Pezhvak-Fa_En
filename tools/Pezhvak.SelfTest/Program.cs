using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using NAudio.Wave;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;

string root = Path.Combine(Path.GetTempPath(), "pezhvak-selftest-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
string assets = AppContext.BaseDirectory;

int passed = 0;
int failed = 0;

void Check(bool condition, string name)
{
    if (condition)
    {
        passed++;
        Console.WriteLine($"PASS  {name}");
    }
    else
    {
        failed++;
        Console.WriteLine($"FAIL  {name}");
    }
}

bool WaitFor(Func<bool> condition, int timeoutMs)
{
    var stopwatch = Stopwatch.StartNew();
    while (stopwatch.ElapsedMilliseconds < timeoutMs)
    {
        if (condition())
            return true;

        Thread.Sleep(50);
    }

    return condition();
}

bool HasNonSilentSamples(byte[] data, int offset, int length)
{
    for (int i = offset; i + 1 < length; i += 2)
    {
        if (BitConverter.IsLittleEndian && BitConverter.ToInt16(data, i) != 0)
            return true;
        if (!BitConverter.IsLittleEndian && BitConverter.ToInt16(data, i) != 0)
            return true;
    }

    return false;
}

try
{
    // 1) Settings round-trip, new typing setting and duplicate/path sanitising.
    string settingsRoot = Path.Combine(root, "settings");
    var first = new SettingsService(settingsRoot, new AppLog(Path.Combine(settingsRoot, "Logs")));
    first.Load();
    first.Current.StartOnLogin = true;
    first.Current.StartMinimized = true;
    first.Current.CheckIntervalMs = 250;
    first.Current.TypingDetectionEnabled = true;
    first.Current.PersianLayouts = new List<uint> { 0x04290429, 0x04290429 };
    first.Current.EnglishLayouts = new List<uint> { 0x04090409, 0x04290429 };
    first.Current.PersianCustomFile = "custom-fa.wav";
    first.Current.EnglishCustomFile = "custom-en.wav";
    first.Save(first.Current);

    var second = new SettingsService(settingsRoot, new AppLog(Path.Combine(settingsRoot, "Logs")));
    var loaded = second.Load();
    LanguageProfileCatalog.Initialize(loaded);
    Check(loaded.StartOnLogin, "settings: StartOnLogin persisted");
    Check(loaded.StartMinimized, "settings: StartMinimized persisted");
    Check(loaded.CheckIntervalMs == 30, "settings: polling interval is normalized to 30 ms");
    Check(loaded.TypingDetectionEnabled, "settings: TypingDetectionEnabled persisted");
    Check(loaded.PersianLayouts.Count == 1 && loaded.PersianLayouts[0] == 0x04290429, "settings: duplicate Persian layout deduplicated");
    Check(loaded.EnglishLayouts.Count == 1 && loaded.EnglishLayouts[0] == 0x04090409, "settings: layout claimed by Persian removed from English");
    Check(loaded.PersianCustomFile == "custom-fa.wav", "settings: custom Persian file name persisted");
    Check(loaded.EnglishCustomFile == "custom-en.wav", "settings: custom English file name persisted");
    var migratedFa = loaded.LanguageProfiles.Single(p => p.Id == "fa");
    var migratedEn = loaded.LanguageProfiles.Single(p => p.Id == "en");
    Check(migratedFa.DefaultSoundId == SoundId.Persian
            && migratedFa.CustomFile == "custom-fa.wav"
            && migratedFa.Layouts.Contains(0x04290429),
        "settings: legacy Persian settings migrate to a language profile");
    Check(migratedEn.DefaultSoundId == SoundId.English
            && migratedEn.CustomFile == "custom-en.wav"
            && migratedEn.Layouts.Contains(0x04090409),
        "settings: legacy English settings migrate to a language profile");

    string oldRoot = Path.Combine(root, "old-settings");
    Directory.CreateDirectory(oldRoot);
    await File.WriteAllTextAsync(Path.Combine(oldRoot, "settings.json"), """{"AudioEnabled":true}""", Encoding.UTF8);
    var oldSettings = new SettingsService(oldRoot, new AppLog(Path.Combine(oldRoot, "Logs"))).Load();
    Check(oldSettings.TypingDetectionEnabled && oldSettings.LanguageDetectionEnabled,
        "settings: missing detection settings default to enabled");
    string oldMutedRoot = Path.Combine(root, "old-muted-settings");
    Directory.CreateDirectory(oldMutedRoot);
    await File.WriteAllTextAsync(Path.Combine(oldMutedRoot, "settings.json"), """{"AudioEnabled":false}""", Encoding.UTF8);
    var oldMuted = new SettingsService(oldMutedRoot, new AppLog(Path.Combine(oldMutedRoot, "Logs"))).Load();
    Check(!oldMuted.TypingDetectionEnabled && !oldMuted.BackgroundAudioEnabled,
        "settings: legacy master mute migrates without enabling typing");

    var freshDefaults = new AppSettings();
    Check(freshDefaults.LanguageDetectionEnabled && freshDefaults.TypingDetectionEnabled
            && freshDefaults.BackgroundAudioEnabled,
        "settings: both independent detectors default to enabled");
    var onlyTyping = new AppSettings { AudioEnabled = false, TypingDetectionEnabled = true };
    var onlyLanguage = new AppSettings { AudioEnabled = true, TypingDetectionEnabled = false };
    var neither = new AppSettings { AudioEnabled = false, TypingDetectionEnabled = false };
    Check(onlyTyping.BackgroundAudioEnabled && !onlyTyping.LanguageDetectionEnabled
            && onlyLanguage.BackgroundAudioEnabled && !onlyLanguage.TypingDetectionEnabled
            && !neither.BackgroundAudioEnabled,
        "settings: each detector can be the only active audio source");
    LanguageProfileCatalog.Initialize(oldSettings);
    Check(oldSettings.LanguageProfiles.Count > 0, "settings: empty/legacy settings get detected language profiles");

    // 2) Corrupt JSON: defaults + backup, never a crash.
    string corruptRoot = Path.Combine(root, "corrupt");
    Directory.CreateDirectory(corruptRoot);
    string corruptPath = Path.Combine(corruptRoot, "settings.json");
    await File.WriteAllTextAsync(corruptPath, "this is not json {{{", Encoding.UTF8);
    var corruptService = new SettingsService(corruptRoot, new AppLog(Path.Combine(corruptRoot, "Logs")));
    var corrupt = corruptService.Load();
    Check(!corruptService.LoadedFromDisk, "settings: corrupt file is not loaded");
    Check(corrupt.AudioEnabled && !corrupt.StartOnLogin, "settings: corrupt file falls back to defaults");
    Check(Directory.GetFiles(corruptRoot, "settings.json.corrupt-*").Length == 1, "settings: corrupt file backed up");
    Check((await File.ReadAllTextAsync(Directory.GetFiles(corruptRoot, "settings.json.corrupt-*")[0])).Contains("not json"),
        "settings: backup contains the original bytes");

    // 3) Missing settings: defaults, no backup.
    string emptyRoot = Path.Combine(root, "empty");
    var emptyService = new SettingsService(emptyRoot, new AppLog(Path.Combine(emptyRoot, "Logs")));
    var empty = emptyService.Load();
    Check(empty.AudioEnabled && !empty.StartOnLogin && empty.PersianLayouts.Count == 0,
        "settings: missing file gives defaults");

    // 4) Path traversal is rejected for custom sound names.
    var hostile = new AppSettings { PersianCustomFile = @"C:\Windows\System32\evil.wav", EnglishCustomFile = "..\\..\\evil.wav" };
    hostile.Normalize();
    Check(hostile.PersianCustomFile is null && hostile.EnglishCustomFile is null,
        "settings: absolute/traversal custom file names rejected");
    var friendly = new AppSettings { PersianCustomFile = "custom-fa.wav" };
    friendly.Normalize();
    Check(friendly.PersianCustomFile == "custom-fa.wav", "settings: plain custom file name accepted");

    // 5) Sound library: defaults, custom copy/rename display, corrupt/missing rejection, restart and fallback.
    string sounds = Path.Combine(root, "sounds");
    var library = new SoundLibrary(sounds);
    Check(library.LoadDefaults(assets), "audio: default FA/EN load into memory");
    Check(library.Resolve(SoundId.Persian) is not null && library.Resolve(SoundId.English) is not null,
        "audio: both defaults resolvable");
    Check(library.DefaultSoundIds.Contains(SoundId.Default3)
            && library.DefaultSoundIds.Contains(SoundId.Default4)
            && library.Resolve(SoundId.Default3) is not null
            && library.Resolve(SoundId.Default4) is not null,
        "audio: supplied Default3/Default4 are in the default sound list");

    var loadedPcm = library.Resolve(SoundId.Persian);
    Check(loadedPcm?.Pcm16 is { Length: > 0 }
            && loadedPcm.PlaybackFormat?.SampleRate == 44100
            && loadedPcm.PlaybackFormat.Channels == 1
            && loadedPcm.PlaybackFormat.BitsPerSample == 16,
        "audio: sounds are decoded to PCM once at load time");

    string renamedSource = Path.Combine(root, "my-persian-voice.wav");
    File.Copy(Path.Combine(assets, "FA.wav"), renamedSource);
    Check(library.TryLoadCustom(SoundId.Persian, renamedSource), "audio: valid custom WAV accepted");
    Check(File.Exists(Path.Combine(sounds, "custom-fa.wav")), "audio: custom WAV copied into Sounds folder");
    Check(library.HasCustom(SoundId.Persian), "audio: custom sound marked loaded");
    Check(library.Resolve(SoundId.Persian)?.DisplayName == "my-persian-voice.wav", "audio: custom UI shows original selected name");
    Check(library.Resolve(SoundId.Persian)?.SourcePath.EndsWith("custom-fa.wav", StringComparison.OrdinalIgnoreCase) == true,
        "audio: custom playback uses the reliable copied file");
    File.Delete(renamedSource);
    Check(library.Resolve(SoundId.Persian) is not null, "audio: custom survives deletion of the original source");

    string garbage = Path.Combine(root, "garbage.wav");
    await File.WriteAllTextAsync(garbage, "definitely not a wav file", Encoding.UTF8);
    Check(!library.TryLoadCustom(SoundId.English, garbage), "audio: corrupt WAV rejected");
    Check(library.GetError(SoundId.English) is not null, "audio: corrupt WAV produces a readable error");
    Check(!library.TryLoadCustom(SoundId.English, Path.Combine(root, "missing.wav")), "audio: missing file rejected");

    // Simulates app restart: custom file is read from the Sounds folder by its stored name.
    var restarted = new SoundLibrary(sounds);
    Check(restarted.LoadDefaults(assets), "audio: defaults reload after restart");
    Check(restarted.TryLoadCustom(SoundId.Persian, Path.Combine(sounds, "custom-fa.wav")), "audio: custom sound reloaded after restart");

    restarted.ClearCustom(SoundId.Persian);
    Check(!File.Exists(Path.Combine(sounds, "custom-fa.wav")), "audio: clearing custom deletes copied file");
    Check(restarted.Resolve(SoundId.Persian)?.DisplayName == "FA.wav", "audio: falls back to default after custom cleared");

    // 6) Layout resolution: explicit IDs, multiple layouts, unknown stays silent.
    uint fa = 0x04290429, en = 0x04090409, de = 0x04070807, fr = 0x04080408;
    Check(LayoutResolver.Resolve(fa, new uint[] { fa }, new uint[] { en }) == SoundTarget.Persian,
        "layout: Persian HKL maps to Persian");
    Check(LayoutResolver.Resolve(en, new uint[] { fa }, new uint[] { en }) == SoundTarget.English,
        "layout: English HKL maps to English");
    Check(LayoutResolver.Resolve(de, new uint[] { fa }, new uint[] { en }) == SoundTarget.None,
        "layout: unmapped layout is silent");
    Check(LayoutResolver.Resolve(de, new uint[] { de, fa }, new uint[] { en }) == SoundTarget.Persian,
        "layout: second Persian layout can be mapped");
    Check(LayoutResolver.Resolve(fr, new uint[] { fa }, new uint[] { fr, en }) == SoundTarget.English,
        "layout: second English layout can be mapped");

    // Layout dedupe/version: one genuine transition -> one event/version; rapid
    // genuine transitions must not be collapsed.
    uint fakeLayout = 0x04090409;
    using (var layout = new KeyboardLayoutService(() => fakeLayout, enableTimer: false))
    {
        var events = new List<(uint Hkl, long Version)>();
        layout.Changed += (_, e) => events.Add((e.Hkl, e.Version));
        layout.Start();
        layout.Poll();
        Check(events.Count == 0 && layout.Version == 0,
            "layout: initial state does not raise playback");

        fakeLayout = 0x04290429;
        layout.Poll();
        Check(events.Count == 1 && events[0].Version == 1 && events[0].Hkl == 0x04290429,
            "layout: genuine transition raises once with version");

        layout.Poll();
        Check(events.Count == 1, "layout: repeated same state does not duplicate playback");

        fakeLayout = 0x04090409;
        layout.Poll();
        Check(events.Count == 2 && events[1].Version == 2,
            "layout: reverse transition raises with next version");

        fakeLayout = 0x04290429;
        layout.Poll();
        Check(events.Count == 3 && events[2].Version == 3,
            "layout: third genuine transition raises");

        fakeLayout = 0x04090409;
        layout.Poll();
        fakeLayout = 0x04290429;
        layout.Poll();
        Check(events.Count == 5 && events[3].Version == 4 && events[4].Version == 5,
            "layout: rapid genuine transitions are not collapsed");
    }

    // 6b) Focus/window snapshots: a focus change or an unstable Win32 read must
    // never be committed as a language transition. A real same-window change needs
    // one confirmation sample before it raises exactly one event.
    var windowA = new IntPtr(0x1000);
    var windowB = new IntPtr(0x2000);
    var windowC = new IntPtr(0x3000);
    var snapshot = new KeyboardLayoutSnapshot(windowA, 11, en, true);
    using (var layout = new KeyboardLayoutService(() => snapshot, enableTimer: false))
    {
        var events = new List<(uint Hkl, long Version)>();
        layout.Changed += (_, e) => events.Add((e.Hkl, e.Version));
        layout.Start();
        layout.Poll();
        Check(events.Count == 0, "layout: snapshot baseline is silent");

        snapshot = snapshot with { Hkl = fa };
        layout.Poll();
        Check(events.Count == 0, "layout: first changed sample is only pending");
        layout.Poll();
        Check(events.Count == 1 && events[0].Hkl == fa && events[0].Version == 1,
            "layout: stable same-window change commits once");

        // Chrome/taskbar/desktop-style focus changes are silent re-baselines.
        snapshot = new KeyboardLayoutSnapshot(windowB, 22, en, true);
        layout.Poll();
        Check(events.Count == 1 && layout.Version == 1,
            "layout: foreground window change does not play");
        snapshot = new KeyboardLayoutSnapshot(windowB, 22, fa, true);
        layout.Poll();
        layout.Poll();
        Check(events.Count == 2 && events[1].Version == 2,
            "layout: later real change in new window still works");

        // Simulate focus changing between the two native reads. The unstable sample
        // and the following baseline must not emit a sound.
        snapshot = new KeyboardLayoutSnapshot(windowC, 33, en, false);
        layout.Poll();
        snapshot = new KeyboardLayoutSnapshot(windowC, 33, en, true);
        layout.Poll();
        Check(events.Count == 2 && layout.Version == 2,
            "layout: unstable focus race is discarded");

        snapshot = new KeyboardLayoutSnapshot(IntPtr.Zero, 0, 0, true);
        layout.Poll();
        snapshot = new KeyboardLayoutSnapshot(windowA, 11, fa, true);
        layout.Poll();
        Check(events.Count == 2 && layout.Version == 2,
            "layout: returning from no foreground is silent");
    }

    // 7) Typing timing rules, independent per-language cooldowns and 10s session pause.
    long Ts(double seconds) => (long)(seconds * TimeSpan.TicksPerSecond);
    var typing = new TypingTrigger(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    Check(typing.OnKey(0, "fa").Kind == TypingDecisionKind.Play, "typing: first valid key plays");
    Check(typing.OnKey(Ts(0.001), "fa").Kind == TypingDecisionKind.SkipTypingSession, "typing: continuous typing is silent");
    typing.NotifyPlayed("fa", 0);
    Check(typing.OnKey(Ts(11), "fa").Kind == TypingDecisionKind.Play, "typing: >10s pause replays");
    typing.NotifyPlayed("fa", Ts(11));

    var independent = new TypingTrigger(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    Check(independent.OnKey(0, "fa").Kind == TypingDecisionKind.Play, "typing: Persian first key plays");
    independent.NotifyPlayed("fa", 0);
    Check(independent.OnKey(Ts(20), "en").Kind == TypingDecisionKind.Play,
        "typing: other language has independent cooldown");
    independent.NotifyPlayed("en", Ts(20));
    Check(independent.OnKey(Ts(21), "fa").Kind == TypingDecisionKind.SkipTypingSession,
        "typing: same typing session stays silent after a language change");

    var cooldown = new TypingTrigger(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    cooldown.OnKey(0, "fa");
    cooldown.NotifyPlayed("fa", 0);
    cooldown.NotifyPlayed("en", Ts(6));
    Check(cooldown.OnKey(Ts(11), "en").Kind == TypingDecisionKind.SkipCooldown,
        "typing: 10s language cooldown blocks duplicate");
    Check(cooldown.OnKey(Ts(22.001), "fa").Kind == TypingDecisionKind.Play,
        "typing: Persian cooldown is independent");

    // A language-change sound is not a typing playback. It must not call
    // NotifyPlayed, so it cannot extend the 10s typing cooldown.
    var separated = new TypingTrigger(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    Check(separated.OnKey(0, "fa").Kind == TypingDecisionKind.Play,
        "typing: first key plays before a language change");
    // Language sound at 2s (deliberately no NotifyPlayed), then typing at 11s.
    Check(separated.OnKey(Ts(11), "fa").Kind == TypingDecisionKind.Play,
        "typing: language playback does not suppress typing after the typing session");

    // 7b) Per-language profiles, custom file persistence, and profile layout resolution.
    var profile = new LanguageProfile
    {
        Id = "profile-test",
        DisplayName = "Test profile",
        DefaultSoundId = SoundId.English
    };
    var profileSource = Path.Combine(root, "profile-custom.wav");
    File.Copy(Path.Combine(assets, "FA.wav"), profileSource);
    Check(library.TryLoadCustom(profile, profileSource, out string saved),
        "audio: per-language profile custom WAV accepted");
    Check(profile.CustomFile == saved, "audio: profile custom file is stored by name");
    Check(library.ResolveProfile(profile)?.DisplayName == "profile-custom.wav",
        "audio: profile resolves to custom file");
    Check(File.Exists(Path.Combine(sounds, saved)), "audio: profile custom WAV copied to Sounds folder");
    string customSaved = saved;

    var profileRestart = new SoundLibrary(sounds);
    Check(profileRestart.LoadDefaults(assets), "audio: restart library loads defaults");
    Check(profileRestart.TryLoadCustom(profile, Path.Combine(sounds, profile.CustomFile!), out _),
        "audio: profile custom file survives restart and is reloaded by name");
    Check(profileRestart.ResolveProfile(profile)?.SourcePath.EndsWith(saved, StringComparison.OrdinalIgnoreCase) == true,
        "audio: restarted profile resolves custom file");
    profileRestart.ClearCustom(profile);
    Check(!File.Exists(Path.Combine(sounds, customSaved)),
        "audio: profile reset removes copied custom file");
    Check(profileRestart.ResolveProfile(profile)?.DisplayName == "EN.wav",
        "audio: profile reset falls back to English default");

    var faProfile = new LanguageProfile
    {
        Id = "fa",
        DisplayName = "فارسی",
        DefaultSoundId = SoundId.Persian,
        Layouts = new List<uint> { 0x04290429 }
    };
    var enProfile = new LanguageProfile
    {
        Id = "en",
        DisplayName = "English",
        DefaultSoundId = SoundId.English,
        Layouts = new List<uint> { 0x04090409 }
    };
    Check(LayoutResolver.Resolve(0x04070407, new[] { faProfile, enProfile }) is null,
        "layout: unassigned layout has no profile");
    Check(ReferenceEquals(LayoutResolver.Resolve(0x04290429, new[] { faProfile, enProfile }), faProfile),
        "layout: profile resolver matches Persian HKL");
    Check(ReferenceEquals(LayoutResolver.Resolve(0x04090409, new[] { faProfile, enProfile }), enProfile),
        "layout: profile resolver matches English HKL");

    // 7b2) Non-WAV import: AIFF exercises NAudio's non-WAV reader on every host.
    // The copied file must keep .aiff (not be renamed to .wav), decode to PCM, and
    // survive deletion of the original plus a library restart.
    string aiffPath = Path.Combine(root, "voice.aiff");
    using (var source = new WaveFileReader(Path.Combine(assets, "FA.wav")))
        AiffFileWriter.CreateAiffFile(aiffPath, source);

    var multi = new SoundLibrary(Path.Combine(root, "multi-sounds"));
    Check(multi.LoadDefaults(assets), "audio: defaults load for multi-format test");
    Check(multi.TryLoadCustom(SoundId.English, aiffPath), "audio: valid AIFF accepted");
    var multiLoaded = multi.Resolve(SoundId.English);
    Check(multiLoaded?.SourcePath.EndsWith(".aiff", StringComparison.OrdinalIgnoreCase) == true
            && multiLoaded.Pcm16 is { Length: > 0 }
            && multiLoaded.PlaybackFormat?.SampleRate == 44100,
        "audio: AIFF keeps its extension and decoded PCM");
    string multiCopied = Path.Combine(root, "multi-sounds", "custom-en.aiff");
    Check(File.Exists(multiCopied), "audio: AIFF copied with a matching extension");
    File.Delete(aiffPath);
    Check(multi.Resolve(SoundId.English) is not null, "audio: imported AIFF survives source deletion");

    var multiRestart = new SoundLibrary(Path.Combine(root, "multi-sounds"));
    Check(multiRestart.LoadDefaults(assets), "audio: multi-format defaults reload");
    Check(multiRestart.TryLoadCustom(SoundId.English, multiCopied), "audio: AIFF reloads after restart");

    var multiProfile = new LanguageProfile { Id = "multi", DefaultSoundId = SoundId.English };
    Check(multi.TryLoadCustom(multiProfile, multiCopied, out string multiSaved)
            && multiSaved.EndsWith(".aiff", StringComparison.OrdinalIgnoreCase),
        "audio: profile custom import preserves non-WAV extension");

    // MP3 uses Windows Media Foundation in NAudio 2.2.1. Keep a real fixture in the
    // project so the Windows run can verify it; Linux explicitly reports the skip.
    string mp3Path = Path.Combine(assets, "TestAssets", "sample.mp3");
    if (OperatingSystem.IsWindows())
    {
        var mp3Library = new SoundLibrary(Path.Combine(root, "mp3-sounds"));
        Check(mp3Library.LoadDefaults(assets), "audio: defaults load for MP3 test");
        Check(mp3Library.TryLoadCustom(SoundId.Persian, mp3Path), "audio: valid MP3 accepted on Windows");
        var mp3Loaded = mp3Library.Resolve(SoundId.Persian);
        Check(mp3Loaded?.SourcePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) == true
                && mp3Loaded.Pcm16 is { Length: > 0 },
            "audio: MP3 keeps extension and decoded PCM");
        string mp3Copied = Path.Combine(root, "mp3-sounds", "custom-fa.mp3");
        Check(File.Exists(mp3Copied), "audio: MP3 copied with matching extension");
        var mp3Restart = new SoundLibrary(Path.Combine(root, "mp3-sounds"));
        Check(mp3Restart.LoadDefaults(assets) && mp3Restart.TryLoadCustom(SoundId.Persian, mp3Copied),
            "audio: MP3 reloads after restart");
    }
    else
    {
        Console.WriteLine("SKIP  MP3 Media Foundation decode (requires Windows)");
    }

    // 7c) Typing key filter: writing keys yes; Backspace/modifiers/Space/Enter/navigation no.
    Check(TypingDetectionService.IsTypingKey(0x41), "typing: uppercase A is a typing key");
    Check(TypingDetectionService.IsTypingKey(0x30), "typing: digit 0 is a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x08), "typing: Backspace is not a typing key");
    Check(TypingDetectionService.IsTypingKey(0xBA), "typing: punctuation is a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x31, true), "typing: Win+number is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x43, true), "typing: Ctrl+C is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x41, true), "typing: Alt+A is not a typing key");
    Check(TypingDetectionService.IsTypingKey(0x41), "typing: plain A is a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x20), "typing: Space is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x0D), "typing: Enter is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0xA2), "typing: Ctrl is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0xA3), "typing: Shift is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x12), "typing: Alt is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x1B), "typing: Esc is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x25), "typing: Left arrow is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x70), "typing: F1 is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x6B), "typing: keypad + is not a typing key");
    Check(!TypingDetectionService.IsTypingKey(0x6F), "typing: keypad / is not a typing key");

    // 7c-2) Hook-level modifier state: left/right/generic Ctrl/Alt, Alt flags,
    // Win, simultaneous sides, and release-one-while-other-held.
    var keyFilter = new TypingKeyFilter();
    Check(!keyFilter.OnKey(0x11, true, 0, out _), "filter: generic Ctrl down is a modifier event");
    Check(!keyFilter.OnKey(0x57, true, 0, out bool ctrlW) && !ctrlW,
        "filter: generic Ctrl+W is not typing");
    Check(!keyFilter.OnKey(0x11, false, 0, out _), "filter: generic Ctrl up is a modifier event");
    Check(keyFilter.OnKey(0x41, true, 0, out bool plainA) && plainA,
        "filter: plain A after Ctrl release is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0xA2, true, 0, out _), "filter: left Ctrl down is tracked");
    Check(!keyFilter.OnKey(0xA3, true, 0, out _), "filter: right Ctrl down is tracked");
    Check(!keyFilter.OnKey(0xA2, false, 0, out _), "filter: left Ctrl up is tracked");
    Check(!keyFilter.OnKey(0x57, true, 0, out bool rightCtrlW) && !rightCtrlW,
        "filter: W with right Ctrl still held is not typing");
    Check(!keyFilter.OnKey(0xA3, false, 0, out _), "filter: right Ctrl up is tracked");
    Check(keyFilter.OnKey(0x41, true, 0, out bool bothCtrlReleased) && bothCtrlReleased,
        "filter: A after both Ctrl sides released is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0xA4, true, 0, out _), "filter: left Alt down is tracked");
    Check(!keyFilter.OnKey(0x46, true, 0, out bool altF) && !altF,
        "filter: Alt+F is not typing");
    Check(!keyFilter.OnKey(0xA4, false, 0, out _), "filter: left Alt up is tracked");
    Check(keyFilter.OnKey(0x41, true, 0, out bool altReleased) && altReleased,
        "filter: A after Alt release is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0x46, true, 0x20, out bool altDownFlag) && !altDownFlag,
        "filter: LLKHF_ALTDOWN alone suppresses typing");
    Check(keyFilter.OnKey(0x41, true, 0, out bool altFlagReleased) && altFlagReleased,
        "filter: A after Alt-down flag clears is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0x5B, true, 0, out _), "filter: Win down is tracked");
    Check(!keyFilter.OnKey(0x31, true, 0, out bool win1) && !win1,
        "filter: Win+1 is not typing");
    Check(!keyFilter.OnKey(0x5B, false, 0, out _), "filter: Win up is tracked");
    Check(keyFilter.OnKey(0x61, true, 0, out bool winReleased) && winReleased,
        "filter: A after Win release is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0xA2, true, 0, out _), "filter: simultaneous left Ctrl down");
    Check(!keyFilter.OnKey(0xA4, true, 0, out _), "filter: simultaneous left Alt down");
    Check(!keyFilter.OnKey(0xA2, false, 0, out _), "filter: simultaneous left Ctrl up");
    Check(!keyFilter.OnKey(0x57, true, 0, out bool stillAltW) && !stillAltW,
        "filter: W with Alt still held after Ctrl release is not typing");
    Check(!keyFilter.OnKey(0xA4, false, 0, out _), "filter: simultaneous left Alt up");
    Check(keyFilter.OnKey(0x41, true, 0, out bool bothAltCtrlReleased) && bothAltCtrlReleased,
        "filter: A after simultaneous sides released is typing");

    keyFilter.Reset();
    Check(!keyFilter.OnKey(0x12, true, 0, out _), "filter: Alt down for Alt+Tab");
    Check(!keyFilter.OnKey(0x09, true, 0, out bool altTab) && !altTab,
        "filter: Alt+Tab is not typing");
    Check(!keyFilter.OnKey(0x12, false, 0, out _), "filter: Alt up for Alt+Tab");
    Check(keyFilter.OnKey(0x41, true, 0, out bool altTabReleased) && altTabReleased,
        "filter: A after Alt+Tab is typing");

    keyFilter.Reset();
    Check(keyFilter.OnKey(0x41, true, 0, out bool shiftA) && shiftA,
        "filter: Shift/ordinary A remains typing");
    Check(keyFilter.OnKey(0x30, true, 0, out bool digit) && digit,
        "filter: digit remains typing");
    Check(keyFilter.OnKey(0xBA, true, 0, out bool punctuation) && punctuation,
        "filter: punctuation remains typing");

    // 7c) Volume 0 must mute the mixer output.
    var zeroMixer = AudioEngine.CreateMixerForTest();
    zeroMixer.Volume = 0;
    zeroMixer.AddSound(SoundId.Persian, library.Resolve(SoundId.Persian)!, null);
    var zeroBuffer = new byte[8192];
    int zeroRead = zeroMixer.Read(zeroBuffer, 0, zeroBuffer.Length);
    bool zeroSilent = zeroRead > 0 && zeroBuffer.All(b => b == 0);
    zeroMixer.Dispose();
    Check(zeroSilent, "audio: volume 0 mutes the mixed output");

    // 8) Mixer idle must return valid silence, not 0 (which NAudio treats as EOF).
    var idle = AudioEngine.CreateMixerForTest();
    var idleBuffer = new byte[8192];
    int idleRead = idle.Read(idleBuffer, 0, idleBuffer.Length);
    bool idleSilent = true;
    for (int i = 0; i < idleRead; i++)
    {
        if (idleBuffer[i] != 0)
        {
            idleSilent = false;
            break;
        }
    }

    Check(idleRead == idleBuffer.Length && idleSilent,
        "mixer: idle fills the complete request with valid silence");
    idle.Dispose();

    // A device can request a buffer much larger than one internal mixing block.
    // The mixer must fill that whole request and pad the tail after EOF with
    // silence rather than returning a short read (which can cause an underrun).
    var fullRequestMixer = AudioEngine.CreateMixerForTest();
    fullRequestMixer.AddSound(SoundId.Default4, library.Resolve(SoundId.Default4)!, null);
    var fullRequestBuffer = new byte[200000];
    int fullRequestRead = fullRequestMixer.Read(fullRequestBuffer, 0, fullRequestBuffer.Length);
    Check(fullRequestRead == fullRequestBuffer.Length
            && HasNonSilentSamples(fullRequestBuffer, 0, fullRequestRead),
        "mixer: large request is filled and EOF tail is silent");
    fullRequestMixer.Dispose();

    // 9) Mixer: two started sounds both reach the end and the output is non-silent.
    var mixer = AudioEngine.CreateMixerForTest();
    mixer.AddSound(SoundId.Persian, library.Resolve(SoundId.Persian)!, null);
    mixer.AddSound(SoundId.English, library.Resolve(SoundId.English)!, null);
    using (var memory = new MemoryStream())
    {
        long bytes = 0;
        using (var writer = new WaveFileWriter(memory, mixer.WaveFormat))
        {
            var buffer = new byte[8192];
            int read;
            var stopwatch = Stopwatch.StartNew();
            long targetBytes = (long)(2.8 * 44100.0 * 2);
            while (stopwatch.Elapsed.TotalSeconds < 2.8 && bytes < targetBytes)
            {
                read = mixer.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    break;

                writer.Write(buffer, 0, read);
                bytes += read;
            }
        }

        byte[] data = memory.ToArray();
        double seconds = bytes / (44100.0 * 2);
        Check(seconds > 2.3 && seconds < 2.9, "mixer: both sources run to full duration");
        Check(HasNonSilentSamples(data, 0, data.Length), "mixer: mixed output is non-silent");
    }

    mixer.Dispose();

    // 10) A long custom sound exercises PCM retention and streaming past the
    // old 256 KB ring capacity (3.2 s > 2.9 s at 44.1 kHz/mono/16).
    string longPath = Path.Combine(root, "long.wav");
    int longRate = 44100;
    int longFrames = (int)(3.2 * longRate);
    var longData = new byte[longFrames * 2];
    for (int i = 0; i < longFrames; i++)
    {
        // A deterministic pattern makes the old ring overwrite/wrap failures
        // visible in the mixer output, not just "non-silent".
        short sample = (i % 2 == 0) ? (short)1000 : (short)-1000;
        longData[i * 2] = (byte)(sample & 0xFF);
        longData[i * 2 + 1] = (byte)((sample >> 8) & 0xFF);
    }

    using (var writer = new WaveFileWriter(longPath, new WaveFormat(longRate, 16, 1)))
        writer.Write(longData, 0, longData.Length);

    Check(library.TryLoadCustom(SoundId.English, longPath), "audio: long custom WAV accepted");
    var customLong = library.Resolve(SoundId.English);
    Check(customLong?.Pcm16 is { Length: > 256 * 1024 }
            && customLong.PlaybackFormat?.SampleRate == 44100
            && customLong.PlaybackFormat.Channels == 1
            && customLong.PlaybackFormat.BitsPerSample == 16,
        "audio: custom sound keeps decoded PCM/format");

    var longMixer = AudioEngine.CreateMixerForTest();
    longMixer.AddSound(SoundId.English, customLong!, null);
    var longBuffer = new byte[(int)(3.4 * longRate * 2)];
    int longRead = 0;
    var longDeadline = Environment.TickCount64 + 5000;
    while (longRead < longBuffer.Length && Environment.TickCount64 < longDeadline)
    {
        // Small request sizes reproduce the old ring overwrite/wrap cases.
        int n = longMixer.Read(longBuffer, longRead, Math.Min(4410, longBuffer.Length - longRead));
        if (n <= 0)
            break;

        longRead += n;
        if (longRead >= (int)(3.2 * longRate * 2))
            break;
    }

    Check(longRead >= (int)(3.15 * longRate * 2), "mixer: long custom sound streams past old ring capacity");
    Check(HasNonSilentSamples(longBuffer, 0, longRead), "mixer: long custom sound is non-silent");

    byte[] expectedPcm = customLong!.Pcm16!;
    int compareLength = Math.Min(longRead, expectedPcm.Length);
    bool patternMatches = longRead >= expectedPcm.Length - 4096 && compareLength > 0;
    for (int i = 0; patternMatches && i < compareLength / 2; i++)
    {
        short actual = BitConverter.ToInt16(longBuffer, i * 2);
        short expected = BitConverter.ToInt16(expectedPcm, i * 2);
        // The mixer's float path is not bit-exact to PCM16 (it divides by
        // 32768 and scales by 32767); allow 1 LSB. The old ring corruption
        // produces much larger differences.
        if (Math.Abs((int)actual - expected) > 1)
        {
            patternMatches = false;
            break;
        }
    }

    Check(patternMatches, "mixer: long custom sound preserves decoded pattern within 1 LSB (old ring corruption)");
    longMixer.Dispose();

    if (OperatingSystem.IsWindows())
    {
    // 11) Audio engine: rapid switching never drops a started sound; all complete.
    // This section needs a real Windows audio device and is intentionally skipped
    // by the Linux-compatible CI run; mixer tests above still run there.
    var logs = new ConcurrentQueue<string>();
    var audioLib = new SoundLibrary(Path.Combine(root, "audio-sounds"));
    audioLib.LoadDefaults(assets);
    using (var engine = new AudioEngine(audioLib, logs.Enqueue))
    {
        engine.SetEnabled(true);
        engine.Play(SoundId.Persian);
        Thread.Sleep(250);
        engine.Play(SoundId.English);
        Thread.Sleep(50);
        engine.Play(SoundId.Persian);
        Thread.Sleep(50);
        engine.Play(SoundId.English);

        for (int i = 0; i < 6; i++)
        {
            engine.Play(i % 2 == 0 ? SoundId.Persian : SoundId.English);
            Thread.Sleep(40);
        }

        int completions = 0;
        bool all = WaitFor(() =>
        {
            completions = logs.Count(l => l.Contains("کامل شد"));
            return completions >= 10;
        }, 20000);

        Check(all && completions >= 10, "audio: rapid switches started every sound and all completed");
        Check(!logs.Any(l => l.Contains("هشدار")), "audio: no truncation/quality warnings");
        Check(logs.Any(l => l.Contains("درخواست پخش")), "audio: playback requests are logged");
        Check(logs.Any(l => l.Contains("شروع شد")), "audio: playback starts are logged");
        Check(logs.Any(l => l.Contains("پخش Persian")), "audio: Persian playback was requested from memory");
        Check(logs.Any(l => l.Contains("پخش English")), "audio: English playback was requested from memory");
        engine.Stop();
        engine.SetEnabled(false);
        engine.PlayPreview(SoundId.English);
        engine.SetEnabled(true);
    }
    }
    else
    {
        Console.WriteLine("SKIP  Windows audio-device playback checks (non-Windows host)");
    }
}
catch (Exception ex)
{
    failed++;
    Console.WriteLine("FAIL  unexpected exception: " + ex);
}
finally
{
    try { Directory.Delete(root, recursive: true); } catch { }
}

Console.WriteLine();
Console.WriteLine($"RESULT: {passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;