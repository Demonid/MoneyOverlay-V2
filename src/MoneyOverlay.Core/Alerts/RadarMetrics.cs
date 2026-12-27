namespace MoneyOverlay.Core.Alerts;

public sealed record RadarWindowMetric(
    int WindowMinutes,
    string WindowLabel,
    bool Enabled,
    decimal ThresholdPercent,
    decimal ReferenceHigh,
    decimal ReferenceLow,
    decimal BuyTriggerPrice,
    decimal SellTriggerPrice,
    decimal DistanceToBuyPercent,
    decimal DistanceToSellPercent,
    bool IsInBuyZone,
    bool IsInSellZone,
    string BuyTriggerDisplay,
    string SellTriggerDisplay,
    string HighDisplay,
    string LowDisplay);

public sealed record AssetRadarSummary(
    string AssetId,
    string ShortLabel,
    string IconGlyph,
    decimal CurrentPrice,
    string CurrentPriceDisplay,
    decimal Change24hPercent,
    IReadOnlyList<RadarWindowMetric> Windows)
{
    public bool AnyInZone => Windows.Any(w => w.Enabled && (w.IsInBuyZone || w.IsInSellZone));
}
