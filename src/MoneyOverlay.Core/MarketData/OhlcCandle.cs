namespace MoneyOverlay.Core.MarketData;

public sealed record OhlcCandle(
    DateTime OpenTimeUtc,
    DateTime CloseTimeUtc,
    decimal High,
    decimal Low,
    decimal Close);

public sealed record PriceTick(
    DateTime TimestampUtc,
    decimal Price);

public sealed record WindowPriceRange(
    decimal MinPrice,
    decimal MaxPrice,
    int CandleCount,
    int TickCount);
