namespace Pezhvak.Core.Models;

public sealed class ShortcutSound
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Shortcut { get; set; } = "";
    public bool Enabled { get; set; }
    public LanguageProfile Sound { get; set; } = new() { DefaultSoundId = SoundId.Default3 };

    public static List<ShortcutSound> Defaults() =>
    [
        new() { Name = "کپی", Shortcut = "Ctrl+C", Sound = new() { DefaultSoundId = SoundId.Copy } },
        new() { Name = "جایگذاری (پیست)", Shortcut = "Ctrl+V", Sound = new() { DefaultSoundId = SoundId.Paste } }
    ];
}
