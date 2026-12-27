namespace Pezhvak.Core.Models;

/// <summary>
/// A user-visible language/profile. A profile may contain several Windows keyboard
/// layouts (for example US/UK English) and has one default sound plus an optional
/// custom audio file. The id is stable and is used as the custom-sound file key.
/// </summary>
public sealed class LanguageProfile
{
    public string Id { get; set; } = "";

    public string DisplayName { get; set; } = "";

    public List<uint> Layouts { get; set; } = new();

    public SoundId? DefaultSoundId { get; set; }

    public string? CustomFile { get; set; }

    public bool HasSound => DefaultSoundId is not null || !string.IsNullOrWhiteSpace(CustomFile);
}
