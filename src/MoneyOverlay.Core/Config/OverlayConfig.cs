using MoneyOverlay.Core.Alerts;
using MoneyOverlay.Core.Assets;

namespace MoneyOverlay.Core.Config;

public enum OverlayLayoutMode
{
    DynamicPill,
    Grid,
    Vertical,
    Horizontal
}

public enum OverlayTheme
{
    Obsidian,
    Oled,
    Cyber,
    Emerald,
    Ghost
}

public sealed class VolatilityWindowConfig
{
    public bool Enabled { get; set; } = true;
    public decimal ThresholdPercent { get; set; } = 3.0m;
}

public sealed class VolatilityConfig
{
    public bool Enabled { get; set; } = true;
    public List<string> MonitoredAssetIds { get; set; } = ["BTC", "PEPE", "ETH", "SOL", "NDX", "NQ"];
    public bool AlertOnDipBuy { get; set; } = true;
    public bool AlertOnPumpSell { get; set; } = true;
    public int CooldownMinutes { get; set; } = 15;
    public VolatilityWindowConfig Window15m { get; set; } = new() { Enabled = true, ThresholdPercent = 2.0m };
    public VolatilityWindowConfig Window1h { get; set; } = new() { Enabled = true, ThresholdPercent = 3.5m };
    public VolatilityWindowConfig Window4h { get; set; } = new() { Enabled = true, ThresholdPercent = 5.0m };
    public VolatilityWindowConfig Window24h { get; set; } = new() { Enabled = true, ThresholdPercent = 8.0m };
}

public sealed class OverlayConfig
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public OverlayLayoutMode LayoutMode { get; set; } = OverlayLayoutMode.DynamicPill;
    public OverlayTheme Theme { get; set; } = OverlayTheme.Obsidian;
    public List<string> EnabledAssetIds { get; set; } = ["BTC", "PEPE", "ETH", "SOL", "NDX", "NQ", "MXN"];
    public List<AssetDefinition> CustomAssets { get; set; } = [];
    public PepeFormatMode PepeFormat { get; set; } = PepeFormatMode.Compact;
    public List<string> PillPinnedAssetIds { get; set; } = ["BTC", "PEPE"];
    public bool PillRotateAssets { get; set; } = true;
    public int PillRotateSeconds { get; set; } = 5;
    public bool PillExpandOnHover { get; set; } = true;
    public double Scale { get; set; } = 1.0;
    public double Opacity { get; set; } = 0.92;
    public bool MinimalistMode { get; set; }
    public bool ShowHeader { get; set; } = true;
    public bool ShowChangeBadges { get; set; } = true;
    public bool ShowIcons { get; set; } = true;
    public bool FlashOnUpdate { get; set; } = true;
    public string PositionPreset { get; set; } = "TopRight";
    public double? CustomX { get; set; }
    public double? CustomY { get; set; }
    public string? MonitorDeviceName { get; set; }
    public bool AutoFadeOnMouseHover { get; set; }
    public double HoverFadeOpacity { get; set; } = 0.14;
    public bool AutoPeekOnEdgeHover { get; set; } = false;
    public int IntervalSeconds { get; set; } = 10;
    public bool StartWithWindows { get; set; }
    public uint HideHotkeyModifiers { get; set; } = 0x0002 | 0x0001; // MOD_CONTROL | MOD_ALT
    public uint HideHotkeyVk { get; set; } = 0x48; // 'H'
    public string HideHotkeyDisplay { get; set; } = "Ctrl+Alt+H";
    public List<PriceAlarm> Alarms { get; set; } = [];
    public VolatilityConfig Volatility { get; set; } = new();
    public string AlarmSoundStyle { get; set; } = "WakeUpSiren";
    public double AlarmVolume { get; set; } = 0.85;

    public static OverlayConfig CreateDefault()
    {
        var config = new OverlayConfig();
        config.Normalize();
        return config;
    }

    public void Normalize()
    {
        SchemaVersion = CurrentSchemaVersion;

        if (!Enum.IsDefined(LayoutMode))
        {
            LayoutMode = OverlayLayoutMode.DynamicPill;
        }

        if (!Enum.IsDefined(Theme))
        {
            Theme = OverlayTheme.Obsidian;
        }

        if (!Enum.IsDefined(PepeFormat))
        {
            PepeFormat = PepeFormatMode.Compact;
        }

        CustomAssets ??= [];
        EnabledAssetIds = DeduplicateIds(EnabledAssetIds);
        if (EnabledAssetIds.Count == 0)
        {
            EnabledAssetIds = AssetCatalog.GetDefaultEnabledIds().ToList();
        }

        PillPinnedAssetIds = DeduplicateIds(PillPinnedAssetIds);
        PillRotateSeconds = Math.Clamp(PillRotateSeconds, 2, 120);
        Scale = double.IsFinite(Scale) ? Math.Clamp(Scale, 0.5, 2.5) : 1.0;
        Opacity = double.IsFinite(Opacity) ? Math.Clamp(Opacity, 0.2, 1.0) : 0.92;
        HoverFadeOpacity = double.IsFinite(HoverFadeOpacity) ? Math.Clamp(HoverFadeOpacity, 0.05, 0.9) : 0.14;
        IntervalSeconds = Math.Clamp(IntervalSeconds, 2, 300);
        AlarmVolume = double.IsFinite(AlarmVolume) ? Math.Clamp(AlarmVolume, 0.0, 1.0) : 0.85;

        if (string.IsNullOrWhiteSpace(PositionPreset))
        {
            PositionPreset = "TopRight";
        }

        if (string.IsNullOrWhiteSpace(AlarmSoundStyle))
        {
            AlarmSoundStyle = "WakeUpSiren";
        }

        if (HideHotkeyVk == 0)
        {
            HideHotkeyModifiers = 0x0002 | 0x0001;
            HideHotkeyVk = 0x48;
            HideHotkeyDisplay = "Ctrl+Alt+H";
        }
        else if (string.IsNullOrWhiteSpace(HideHotkeyDisplay))
        {
            HideHotkeyDisplay = "Ctrl+Alt+H";
        }

        Alarms ??= [];
        foreach (var alarm in Alarms)
        {
            if (string.IsNullOrWhiteSpace(alarm.Id))
            {
                alarm.Id = Guid.NewGuid().ToString("N");
            }

            alarm.AssetId = string.IsNullOrWhiteSpace(alarm.AssetId)
                ? "BTC"
                : alarm.AssetId.Trim().ToUpperInvariant();
        }

        Volatility ??= new VolatilityConfig();
        Volatility.MonitoredAssetIds = DeduplicateIds(Volatility.MonitoredAssetIds);
        Volatility.CooldownMinutes = Math.Clamp(Volatility.CooldownMinutes, 1, 1440);
        Volatility.Window15m = NormalizeWindow(Volatility.Window15m, 2.0m);
        Volatility.Window1h = NormalizeWindow(Volatility.Window1h, 3.5m);
        Volatility.Window4h = NormalizeWindow(Volatility.Window4h, 5.0m);
        Volatility.Window24h = NormalizeWindow(Volatility.Window24h, 8.0m);
    }

    private static VolatilityWindowConfig NormalizeWindow(VolatilityWindowConfig? window, decimal defaultThreshold)
    {
        window ??= new VolatilityWindowConfig { Enabled = true, ThresholdPercent = defaultThreshold };
        window.ThresholdPercent = Math.Clamp(window.ThresholdPercent, 0.1m, 100m);
        return window;
    }

    private static List<string> DeduplicateIds(List<string>? ids)
    {
        var result = new List<string>();
        if (ids is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in ids)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var normalized = raw.Trim().ToUpperInvariant();
            if (seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }
}
