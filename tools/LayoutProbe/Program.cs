using System.Diagnostics;
using Pezhvak.Core.Models;
using Pezhvak.Core.Services;

namespace Pezhvak.Probe;

internal static class Program
{
    private static int Main(string[] args)
    {
        int seconds = 30;
        if (args.Contains("--seconds") && args.Length > 1 && int.TryParse(args[1], out int parsed))
            seconds = Math.Max(1, parsed);

        string root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PezhvakProbe");
        Directory.CreateDirectory(root);
        var log = new AppLog(Path.Combine(root, "Logs"));

        var layouts = new KeyboardLayoutService(250);
        var catalog = LayoutCatalog.DiscoverAll();
        var names = catalog.ToDictionary(info => info.Hkl, info => info.DisplayName);

        uint last = layouts.CurrentHkl();

        layouts.Changed += (_, e) =>
        {
            last = e.Hkl;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] CHANGED 0x{e.Hkl:X8}  {e.DisplayName}");
            log.Info($"CHANGED 0x{e.Hkl:X8} {e.DisplayName}");
        };

        layouts.Start();

        Console.WriteLine("Layout probe running. Use Alt+Shift or Win+Space to switch layouts. Press Ctrl+C to stop.");
        Console.WriteLine($"Installed layouts: {catalog.Count}");
        foreach (var info in catalog)
            Console.WriteLine($"  0x{info.Hkl:X8}  LCID={info.Lcid:X4}  {info.DisplayName}");

        Console.WriteLine($"Initial: 0x{last:X8} {names.GetValueOrDefault(last, LayoutCatalog.GetDisplayName(last))}");

        var sw = Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(250);
            uint current = layouts.CurrentHkl();
            if (current != last)
            {
                // The timer event should normally handle this; print as a cross-check.
                last = current;
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] POLL   0x{current:X8}  {names.GetValueOrDefault(current, LayoutCatalog.GetDisplayName(current))}");
            }
        }

        layouts.Dispose();
        uint final = layouts.CurrentHkl();
        Console.WriteLine($"Final: 0x{final:X8} {LayoutCatalog.GetDisplayName(final)}");
        log.Info($"Final 0x{final:X8}");
        Console.WriteLine($"Log: {log.FilePath}");
        return 0;
    }
}