using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Pezhvak.Core.Services;

/// <summary>
/// An audio file fully decoded into memory. No disk access is needed on the normal
/// playback path. SourceBytes retains the original encoded file for compatibility and
/// for readers that need the source format; Pcm16 is the playback representation.
/// </summary>
public sealed class LoadedSound
{
    private const int OutputSampleRate = 44100;

    internal LoadedSound(
        string path,
        string? originalFileName,
        byte[] sourceBytes,
        WaveFormat format,
        double durationSeconds,
        byte[]? pcm16 = null,
        WaveFormat? playbackFormat = null)
    {
        SourcePath = path;
        OriginalFileName = originalFileName;
        SourceBytes = sourceBytes;
        Format = format;
        DurationSeconds = durationSeconds;
        Pcm16 = pcm16;
        PlaybackFormat = playbackFormat;
    }

    public string SourcePath { get; }

    public string? OriginalFileName { get; }

    public string DisplayName => string.IsNullOrWhiteSpace(OriginalFileName)
        ? Path.GetFileName(SourcePath)
        : OriginalFileName;

    /// <summary>Original encoded bytes. The old WavBytes name is retained as an alias.</summary>
    public byte[] SourceBytes { get; }

    // Kept for callers compiled against 1.2.1. For non-WAV files this contains the
    // original encoded bytes, not a misleading WAV container.
    public byte[] WavBytes => SourceBytes;

    public WaveFormat Format { get; }

    public double DurationSeconds { get; }

    /// <summary>PCM decoded once at import/load time to 44.1 kHz, mono, 16-bit.</summary>
    public byte[]? Pcm16 { get; }

    public WaveFormat? PlaybackFormat { get; }

    /// <summary>
    /// Opens a reader for fallback/test use. WAV uses the retained memory bytes; other
    /// formats use the copied source file, whose extension must match its contents.
    /// </summary>
    public WaveStream OpenReader()
    {
        if (SourcePath.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
            SourcePath.EndsWith(".wave", StringComparison.OrdinalIgnoreCase))
        {
            return new WaveFileReader(new MemoryStream(SourceBytes, writable: false));
        }

        return new AudioFileReader(SourcePath);
    }
}

/// <summary>
/// Holds default and custom sounds in memory. Custom files are copied into the per-user
/// Sounds folder by the UI; this class never reads the original user-selected path after
/// a successful import. WAV, MP3, WMA, M4A/AAC, AIFF and other codecs supported by
/// Windows Media Foundation are decoded once at import time.
/// </summary>
public sealed class SoundLibrary
{
    private const int MaxFileBytes = 30 * 1024 * 1024;
    private const int OutputSampleRate = 44100;

    private readonly Dictionary<SoundId, LoadedSound> _defaults = new();
    private readonly Dictionary<SoundId, LoadedSound> _custom = new();
    private readonly Dictionary<SoundId, string> _errors = new();
    private readonly Dictionary<string, LoadedSound> _customProfiles = new();
    private readonly Dictionary<string, string> _profileErrors = new();
    private readonly string? _soundsDirectoryOverride;

    public SoundLibrary(string? soundsDirectory = null)
    {
        _soundsDirectoryOverride = soundsDirectory;
    }

    public bool LoadDefaults(string directory)
    {
        bool ok = true;
        foreach (SoundId id in Enum.GetValues<SoundId>())
        {
            string file = DefaultFileName(id);
            string path = Path.Combine(directory, file);
            if (TryLoad(path, out var loaded, out string? error) && loaded is not null)
            {
                _defaults[id] = loaded;
                _errors.Remove(id);
            }
            else
            {
                _defaults.Remove(id);
                _errors[id] = error ?? "فایل صوتی پیش‌فرض پیدا نشد.";
                ok = false;
            }
        }

        return ok;
    }

    public static string DefaultFileName(SoundId id) => id switch
    {
        SoundId.Persian => "FA.wav",
        SoundId.English => "EN.wav",
        SoundId.Default3 => "Default3.wav",
        SoundId.Default4 => "Default4.wav",
        _ => id + ".wav"
    };

    public IReadOnlyList<SoundId> DefaultSoundIds =>
        Enum.GetValues<SoundId>().Where(id => _defaults.ContainsKey(id)).ToArray();

    public bool TryLoadCustom(LanguageProfile profile, string sourcePath, out string savedFile)
    {
        savedFile = "";
        if (profile is null || string.IsNullOrWhiteSpace(profile.Id))
        {
            _profileErrors[""] = "یکشناسهٔ زبان معتبر نیست.";
            return false;
        }

        if (!File.Exists(sourcePath))
        {
            _profileErrors[profile.Id] = "فایل انتخاب‌شده وجود ندارد.";
            return false;
        }

        if (!TryLoad(sourcePath, out var loaded, out string? error) || loaded is null)
        {
            _profileErrors[profile.Id] = error ?? "فایل صوتی معتبر نیست.";
            return false;
        }

        string? previousName = profile.CustomFile;
        try
        {
            string safeId = string.Concat(profile.Id.Where(char.IsLetterOrDigit));
            if (safeId.Length == 0) safeId = "profile";
            string extension = GetSafeExtension(sourcePath);

            // Preserve a custom name when the format is unchanged, but never copy an
            // MP3/WMA/M4A payload into a .wav name. The extension is part of import
            // correctness because AudioFileReader uses it to choose its decoder.
            string? oldName = SanitizeProfileFile(previousName ?? "");
            string targetName = oldName is not null &&
                                string.Equals(Path.GetExtension(oldName), extension, StringComparison.OrdinalIgnoreCase)
                ? oldName
                : $"custom-{safeId}{extension}";

            string target = Path.Combine(SoundsDirectory(), targetName);
            CopyImport(sourcePath, target);

            _customProfiles[profile.Id] = new LoadedSound(
                Path.GetFullPath(target),
                Path.GetFileName(sourcePath),
                loaded.SourceBytes,
                loaded.Format,
                loaded.DurationSeconds,
                loaded.Pcm16,
                loaded.PlaybackFormat);

            if (oldName is not null &&
                !string.Equals(oldName, targetName, StringComparison.OrdinalIgnoreCase))
                DeleteFileSafely(Path.Combine(SoundsDirectory(), oldName));

            profile.CustomFile = targetName;
            _profileErrors.Remove(profile.Id);
            savedFile = targetName;
            return true;
        }
        catch (Exception ex)
        {
            _profileErrors[profile.Id] = "کپی فایل شخصی ناموفق بود: " + ex.Message;
            return false;
        }
    }

    public void ClearCustom(LanguageProfile profile)
    {
        if (profile is null)
            return;

        string? loadedPath = _customProfiles.TryGetValue(profile.Id, out var custom)
            ? custom.SourcePath
            : null;
        _customProfiles.Remove(profile.Id);
        _profileErrors.Remove(profile.Id);

        string? customName = SanitizeProfileFile(profile.CustomFile ?? "");
        if (customName is not null)
            DeleteFileSafely(Path.Combine(SoundsDirectory(), customName));

        if (loadedPath is not null)
            DeleteFileSafely(loadedPath);

        profile.CustomFile = null;
    }

    public LoadedSound? ResolveProfile(LanguageProfile profile)
    {
        if (profile is null)
            return null;

        if (_customProfiles.TryGetValue(profile.Id, out var custom))
            return custom;

        return profile.DefaultSoundId is SoundId id && _defaults.TryGetValue(id, out var defaultSound)
            ? defaultSound
            : null;
    }

    public bool HasCustom(LanguageProfile profile) => profile is not null && _customProfiles.ContainsKey(profile.Id);

    public string? GetProfileError(LanguageProfile profile) => profile is null ? null : _profileErrors.GetValueOrDefault(profile.Id);

    private static string? SanitizeProfileFile(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255)
            return null;
        if (name is "." or ".." || Path.IsPathRooted(name))
            return null;
        if (name.Any(c => c == '\\' || c == '/'))
            return null;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return null;
        return name;
    }

    public bool TryLoadCustom(SoundId id, string sourcePath)
    {
        if (!File.Exists(sourcePath))
        {
            _errors[id] = "فایل انتخاب‌شده وجود ندارد.";
            return false;
        }

        if (!TryLoad(sourcePath, out var loaded, out string? error) || loaded is null)
        {
            _errors[id] = error ?? "فایل صوتی معتبر نیست.";
            return false;
        }

        string? previousPath = _custom.TryGetValue(id, out var previous) ? previous.SourcePath : null;
        try
        {
            string extension = GetSafeExtension(sourcePath);
            string targetName = $"custom-{(id == SoundId.Persian ? "fa" : "en")}{extension}";
            string target = Path.Combine(SoundsDirectory(), targetName);
            CopyImport(sourcePath, target);

            _custom[id] = new LoadedSound(
                Path.GetFullPath(target),
                Path.GetFileName(sourcePath),
                loaded.SourceBytes,
                loaded.Format,
                loaded.DurationSeconds,
                loaded.Pcm16,
                loaded.PlaybackFormat);

            if (previousPath is not null &&
                !string.Equals(Path.GetFullPath(previousPath), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                DeleteFileSafely(previousPath);

            _errors.Remove(id);
            return true;
        }
        catch (Exception ex)
        {
            _errors[id] = "کپی فایل شخصی ناموفق بود: " + ex.Message;
            return false;
        }
    }

    public void ClearCustom(SoundId id)
    {
        string? loadedPath = _custom.TryGetValue(id, out var custom) ? custom.SourcePath : null;
        _custom.Remove(id);
        _errors.Remove(id);

        if (loadedPath is not null)
            DeleteFileSafely(loadedPath);

        // Also clean the original 1.2.x WAV names and files left by a format change.
        string stem = id == SoundId.Persian ? "custom-fa" : "custom-en";
        foreach (string extension in SupportedExtensions)
            DeleteFileSafely(Path.Combine(SoundsDirectory(), stem + extension));
    }

    public LoadedSound? Resolve(SoundId id)
    {
        if (_custom.TryGetValue(id, out var custom))
            return custom;

        return _defaults.TryGetValue(id, out var defaultSound) ? defaultSound : null;
    }

    public bool HasCustom(SoundId id) => _custom.ContainsKey(id);

    public string? GetError(SoundId id) => _errors.GetValueOrDefault(id);

    public IReadOnlyDictionary<SoundId, string> Errors => _errors;

    private static readonly string[] SupportedExtensions =
    {
        ".wav", ".wave", ".mp3", ".mp2", ".wma", ".m4a", ".m4b", ".mp4", ".aac",
        ".aif", ".aiff", ".flac", ".ogg", ".opus", ".audio"
    };

    private string SoundsDirectory()
    {
        string root = _soundsDirectoryOverride ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Pezhvak",
            "Sounds");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string GetSafeExtension(string sourcePath)
    {
        string extension = Path.GetExtension(sourcePath);
        if (string.IsNullOrWhiteSpace(extension) || extension.Length < 2 || extension.Length > 12 ||
            extension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            extension.Skip(1).Any(c => !char.IsLetterOrDigit(c)))
            return ".audio";

        return extension.ToLowerInvariant();
    }

    private static void CopyImport(string sourcePath, string target)
    {
        string sourceFull = Path.GetFullPath(sourcePath);
        string targetFull = Path.GetFullPath(target);
        if (!string.Equals(sourceFull, targetFull, StringComparison.OrdinalIgnoreCase))
            File.Copy(sourceFull, targetFull, overwrite: true);
    }

    private static void DeleteFileSafely(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Cleanup is best effort; the in-memory custom sound is already removed.
        }
    }

    private static (byte[]? Pcm16, WaveFormat? PlaybackFormat, WaveFormat? SourceFormat, double DurationSeconds)
        DecodeToPlaybackPcm(string path)
    {
        using var reader = new AudioFileReader(path);
        WaveFormat sourceFormat = reader.WaveFormat;
        if (sourceFormat.Channels is < 1 or > 2)
            throw new InvalidDataException("فایل صوتی باید mono یا استریو باشد.");
        if (sourceFormat.SampleRate <= 0)
            throw new InvalidDataException("نرخ نمونه‌برداری فایل صوتی نامعتبر است.");

        ISampleProvider input = reader;
        if (sourceFormat.Channels == 2)
            input = new StereoToMonoSampleProvider(input);

        if (sourceFormat.SampleRate != OutputSampleRate)
            input = new WdlResamplingSampleProvider(input, OutputSampleRate);

        var pcm = new SampleToWaveProvider16(input);
        using var output = new MemoryStream();
        var buffer = new byte[16384];
        int n;
        while ((n = pcm.Read(buffer, 0, buffer.Length)) > 0)
            output.Write(buffer, 0, n);

        if (output.Length == 0 || output.Length % 2 != 0)
            return (null, null, sourceFormat, 0);

        byte[] bytes = output.ToArray();
        double duration = bytes.Length / (double)(OutputSampleRate * 2);
        return (bytes, new WaveFormat(OutputSampleRate, 16, 1), sourceFormat, duration);
    }

    private static bool TryLoad(string path, out LoadedSound? loaded, out string? error)
    {
        loaded = null;
        try
        {
            if (!File.Exists(path))
            {
                error = $"فایل پیدا نشد: {Path.GetFileName(path)}";
                return false;
            }

            long length = new FileInfo(path).Length;
            if (length == 0)
            {
                error = "فایل صوتی خالی است.";
                return false;
            }

            if (length > MaxFileBytes)
            {
                error = "حجم فایل صوتی بیش از حد مجاز است.";
                return false;
            }

            byte[] bytes = File.ReadAllBytes(path);

            // AudioFileReader selects WaveFileReader for WAV and MediaFoundationReader
            // (or the appropriate NAudio reader) for other formats. A complete decode
            // here rejects corrupt/truncated files before they reach the audio thread.
            var decoded = DecodeToPlaybackPcm(path);
            if (decoded.Pcm16 is null || decoded.PlaybackFormat is null || decoded.DurationSeconds <= 0)
            {
                error = "فایل صوتی برای پخش یکپارچه تبدیل نشد یا دادهٔ خواندنی ندارد.";
                return false;
            }

            loaded = new LoadedSound(
                path,
                Path.GetFileName(path),
                bytes,
                decoded.SourceFormat ?? new WaveFormat(OutputSampleRate, 16, 1),
                decoded.DurationSeconds,
                decoded.Pcm16,
                decoded.PlaybackFormat);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = "فایل صوتی خوانده یا رمزگشایی نشد (ممکن است خراب یا codec پشتیبانی‌نشده باشد): " + ex.Message;
            return false;
        }
    }
}
