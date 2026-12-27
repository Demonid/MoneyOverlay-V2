namespace MoneyOverlay.Core.Assets;

public sealed record AssetQuote(
    string AssetId,
    decimal Price,
    decimal Change24hPercent,
    string? RawPriceString = null,
    DateTime TimestampUtc = default,
    string Source = "")
{
    public DateTime EffectiveTimestampUtc => TimestampUtc == default ? DateTime.UtcNow : TimestampUtc;
}
