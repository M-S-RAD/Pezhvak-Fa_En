namespace Pezhvak.Core.Models;

public static class SoundCatalog
{
    public static string DisplayName(SoundId id) => id switch
    {
        SoundId.Persian => "فارسی",
        SoundId.English => "انگلیسی",
        SoundId.Default3 => "پیش‌فرض ۳",
        SoundId.Default4 => "پیش‌فرض ۴",
        SoundId.Correct => "اصلاح موفق · دو نت",
        SoundId.Copy => "کپی · دو ضربه",
        SoundId.Paste => "جایگذاری · فرود",
        SoundId.Drop => "قطره",
        SoundId.Crystal => "بلور",
        SoundId.Breeze => "نسیم",
        SoundId.Orbit => "مدار",
        SoundId.Wood => "چوب",
        SoundId.Spark => "جرقه",
        _ => id.ToString()
    };
}