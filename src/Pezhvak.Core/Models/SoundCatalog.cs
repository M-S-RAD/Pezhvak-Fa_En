namespace Pezhvak.Core.Models;

public static class SoundCatalog
{
    public static string DisplayName(SoundId id) => id switch
    {
        SoundId.Persian => "فارسی",
        SoundId.English => "انگلیسی",
        SoundId.Default3 => "پیش‌فرض ۳",
        SoundId.Default4 => "پیش‌فرض ۴",
        _ => id.ToString()
    };
}
