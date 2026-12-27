namespace MoneyOverlay.Core.Alerts;

public sealed record AlertHistoryItem(
    string Id,
    AlertSignalKind Kind,
    string AssetId,
    string Title,
    string Message,
    string TriggerPriceDisplay,
    string SourceLabel,
    DateTime TimestampUtc)
{
    public static AlertHistoryItem FromSignal(AlertSignal signal)
    {
        ArgumentNullException.ThrowIfNull(signal);
        return new AlertHistoryItem(
            Id: signal.Id,
            Kind: signal.Kind,
            AssetId: signal.AssetId,
            Title: signal.Title,
            Message: signal.Message,
            TriggerPriceDisplay: signal.TriggerPriceDisplay,
            SourceLabel: signal.SourceLabel,
            TimestampUtc: signal.TimestampUtc);
    }
}
