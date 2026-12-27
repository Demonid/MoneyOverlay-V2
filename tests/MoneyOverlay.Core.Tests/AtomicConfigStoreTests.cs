using MoneyOverlay.Core.Alerts;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;
using MoneyOverlay.Core.Logging;
using Xunit;

namespace MoneyOverlay.Core.Tests;

public sealed class AtomicConfigStoreTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _configPath;

    public AtomicConfigStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "MoneyOverlayTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _configPath = Path.Combine(_tempDir, "config.json");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsAllFieldsAndPreservesNegativeCoordinates()
    {
        var store = new AtomicConfigStore(_configPath, NullLogger.Instance);
        var original = new OverlayConfig
        {
            LayoutMode = OverlayLayoutMode.Grid,
            Theme = OverlayTheme.Cyber,
            PepeFormat = PepeFormatMode.Digits,
            EnabledAssetIds = ["BTC", "PEPE", "SOL"],
            PillPinnedAssetIds = ["SOL", "BTC"],
            PillRotateAssets = false,
            PillRotateSeconds = 12,
            PillExpandOnHover = false,
            Scale = 1.35,
            Opacity = 0.88,
            CustomX = -1920.5,
            CustomY = -120.25,
            MonitorDeviceName = @"\\.\DISPLAY2",
            AutoFadeOnMouseHover = true,
            HoverFadeOpacity = 0.2,
            IntervalSeconds = 15,
            AlarmSoundStyle = "FastPulse",
            AlarmVolume = 0.65,
            Alarms =
            [
                new PriceAlarm
                {
                    AssetId = "BTC",
                    Condition = AlarmCondition.Below,
                    TargetPrice = 90000m,
                    TargetDisplay = "$90,000",
                    Note = "Support zone"
                }
            ]
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(OverlayConfig.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(OverlayLayoutMode.Grid, loaded.LayoutMode);
        Assert.Equal(OverlayTheme.Cyber, loaded.Theme);
        Assert.Equal(PepeFormatMode.Digits, loaded.PepeFormat);
        Assert.Equal(["BTC", "PEPE", "SOL"], loaded.EnabledAssetIds);
        Assert.Equal(["SOL", "BTC"], loaded.PillPinnedAssetIds);
        Assert.False(loaded.PillRotateAssets);
        Assert.Equal(12, loaded.PillRotateSeconds);
        Assert.False(loaded.PillExpandOnHover);
        Assert.Equal(1.35, loaded.Scale);
        Assert.Equal(0.88, loaded.Opacity);
        Assert.Equal(-1920.5, loaded.CustomX);
        Assert.Equal(-120.25, loaded.CustomY);
        Assert.Equal(@"\\.\DISPLAY2", loaded.MonitorDeviceName);
        Assert.True(loaded.AutoFadeOnMouseHover);
        Assert.Equal(0.2, loaded.HoverFadeOpacity);
        Assert.Equal(15, loaded.IntervalSeconds);
        Assert.Equal("FastPulse", loaded.AlarmSoundStyle);
        Assert.Equal(0.65, loaded.AlarmVolume);
        Assert.Single(loaded.Alarms);
        Assert.Equal("BTC", loaded.Alarms[0].AssetId);
        Assert.Equal(90000m, loaded.Alarms[0].TargetPrice);
        Assert.Equal("Support zone", loaded.Alarms[0].Note);
    }

    [Fact]
    public void Load_RecoversFromBackupWhenPrimaryConfigIsCorrupted()
    {
        var logger = new CapturingLogger();
        var store = new AtomicConfigStore(_configPath, logger);

        // First save creates primary config.json.
        var first = OverlayConfig.CreateDefault();
        first.Theme = OverlayTheme.Emerald;
        first.CustomX = -640;
        first.CustomY = -200;
        store.Save(first);

        // Second save atomically replaces config.json and writes the first version to config.json.bak.
        var second = OverlayConfig.CreateDefault();
        second.Theme = OverlayTheme.Ghost;
        store.Save(second);

        Assert.True(File.Exists(store.BackupFilePath));

        // Corrupt primary config.json.
        File.WriteAllText(_configPath, "{ not valid json !!!");

        var recovered = store.Load();

        Assert.Equal(OverlayTheme.Emerald, recovered.Theme);
        Assert.Equal(-640, recovered.CustomX);
        Assert.Equal(-200, recovered.CustomY);
        Assert.Contains(logger.Entries, e => e.Contains("ERR", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, e => e.Contains("backup", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Load_ReturnsDefaultWhenBothPrimaryAndBackupAreCorrupted()
    {
        var logger = new CapturingLogger();
        var store = new AtomicConfigStore(_configPath, logger);

        File.WriteAllText(_configPath, "{broken");
        File.WriteAllText(store.BackupFilePath, "{also broken");

        var loaded = store.Load();

        Assert.Equal(OverlayConfig.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(OverlayLayoutMode.DynamicPill, loaded.LayoutMode);
        Assert.NotEmpty(loaded.EnabledAssetIds);
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValuesAndDeduplicatesIds()
    {
        var config = new OverlayConfig
        {
            SchemaVersion = 0,
            LayoutMode = (OverlayLayoutMode)999,
            Theme = (OverlayTheme)999,
            PepeFormat = (PepeFormatMode)999,
            EnabledAssetIds = [],
            PillPinnedAssetIds = ["btc", "BTC", " ", "pepe"],
            PillRotateSeconds = 1,
            Scale = 9.0,
            Opacity = 0.01,
            HoverFadeOpacity = 0.99,
            IntervalSeconds = 999,
            AlarmVolume = double.NaN,
            PositionPreset = " ",
            AlarmSoundStyle = "",
            HideHotkeyVk = 0,
            CustomX = -1500,
            CustomY = -50,
            Volatility = new VolatilityConfig
            {
                CooldownMinutes = 0,
                MonitoredAssetIds = ["eth", "ETH", "sol"],
                Window15m = new VolatilityWindowConfig { ThresholdPercent = 0m },
                Window1h = new VolatilityWindowConfig { ThresholdPercent = 250m }
            }
        };

        AtomicConfigStore.Normalize(config);

        Assert.Equal(OverlayConfig.CurrentSchemaVersion, config.SchemaVersion);
        Assert.Equal(OverlayLayoutMode.DynamicPill, config.LayoutMode);
        Assert.Equal(OverlayTheme.Obsidian, config.Theme);
        Assert.Equal(PepeFormatMode.Compact, config.PepeFormat);
        Assert.Equal(AssetCatalog.GetDefaultEnabledIds(), config.EnabledAssetIds);
        Assert.Equal(["BTC", "PEPE"], config.PillPinnedAssetIds);
        Assert.Equal(2, config.PillRotateSeconds);
        Assert.Equal(2.5, config.Scale);
        Assert.Equal(0.2, config.Opacity);
        Assert.Equal(0.9, config.HoverFadeOpacity);
        Assert.Equal(300, config.IntervalSeconds);
        Assert.Equal(0.85, config.AlarmVolume);
        Assert.Equal("TopRight", config.PositionPreset);
        Assert.Equal("WakeUpSiren", config.AlarmSoundStyle);
        Assert.Equal((uint)0x48, config.HideHotkeyVk);
        Assert.Equal(-1500, config.CustomX);
        Assert.Equal(-50, config.CustomY);
        Assert.Equal(1, config.Volatility.CooldownMinutes);
        Assert.Equal(["ETH", "SOL"], config.Volatility.MonitoredAssetIds);
        Assert.Equal(0.1m, config.Volatility.Window15m.ThresholdPercent);
        Assert.Equal(100m, config.Volatility.Window1h.ThresholdPercent);
    }

    private sealed class CapturingLogger : IAppLogger
    {
        public List<string> Entries { get; } = [];

        public void Debug(string message) => Entries.Add($"DBG {message}");
        public void Info(string message) => Entries.Add($"INF {message}");
        public void Warn(string message) => Entries.Add($"WRN {message}");
        public void Error(string message, Exception? exception = null) =>
            Entries.Add($"ERR {message} {exception?.Message}");
    }
}
