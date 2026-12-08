using System.Text;

namespace Notchify.Core.Diagnostics;

/// <summary>Minimal thread-safe file logger with size-based rollover.</summary>
public static class Log
{
    private const long MaxBytes = 1_000_000;
    private static readonly object Gate = new();
    private static string? _path;

    public static string? FilePath => _path;

    public static void Initialize(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            _path = Path.Combine(directory, "notchify.log");
            if (File.Exists(_path) && new FileInfo(_path).Length > MaxBytes)
            {
                var old = Path.Combine(directory, "notchify.old.log");
                File.Copy(_path, old, overwrite: true);
                File.WriteAllText(_path, string.Empty);
            }
        }
        catch
        {
            _path = null; // Logging must never crash the app.
        }
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        var line = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(" [").Append(level).Append("] ")
            .Append(message);
        if (ex is not null) line.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).AppendLine().Append(ex.StackTrace);
        line.AppendLine();

        System.Diagnostics.Debug.Write(line.ToString());
        if (_path is null) return;
        lock (Gate)
        {
            try { File.AppendAllText(_path, line.ToString()); }
            catch { /* ignore */ }
        }
    }
}
