using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;
using MoneyOverlay.Core.MarketData;

namespace MoneyOverlay.Core.Alerts;

public sealed class AlertEngine
{
    private readonly Func<DateTime> _utcNowProvider;
    private readonly object _sync = new();
    private readonly Dictionary<(string AssetId, int WindowMinutes), DateTime> _lastVolatilityAlertUtc = new();

    public AlertEngine(Func<DateTime>? utcNowProvider = null)
    {
        _utcNowProvider = utcNowProvider ?? (() => DateTime.UtcNow);
    }

    public AlertEvaluationResult Evaluate(
        OverlayConfig config,
        IReadOnlyDictionary<string, AssetDefinition> catalog,
        IReadOnlyDictionary<string, AssetQuote> quotes,
        CandleHistoryStore history)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(history);

        var utcNow = EnsureUtc(_utcNowProvider());
        var signals = new List<AlertSignal>();
        var configMutated = false;

        EvaluatePriceAlarms(config, catalog, quotes, utcNow, signals, ref configMutated);
        EvaluateVolatilityRadar(config, catalog, quotes, history, utcNow, signals);

        return new AlertEvaluationResult(signals, configMutated);
    }

    public IReadOnlyList<AssetRadarSummary> ComputeRadarMetrics(
        OverlayConfig config,
        IReadOnlyDictionary<string, AssetDefinition> catalog,
        IReadOnlyDictionary<string, AssetQuote> quotes,
        CandleHistoryStore history)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(quotes);
        ArgumentNullException.ThrowIfNull(history);

        var utcNow = EnsureUtc(_utcNowProvider());
        var summaries = new List<AssetRadarSummary>();
        var windows = GetWindows(config.Volatility);

        foreach (var rawId in config.Volatility.MonitoredAssetIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            if (!catalog.TryGetValue(rawId, out var asset) ||
                !quotes.TryGetValue(asset.Id, out var quote) ||
                quote.Price <= 0m)
            {
                continue;
            }

            var windowMetrics = windows
                .Select(w => ComputeWindowMetric(asset, quote, history, w.Minutes, w.Label, w.Config, config.PepeFormat, utcNow))
                .ToList();

            summaries.Add(new AssetRadarSummary(
                AssetId: asset.Id,
                ShortLabel: asset.ShortLabel,
                IconGlyph: asset.IconGlyph,
                CurrentPrice: quote.Price,
                CurrentPriceDisplay: PriceFormatter.FormatOverlayPrice(asset, quote, config.PepeFormat),
                Change24hPercent: quote.Change24hPercent,
                Windows: windowMetrics));
        }

        return summaries;
    }

    public void ResetCooldowns()
    {
        lock (_sync)
        {
            _lastVolatilityAlertUtc.Clear();
        }
    }

    private static void EvaluatePriceAlarms(
        OverlayConfig config,
        IReadOnlyDictionary<string, AssetDefinition> catalog,
        IReadOnlyDictionary<string, AssetQuote> quotes,
        DateTime utcNow,
        List<AlertSignal> signals,
        ref bool configMutated)
    {
        foreach (var alarm in config.Alarms)
        {
            if (alarm is null || !alarm.Enabled || alarm.Triggered || alarm.TargetPrice <= 0m)
            {
                continue;
            }

            if (!quotes.TryGetValue(alarm.AssetId, out var quote) || quote.Price <= 0m)
            {
                continue;
            }

            var hit = alarm.Condition switch
            {
                AlarmCondition.Below => quote.Price <= alarm.TargetPrice,
                AlarmCondition.Above => quote.Price >= alarm.TargetPrice,
                _ => false
            };

            if (!hit)
            {
                continue;
            }

            alarm.Triggered = true;
            alarm.LastTriggeredAtUtc = utcNow;
            configMutated = true;

            catalog.TryGetValue(alarm.AssetId, out var asset);
            var label = asset?.ShortLabel ?? alarm.AssetId;
            var priceDisplay = asset is not null
                ? PriceFormatter.FormatOverlayPrice(asset, quote, config.PepeFormat)
                : quote.Price.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture);

            var targetDisplay = string.IsNullOrWhiteSpace(alarm.TargetDisplay)
                ? (asset is not null
                    ? PriceFormatter.FormatAssetPrice(asset, alarm.TargetPrice)
                    : alarm.TargetPrice.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture))
                : alarm.TargetDisplay;

            var kind = alarm.Condition == AlarmCondition.Below
                ? AlertSignalKind.PriceAlarmBelow
                : AlertSignalKind.PriceAlarmAbove;

            var directionText = alarm.Condition == AlarmCondition.Below ? "bajó a" : "subió a";
            var noteSuffix = string.IsNullOrWhiteSpace(alarm.Note) ? string.Empty : $" — {alarm.Note.Trim()}";

            signals.Add(new AlertSignal(
                Id: Guid.NewGuid().ToString("N"),
                Kind: kind,
                AssetId: alarm.AssetId,
                Title: $"Alarma {label} ({targetDisplay})",
                Message: $"{label} {directionText} {priceDisplay} (objetivo {targetDisplay}){noteSuffix}",
                TriggerPrice: quote.Price,
                TriggerPriceDisplay: priceDisplay,
                SourceLabel: "Alarma",
                TimestampUtc: utcNow,
                AlarmId: alarm.Id));
        }
    }

    private void EvaluateVolatilityRadar(
        OverlayConfig config,
        IReadOnlyDictionary<string, AssetDefinition> catalog,
        IReadOnlyDictionary<string, AssetQuote> quotes,
        CandleHistoryStore history,
        DateTime utcNow,
        List<AlertSignal> signals)
    {
        var vol = config.Volatility;
        if (!vol.Enabled || (!vol.AlertOnDipBuy && !vol.AlertOnPumpSell))
        {
            return;
        }

        var cooldown = TimeSpan.FromMinutes(Math.Max(1, vol.CooldownMinutes));
        var windows = GetWindows(vol);

        foreach (var rawId in vol.MonitoredAssetIds)
        {
            if (string.IsNullOrWhiteSpace(rawId))
            {
                continue;
            }

            if (!catalog.TryGetValue(rawId, out var asset) ||
                !quotes.TryGetValue(asset.Id, out var quote) ||
                quote.Price <= 0m)
            {
                continue;
            }

            foreach (var (minutes, label, windowCfg) in windows)
            {
                if (!windowCfg.Enabled || windowCfg.ThresholdPercent <= 0m)
                {
                    continue;
                }

                var metric = ComputeWindowMetric(asset, quote, history, minutes, label, windowCfg, config.PepeFormat, utcNow);
                var triggerDip = vol.AlertOnDipBuy && metric.IsInBuyZone;
                var triggerPump = vol.AlertOnPumpSell && metric.IsInSellZone;

                if (!triggerDip && !triggerPump)
                {
                    continue;
                }

                var cooldownKey = (asset.Id.ToUpperInvariant(), minutes);
                if (!TryConsumeCooldown(cooldownKey, utcNow, cooldown))
                {
                    continue;
                }

                var currentDisplay = PriceFormatter.FormatOverlayPrice(asset, quote, config.PepeFormat);
                if (triggerDip)
                {
                    var dropPct = metric.ReferenceHigh > 0m
                        ? Math.Round(((quote.Price - metric.ReferenceHigh) / metric.ReferenceHigh) * 100m, 2, MidpointRounding.AwayFromZero)
                        : quote.Change24hPercent;

                    signals.Add(new AlertSignal(
                        Id: Guid.NewGuid().ToString("N"),
                        Kind: AlertSignalKind.VolatilityDipBuy,
                        AssetId: asset.Id,
                        Title: $"Dip {asset.ShortLabel} ({label})",
                        Message: $"{asset.ShortLabel} en zona de compra: {currentDisplay} ({dropPct:0.00}% vs máx {metric.HighDisplay}, umbral -{windowCfg.ThresholdPercent:0.##}%)",
                        TriggerPrice: quote.Price,
                        TriggerPriceDisplay: currentDisplay,
                        SourceLabel: $"Radar {label}",
                        TimestampUtc: utcNow,
                        WindowMinutes: minutes,
                        ChangePercent: dropPct));
                }
                else
                {
                    var risePct = metric.ReferenceLow > 0m
                        ? Math.Round(((quote.Price - metric.ReferenceLow) / metric.ReferenceLow) * 100m, 2, MidpointRounding.AwayFromZero)
                        : quote.Change24hPercent;

                    signals.Add(new AlertSignal(
                        Id: Guid.NewGuid().ToString("N"),
                        Kind: AlertSignalKind.VolatilityPumpSell,
                        AssetId: asset.Id,
                        Title: $"Pump {asset.ShortLabel} ({label})",
                        Message: $"{asset.ShortLabel} en zona de venta: {currentDisplay} (+{Math.Abs(risePct):0.00}% vs mín {metric.LowDisplay}, umbral +{windowCfg.ThresholdPercent:0.##}%)",
                        TriggerPrice: quote.Price,
                        TriggerPriceDisplay: currentDisplay,
                        SourceLabel: $"Radar {label}",
                        TimestampUtc: utcNow,
                        WindowMinutes: minutes,
                        ChangePercent: risePct));
                }
            }
        }
    }

    private bool TryConsumeCooldown((string AssetId, int WindowMinutes) key, DateTime utcNow, TimeSpan cooldown)
    {
        lock (_sync)
        {
            if (_lastVolatilityAlertUtc.TryGetValue(key, out var lastTriggered) &&
                utcNow - lastTriggered < cooldown)
            {
                return false;
            }

            _lastVolatilityAlertUtc[key] = utcNow;
            return true;
        }
    }

    private static RadarWindowMetric ComputeWindowMetric(
        AssetDefinition asset,
        AssetQuote quote,
        CandleHistoryStore history,
        int windowMinutes,
        string windowLabel,
        VolatilityWindowConfig windowCfg,
        PepeFormatMode pepeMode,
        DateTime utcNow)
    {
        decimal refLow;
        decimal refHigh;

        if (!history.TryGetWindowRange(asset.Id, windowMinutes, utcNow, quote.Price, out refLow, out refHigh))
        {
            refLow = quote.Price;
            refHigh = quote.Price;
        }

        // For 24h window, also honor quote.Change24hPercent floor/ceiling when candles are incomplete.
        if (windowMinutes == 1440 && quote.Change24hPercent > -99m && quote.Change24hPercent != 0m)
        {
            var impliedOpen = quote.Price / (1m + (quote.Change24hPercent / 100m));
            if (impliedOpen > 0m)
            {
                refHigh = Math.Max(refHigh, impliedOpen);
                refLow = Math.Min(refLow, impliedOpen);
            }
        }

        var threshold = Math.Clamp(windowCfg.ThresholdPercent, 0.1m, 100m);
        var buyTrigger = refHigh * (1m - (threshold / 100m));
        var sellTrigger = refLow * (1m + (threshold / 100m));

        var isInBuyZone = quote.Price <= buyTrigger ||
                          (windowMinutes == 1440 && quote.Change24hPercent <= -threshold);
        var isInSellZone = quote.Price >= sellTrigger ||
                           (windowMinutes == 1440 && quote.Change24hPercent >= threshold);

        var distanceToBuy = quote.Price > 0m
            ? Math.Round(((quote.Price - buyTrigger) / quote.Price) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;
        var distanceToSell = quote.Price > 0m
            ? Math.Round(((sellTrigger - quote.Price) / quote.Price) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;

        return new RadarWindowMetric(
            WindowMinutes: windowMinutes,
            WindowLabel: windowLabel,
            Enabled: windowCfg.Enabled,
            ThresholdPercent: threshold,
            ReferenceHigh: refHigh,
            ReferenceLow: refLow,
            BuyTriggerPrice: buyTrigger,
            SellTriggerPrice: sellTrigger,
            DistanceToBuyPercent: distanceToBuy,
            DistanceToSellPercent: distanceToSell,
            IsInBuyZone: isInBuyZone,
            IsInSellZone: isInSellZone,
            BuyTriggerDisplay: FormatPrice(asset, buyTrigger, pepeMode),
            SellTriggerDisplay: FormatPrice(asset, sellTrigger, pepeMode),
            HighDisplay: FormatPrice(asset, refHigh, pepeMode),
            LowDisplay: FormatPrice(asset, refLow, pepeMode));
    }

    private static string FormatPrice(AssetDefinition asset, decimal price, PepeFormatMode pepeMode) =>
        asset.FormatKind == PriceFormatKind.Pepe
            ? PriceFormatter.FormatPepePrice(price, null, pepeMode)
            : PriceFormatter.FormatAssetPrice(asset, price);

    private static (int Minutes, string Label, VolatilityWindowConfig Config)[] GetWindows(VolatilityConfig vol) =>
    [
        (15, "15m", vol.Window15m),
        (60, "1h", vol.Window1h),
        (240, "4h", vol.Window4h),
        (1440, "24h", vol.Window24h)
    ];

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
