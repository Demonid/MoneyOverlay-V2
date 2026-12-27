using System.Text.Json;
using System.Text.Json.Serialization;
using MoneyOverlay.Core.Logging;

namespace MoneyOverlay.Core.Config;

public sealed class AtomicConfigStore
{
    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly object _sync = new();
    private readonly IAppLogger _logger;

    public string FilePath { get; }
    public string BackupFilePath => $"{FilePath}.bak";

    public AtomicConfigStore(string? filePath = null, IAppLogger? logger = null)
    {
        FilePath = string.IsNullOrWhiteSpace(filePath)
            ? GetDefaultConfigPath()
            : Path.GetFullPath(filePath);
        _logger = logger ?? NullLogger.Instance;
    }

    public static string GetDefaultConfigPath()
    {
        var baseDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(baseDir, "portable.mode")))
        {
            return Path.Combine(baseDir, "config.json");
        }

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "MoneyOverlay", "config.json");
    }

    public static OverlayConfig Normalize(OverlayConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Normalize();
        return config;
    }

    public OverlayConfig Load()
    {
        lock (_sync)
        {
            if (TryReadFile(FilePath, out var primary))
            {
                return Normalize(primary);
            }

            if (File.Exists(BackupFilePath))
            {
                _logger.Warn($"Falling back to backup config: {BackupFilePath}");
                if (TryReadFile(BackupFilePath, out var backup))
                {
                    return Normalize(backup);
                }
            }

            _logger.Info("Returning default normalized OverlayConfig.");
            return OverlayConfig.CreateDefault();
        }
    }

    public void Save(OverlayConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        lock (_sync)
        {
            Normalize(config);

            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var tmpPath = $"{FilePath}.{Guid.NewGuid():N}.tmp";
            try
            {
                var jsonBytes = JsonSerializer.SerializeToUtf8Bytes(config, SerializerOptions);
                using (var stream = new FileStream(
                    tmpPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    bufferSize: 4096,
                    FileOptions.WriteThrough))
                {
                    stream.Write(jsonBytes);
                    stream.Flush(flushToDisk: true);
                }

                if (File.Exists(FilePath))
                {
                    File.Replace(tmpPath, FilePath, BackupFilePath, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(tmpPath, FilePath, overwrite: true);
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to atomically save config to {FilePath}", ex);
                TryDeleteTempFile(tmpPath);
                throw;
            }
        }
    }

    private bool TryReadFile(string path, out OverlayConfig config)
    {
        config = null!;
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(path);
            var parsed = JsonSerializer.Deserialize<OverlayConfig>(json, SerializerOptions);
            if (parsed is null)
            {
                _logger.Warn($"Config file deserialized to null: {path}");
                return false;
            }

            config = parsed;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.Error($"Failed to load config file {path}", ex);
            return false;
        }
    }

    private void TryDeleteTempFile(string tmpPath)
    {
        try
        {
            if (File.Exists(tmpPath))
            {
                File.Delete(tmpPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.Warn($"Failed to delete temporary config file {tmpPath}: {ex.Message}");
        }
    }
}
