using System.Text;

namespace MoneyOverlay.Core.Logging;

public sealed class FileLogger : IAppLogger
{
    public const long DefaultMaxBytes = 2L * 1024 * 1024;
    public const int DefaultMaxBackups = 2;

    private readonly object _sync = new();
    private readonly long _maxBytes;
    private readonly int _maxBackups;

    public string LogFilePath { get; }

    public FileLogger(
        string? logFilePath = null,
        long maxBytes = DefaultMaxBytes,
        int maxBackups = DefaultMaxBackups)
    {
        LogFilePath = string.IsNullOrWhiteSpace(logFilePath)
            ? GetDefaultLogPath()
            : Path.GetFullPath(logFilePath);
        _maxBytes = Math.Max(64 * 1024, maxBytes);
        _maxBackups = Math.Clamp(maxBackups, 1, 10);
    }

    public static string GetDefaultLogPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MoneyOverlay", "logs", "app.log");
    }

    public void Debug(string message) => WriteEntry("DBG", message, null);
    public void Info(string message) => WriteEntry("INF", message, null);
    public void Warn(string message) => WriteEntry("WRN", message, null);
    public void Error(string message, Exception? exception = null) => WriteEntry("ERR", message, exception);

    private void WriteEntry(string level, string message, Exception? exception)
    {
        var sb = new StringBuilder(160);
        sb.Append(DateTime.UtcNow.ToString("O"));
        sb.Append(" [").Append(level).Append("] ");
        sb.Append(message);

        if (exception is not null)
        {
            sb.Append(" | ");
            sb.Append(exception.GetType().Name);
            sb.Append(": ");
            sb.Append(exception.Message);
            if (!string.IsNullOrWhiteSpace(exception.StackTrace))
            {
                sb.AppendLine();
                sb.Append(exception.StackTrace);
            }
        }

        var line = sb.ToString() + Environment.NewLine;

        lock (_sync)
        {
            try
            {
                var directory = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                RotateIfNeededLocked();
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"FileLogger write failed: {ex.Message}");
            }
        }
    }

    private void RotateIfNeededLocked()
    {
        var info = new FileInfo(LogFilePath);
        if (!info.Exists || info.Length < _maxBytes)
        {
            return;
        }

        for (var i = _maxBackups; i >= 1; i--)
        {
            var src = i == 1 ? LogFilePath : $"{LogFilePath}.{i - 1}";
            var dst = $"{LogFilePath}.{i}";

            if (!File.Exists(src))
            {
                continue;
            }

            if (i == _maxBackups && File.Exists(dst))
            {
                File.Delete(dst);
            }

            File.Move(src, dst, overwrite: true);
        }
    }
}
