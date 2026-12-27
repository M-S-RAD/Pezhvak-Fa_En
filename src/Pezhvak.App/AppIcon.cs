using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Pezhvak.App;

/// <summary>
/// Creates icons from the same ICO embedded as the application's ApplicationIcon.
/// The tray gets a small, purpose-built 16 px icon; the WPF window gets a 32 px
/// bitmap. If the external asset is absent (for example in a single-file publish),
/// the icon is extracted from the running executable instead of becoming generic.
/// </summary>
internal static class AppIcon
{
    public static Icon LoadTrayIcon()
    {
        Icon? source = null;
        try
        {
            source = LoadSourceIcon();
            if (source is not null)
                return new Icon(source, 16, 16);
        }
        catch
        {
            // Fall through to the Windows application icon; Never leave NotifyIcon
            // without a usable icon because an optional asset was not copied.
        }
        finally
        {
            source?.Dispose();
        }

        return (Icon)SystemIcons.Application.Clone();
    }

    public static ImageSource? LoadWindowIcon()
    {
        Icon? source = null;
        Icon? sized = null;
        try
        {
            source = LoadSourceIcon();
            if (source is null)
                return null;

            sized = new Icon(source, 32, 32);
            return Imaging.CreateBitmapSourceFromHIcon(
                sized.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
        }
        catch
        {
            // MainWindow.xaml retains its packaged PNG as a safe fallback.
            return null;
        }
        finally
        {
            sized?.Dispose();
            source?.Dispose();
        }
    }

    private static Icon? LoadSourceIcon()
    {
        string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "pezhvak.ico");
        if (File.Exists(iconPath))
        {
            try
            {
                return new Icon(iconPath);
            }
            catch
            {
                // Try the executable's embedded icon below.
            }
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) && File.Exists(processPath))
        {
            try
            {
                return Icon.ExtractAssociatedIcon(processPath);
            }
            catch
            {
                // The caller supplies the system fallback.
            }
        }

        return null;
    }
}
