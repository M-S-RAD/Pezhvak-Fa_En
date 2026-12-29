using Microsoft.Win32;
using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Application = System.Windows.Application;

namespace Pezhvak.App;

internal static class Appearance
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    private static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception) { return false; }
    }

    private static bool? _dark;
    internal static void Apply(Window window, string choice)
    {
        bool dark = choice == "Dark" || (choice == "Auto" && SystemDark());
        if (_dark != dark)
        {
            string file = dark ? "Dark" : "Light";
            Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
            {
                Source = new Uri($"/Pezhvak;component/Themes/{file}.xaml", UriKind.Relative)
            };
            _dark = dark;
        }
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        int flag = dark ? 1 : 0;
        if (DwmSetWindowAttribute(handle, 20, ref flag, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref flag, sizeof(int));
    }
}
