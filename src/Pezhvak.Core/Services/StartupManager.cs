using System.Runtime.InteropServices;

namespace Pezhvak.Core.Services;

/// <summary>Per-user startup shortcut (no administrator rights required).</summary>
public static class StartupManager
{
    public static string ShortcutPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Startup),
        "Pezhvak.lnk");

    public static bool IsEnabled() => File.Exists(ShortcutPath);

    public static void Enable()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ShortcutPath)!);

        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null)
            throw new InvalidOperationException("WScript.Shell is not available.");

        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic shortcut = shell.CreateShortcut(ShortcutPath);

        string exe = Environment.ProcessPath
                      ?? Path.Combine(AppContext.BaseDirectory, "Pezhvak.exe");

        shortcut.TargetPath = exe;
        shortcut.Arguments = "--startup";
        shortcut.WorkingDirectory = AppContext.BaseDirectory;
        shortcut.IconLocation = $"{exe},0";
        shortcut.Description = "پژواک";
        shortcut.Save();
    }

    public static void Disable()
    {
        try
        {
            if (File.Exists(ShortcutPath))
                File.Delete(ShortcutPath);
        }
        catch
        {
            // Ignore; the setting is still persisted.
        }
    }
}