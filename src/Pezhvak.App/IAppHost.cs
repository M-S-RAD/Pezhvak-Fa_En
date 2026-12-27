using Pezhvak.Core.Models;
using Pezhvak.Core.Services;

namespace Pezhvak.App;

public interface IAppHost
{
    AppSettings Settings { get; }

    SoundLibrary Sounds { get; }

    AudioEngine Audio { get; }

    KeyboardLayoutService Layouts { get; }

    AppLog Log { get; }

    void SaveSettings();

    void ShowToast(string message, bool isError = false);

    void RefreshHome();

    void SetLanguageDetectionEnabled(bool enabled);

    // Kept for callers of the 1.2.1 API; it now controls language detection only.
    void SetAudioEnabled(bool enabled);

    bool SetTypingDetectionEnabled(bool enabled);

    void ExitApp();
}