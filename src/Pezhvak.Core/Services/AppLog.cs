namespace Pezhvak.Core.Services;

/// <summary>Small rolling log. No keystrokes, window titles or typed content are written.</summary>
public sealed class AppLog
{
    private const long MaxFileBytes = 512 * 1024;
    private const int MaxFiles = 5;

    private readonly object _gate = new();
    private readonly string _directory;
    private readonly string _todayFile;

    public AppLog(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(_directory);
        _todayFile = Path.Combine(_directory, $"pezhvak-{DateTime.Now:yyyyMMdd}.log");
        PruneOldFiles();
    }

    public string FilePath => _todayFile;

    public void Info(string message) => Write("INFO", message);

    public void Warning(string message) => Write("WARN", message);

    public void Error(string message) => Write("ERROR", message);

    private void Write(string level, string message)
    {
        lock (_gate)
        {
            try
            {
                var info = new FileInfo(_todayFile);
                if (info.Exists && info.Length > MaxFileBytes)
                {
                    for (int i = 1; i <= MaxFiles; i++)
                    {
                        string oldPath = $"{_todayFile}.{i}";
                        if (File.Exists(oldPath))
                            File.Delete(oldPath);
                    }

                    File.Move(_todayFile, _todayFile + ".1");
                }

                File.AppendAllText(
                    _todayFile,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
            catch
            {
                // Logging must never take the application down.
            }
        }
    }

    private void PruneOldFiles()
    {
        try
        {
            var files = Directory.GetFiles(_directory, "pezhvak-*.log")
                .OrderByDescending(f => f)
                .Skip(MaxFiles)
                .ToList();

            foreach (var file in files)
                File.Delete(file);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}