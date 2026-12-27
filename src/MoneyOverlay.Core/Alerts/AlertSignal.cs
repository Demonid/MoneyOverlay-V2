namespace MoneyOverlay.Core.Alerts;

public enum AlertSignalKind
{
    PriceAlarmBelow,
    PriceAlarmAbove,
    VolatilityDipBuy,
    VolatilityPumpSell
}

public sealed record AlertSignal(
    string Id,
    AlertSignalKind Kind,
    string AssetId,
    string Title,
    string Message,
    decimal TriggerPrice,
    string TriggerPriceDisplay,
    string SourceLabel,
    DateTime TimestampUtc,
    int? WindowMinutes = null,
    decimal? ChangePercent = null,
    string? AlarmId = null);

public sealed record AlertEvaluationResult(
    IReadOnlyList<AlertSignal> Signals,
    bool ConfigMutated);
