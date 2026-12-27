namespace Pezhvak.Core.Services;

public static class LayoutDefaults
{
    /// <summary>
    /// Sensible first-run defaults: Persian layouts by language ID, and the two most common
    /// English layouts. The user can add or change any installed layout in the UI.
    /// </summary>
    public static void Assign(AppSettings settings)
    {
        settings.PersianLayouts.Clear();
        settings.EnglishLayouts.Clear();

        foreach (var info in LayoutCatalog.DiscoverAll())
        {
            if (info.Lcid == 0x0429)
                settings.PersianLayouts.Add(info.Hkl);
            else if (info.Lcid == 0x0409 || info.Lcid == 0x0809)
                settings.EnglishLayouts.Add(info.Hkl);
        }

        settings.Normalize();
    }
}