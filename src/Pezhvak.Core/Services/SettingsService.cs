using System.Text.Json;

namespace Pezhvak.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public SettingsService(string rootDirectory, AppLog log)
    {
        RootDirectory = rootDirectory;
        Log = log;
        SettingsPath = Path.Combine(rootDirectory, "settings.json");
    }

    public string RootDirectory { get; }

    public string SettingsPath { get; }

    public AppLog Log { get; }

    public AppSettings Current { get; private set; } = new();

    public bool LoadedFromDisk { get; private set; }

    public AppSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            Current = new AppSettings();
            LoadedFromDisk = false;
            return Current;
        }

        try
        {
            string json = File.ReadAllText(SettingsPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is null)
                throw new InvalidDataException("JSON payload was empty.");

            // 1.2.1 used AudioEnabled as a master mute and did not persist a typing
            // flag. Preserve that old muted state during the one-time migration;
            // fresh installs still use AppSettings' enabled-by-default initializers.
            using (var document = JsonDocument.Parse(json))
            {
                // A pre-2.0 file without a login preference is not a new installation.
                if (!document.RootElement.EnumerateObject().Any(p => string.Equals(p.Name,
                        nameof(AppSettings.StartOnLogin), StringComparison.OrdinalIgnoreCase)))
                    loaded.StartOnLogin = false;
                bool hasTypingSetting = document.RootElement.EnumerateObject().Any(
                    property => string.Equals(property.Name, nameof(AppSettings.TypingDetectionEnabled), StringComparison.OrdinalIgnoreCase));
                // Upgrade the old factory binding once; retain manually chosen combinations.
                if (!document.RootElement.TryGetProperty(nameof(AppSettings.ShortcutSounds), out _) &&
                    loaded.CorrectionShortcut == "Ctrl+Alt+Space") loaded.CorrectionShortcut = AppSettings.DefaultShortcut;
                if (!hasTypingSetting)
                    loaded.TypingDetectionEnabled = loaded.AudioEnabled;
            }

            loaded.Normalize();
            LanguageProfileCatalog.Initialize(loaded);
            Current = loaded;
            LoadedFromDisk = true;
            return Current;
        }
        catch (Exception ex)
        {
            // Corrupt or partially written settings: fall back to defaults and keep a backup.
            try
            {
                string backup = SettingsPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                File.Copy(SettingsPath, backup, overwrite: true);
                Log.Warning($"Settings were unreadable; a backup was written to {backup}. {ex.Message}");
            }
            catch
            {
                // Best effort only.
            }

            Current = new AppSettings { StartOnLogin = false };
            LanguageProfileCatalog.Initialize(Current);
            LoadedFromDisk = false;
            return Current;
        }
    }

    public void Save(AppSettings settings)
    {
        settings.Normalize();
        try
        {
            Directory.CreateDirectory(RootDirectory);
            string json = JsonSerializer.Serialize(settings, JsonOptions);
            string temp = SettingsPath + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, SettingsPath, overwrite: true);
            LoadedFromDisk = true;
        }
        catch (Exception ex)
        {
            Log.Error("Could not save settings: " + ex.Message);
            throw;
        }
    }
}