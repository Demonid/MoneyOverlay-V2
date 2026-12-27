using MoneyOverlay.Core.Alerts;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;
using MoneyOverlay.Core.MarketData;
using Xunit;

namespace MoneyOverlay.Core.Tests;

public class AlertEngineTests
{
    private static readonly IReadOnlyDictionary<string, AssetDefinition> Catalog = AssetCatalog.ToDictionary();

    [Fact]
    public void Evaluate_BelowAndAboveAlarms_TriggerOneShotAndMutateConfig()
    {
        var now = new DateTime(2026, 12, 27, 14, 0, 0, DateTimeKind.Utc);
        var engine = new AlertEngine(() => now);
        var history = new CandleHistoryStore();

        var belowAlarm = new PriceAlarm
        {
            AssetId = "BTC",
            Condition = AlarmCondition.Below,
            TargetPrice = 92000m,
            Enabled = true,
            Note = "Buy support"
        };
        var aboveAlarm = new PriceAlarm
        {
            AssetId = "ETH",
            Condition = AlarmCondition.Above,
            TargetPrice = 3500m,
            Enabled = true,
            Note = "Take profit"
        };

        var config = OverlayConfig.CreateDefault();
        config.Volatility.Enabled = false;
        config.Alarms = [belowAlarm, aboveAlarm];

        var quotes = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase)
        {
            ["BTC"] = new("BTC", 91500m, -2.5m, TimestampUtc: now),
            ["ETH"] = new("ETH", 3550m, 4.1m, TimestampUtc: now)
        };

        var first = engine.Evaluate(config, Catalog, quotes, history);

        Assert.True(first.ConfigMutated);
        Assert.Equal(2, first.Signals.Count);
        Assert.Contains(first.Signals, s => s.Kind == AlertSignalKind.PriceAlarmBelow && s.AssetId == "BTC" && s.AlarmId == belowAlarm.Id);
        Assert.Contains(first.Signals, s => s.Kind == AlertSignalKind.PriceAlarmAbove && s.AssetId == "ETH" && s.AlarmId == aboveAlarm.Id);
        Assert.True(belowAlarm.Triggered);
        Assert.Equal(now, belowAlarm.LastTriggeredAtUtc);
        Assert.True(aboveAlarm.Triggered);
        Assert.Equal(now, aboveAlarm.LastTriggeredAtUtc);

        // Second evaluation must NOT re-trigger already triggered one-shot alarms.
        var second = engine.Evaluate(config, Catalog, quotes, history);
        Assert.False(second.ConfigMutated);
        Assert.Empty(second.Signals);

        // Resetting one alarm allows it to trigger again.
        belowAlarm.Reset();
        var third = engine.Evaluate(config, Catalog, quotes, history);
        Assert.True(third.ConfigMutated);
        Assert.Single(third.Signals);
        Assert.Equal("BTC", third.Signals[0].AssetId);
    }

    [Fact]
    public void Evaluate_VolatilityRadar_TriggersAcross15m1h4hAnd24hWindows()
    {
        var now = new DateTime(2026, 12, 27, 15, 0, 0, DateTimeKind.Utc);
        var engine = new AlertEngine(() => now);
        var history = new CandleHistoryStore();

        var config = OverlayConfig.CreateDefault();
        config.Volatility = new VolatilityConfig
        {
            Enabled = true,
            MonitoredAssetIds = ["BTC", "ETH", "SOL", "PEPE"],
            AlertOnDipBuy = true,
            AlertOnPumpSell = true,
            CooldownMinutes = 15,
            Window15m = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 2.0m },
            Window1h = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 3.0m },
            Window4h = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 5.0m },
            Window24h = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 8.0m }
        };

        // BTC: 15m dip (-3% from 100000 -> 97000)
        history.SeedCandles("BTC", [new OhlcCandle(now.AddMinutes(-10), now, 100000m, 97000m, 97000m)]);
        // ETH: 1h pump (+4% from 3000 -> 3120)
        history.SeedCandles("ETH", [new OhlcCandle(now.AddMinutes(-45), now.AddMinutes(-30), 3050m, 3000m, 3040m)]);
        // SOL: 4h dip (-6% from 200 -> 188)
        history.SeedCandles("SOL", [new OhlcCandle(now.AddHours(-3), now.AddHours(-2), 200m, 195m, 196m)]);
        // PEPE: 24h pump solely via Change24hPercent (+9.5%)
        var quotes = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase)
        {
            ["BTC"] = new("BTC", 97000m, -1.0m, TimestampUtc: now),
            ["ETH"] = new("ETH", 3120m, 1.5m, TimestampUtc: now),
            ["SOL"] = new("SOL", 188m, -2.0m, TimestampUtc: now),
            ["PEPE"] = new("PEPE", 0.00000500m, 9.5m, TimestampUtc: now)
        };

        var result = engine.Evaluate(config, Catalog, quotes, history);

        Assert.False(result.ConfigMutated);
        Assert.Contains(result.Signals, s => s.AssetId == "BTC" && s.WindowMinutes == 15 && s.Kind == AlertSignalKind.VolatilityDipBuy);
        Assert.Contains(result.Signals, s => s.AssetId == "ETH" && s.WindowMinutes == 60 && s.Kind == AlertSignalKind.VolatilityPumpSell);
        Assert.Contains(result.Signals, s => s.AssetId == "SOL" && s.WindowMinutes == 240 && s.Kind == AlertSignalKind.VolatilityDipBuy);
        Assert.Contains(result.Signals, s => s.AssetId == "PEPE" && s.WindowMinutes == 1440 && s.Kind == AlertSignalKind.VolatilityPumpSell);
    }

    [Fact]
    public void Evaluate_VolatilityCooldown_BlocksDuplicatesUntilElapsed()
    {
        var now = new DateTime(2026, 12, 27, 16, 0, 0, DateTimeKind.Utc);
        var engine = new AlertEngine(() => now);
        var history = new CandleHistoryStore();

        var config = OverlayConfig.CreateDefault();
        config.Volatility = new VolatilityConfig
        {
            Enabled = true,
            MonitoredAssetIds = ["BTC"],
            AlertOnDipBuy = true,
            AlertOnPumpSell = false,
            CooldownMinutes = 15,
            Window15m = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 2.0m },
            Window1h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 5.0m },
            Window4h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 5.0m },
            Window24h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 8.0m }
        };

        history.SeedCandles("BTC", [new OhlcCandle(now.AddMinutes(-10), now, 100000m, 97500m, 97500m)]);
        var quotes = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase)
        {
            ["BTC"] = new("BTC", 97500m, -2.5m, TimestampUtc: now)
        };

        // First call fires.
        Assert.Single(engine.Evaluate(config, Catalog, quotes, history).Signals);

        // 14 minutes later -> blocked by cooldown.
        now = now.AddMinutes(14);
        history.RecordTick("BTC", 100000m, now.AddMinutes(-5));
        quotes["BTC"] = new("BTC", 97500m, -2.5m, TimestampUtc: now);
        Assert.Empty(engine.Evaluate(config, Catalog, quotes, history).Signals);

        // 15 minutes elapsed from original trigger -> allowed again.
        now = now.AddMinutes(1);
        quotes["BTC"] = new("BTC", 97500m, -2.5m, TimestampUtc: now);
        Assert.Single(engine.Evaluate(config, Catalog, quotes, history).Signals);
    }

    [Fact]
    public void ComputeRadarMetrics_ComputesExactTriggerPricesAndDistances()
    {
        var now = new DateTime(2026, 12, 27, 17, 0, 0, DateTimeKind.Utc);
        var engine = new AlertEngine(() => now);
        var history = new CandleHistoryStore();

        var config = OverlayConfig.CreateDefault();
        config.Volatility = new VolatilityConfig
        {
            Enabled = true,
            MonitoredAssetIds = ["BTC"],
            Window15m = new VolatilityWindowConfig { Enabled = true, ThresholdPercent = 2.0m },
            Window1h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 3.0m },
            Window4h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 5.0m },
            Window24h = new VolatilityWindowConfig { Enabled = false, ThresholdPercent = 8.0m }
        };

        // 15m range: Low=99000, High=100000, current=99500.
        history.SeedCandles("BTC", [new OhlcCandle(now.AddMinutes(-10), now, 100000m, 99000m, 99500m)]);
        var quotes = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase)
        {
            ["BTC"] = new("BTC", 99500m, 0m, TimestampUtc: now)
        };

        var summaries = engine.ComputeRadarMetrics(config, Catalog, quotes, history);

        Assert.Single(summaries);
        var btc = summaries[0];
        Assert.Equal("BTC", btc.AssetId);
        Assert.False(btc.AnyInZone);

        var m15 = Assert.Single(btc.Windows, w => w.WindowMinutes == 15);
        Assert.Equal(100000m, m15.ReferenceHigh);
        Assert.Equal(99000m, m15.ReferenceLow);
        Assert.Equal(98000m, m15.BuyTriggerPrice);   // 100000 * 0.98
        Assert.Equal(100980m, m15.SellTriggerPrice); // 99000 * 1.02
        Assert.Equal(Math.Round(((99500m - 98000m) / 99500m) * 100m, 2, MidpointRounding.AwayFromZero), m15.DistanceToBuyPercent);
        Assert.Equal(Math.Round(((100980m - 99500m) / 99500m) * 100m, 2, MidpointRounding.AwayFromZero), m15.DistanceToSellPercent);
        Assert.False(m15.IsInBuyZone);
        Assert.False(m15.IsInSellZone);
    }
}
