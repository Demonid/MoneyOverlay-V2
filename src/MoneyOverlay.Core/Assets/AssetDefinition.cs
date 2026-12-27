namespace MoneyOverlay.Core.Assets;

public enum MarketProviderKind
{
    Binance,
    Yahoo,
    ExchangeRateApi
}

public enum PriceFormatKind
{
    Currency0,
    Currency2,
    Points0,
    Pepe,
    FxMxn
}

public enum PepeFormatMode
{
    Digits,
    Compact,
    Sig4,
    Dec4
}

public sealed record AssetDefinition
{
    public string Id { get; init; } = string.Empty;
    public string Symbol { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string ShortLabel { get; init; } = string.Empty;
    public string IconGlyph { get; init; } = "•";
    public string AccentHex { get; init; } = "#38BDF8";
    public MarketProviderKind Provider { get; init; } = MarketProviderKind.Binance;
    public string PrimarySymbol { get; init; } = string.Empty;
    public MarketProviderKind? FallbackProvider { get; init; }
    public string? FallbackSymbol { get; init; }
    public string? CoinGeckoId { get; init; }
    public PriceFormatKind FormatKind { get; init; } = PriceFormatKind.Currency2;
    public bool DefaultEnabled { get; init; }
    public bool IsCustom { get; init; }
}
