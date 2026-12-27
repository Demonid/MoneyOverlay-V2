using MoneyOverlay.Core.Config;

namespace MoneyOverlay.Core.Assets;

public static class AssetCatalog
{
    public static IReadOnlyList<AssetDefinition> DefaultAssets { get; } =
    [
        new AssetDefinition
        {
            Id = "BTC",
            Symbol = "BTC",
            DisplayName = "Bitcoin",
            ShortLabel = "BTC",
            IconGlyph = "₿",
            AccentHex = "#F7931A",
            Provider = MarketProviderKind.Binance,
            PrimarySymbol = "BTCUSDT",
            CoinGeckoId = "bitcoin",
            FormatKind = PriceFormatKind.Currency0,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "PEPE",
            Symbol = "PEPE",
            DisplayName = "Pepe",
            ShortLabel = "PEPE",
            IconGlyph = "🐸",
            AccentHex = "#22C55E",
            Provider = MarketProviderKind.Binance,
            PrimarySymbol = "PEPEUSDT",
            CoinGeckoId = "pepe",
            FormatKind = PriceFormatKind.Pepe,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "ETH",
            Symbol = "ETH",
            DisplayName = "Ethereum",
            ShortLabel = "ETH",
            IconGlyph = "Ξ",
            AccentHex = "#627EEA",
            Provider = MarketProviderKind.Binance,
            PrimarySymbol = "ETHUSDT",
            CoinGeckoId = "ethereum",
            FormatKind = PriceFormatKind.Currency0,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "SOL",
            Symbol = "SOL",
            DisplayName = "Solana",
            ShortLabel = "SOL",
            IconGlyph = "◎",
            AccentHex = "#14F195",
            Provider = MarketProviderKind.Binance,
            PrimarySymbol = "SOLUSDT",
            CoinGeckoId = "solana",
            FormatKind = PriceFormatKind.Currency2,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "NDX",
            Symbol = "NDX",
            DisplayName = "Nasdaq 100",
            ShortLabel = "NDX",
            IconGlyph = "📈",
            AccentHex = "#38BDF8",
            Provider = MarketProviderKind.Yahoo,
            PrimarySymbol = "%5ENDX",
            FallbackProvider = MarketProviderKind.Yahoo,
            FallbackSymbol = "QQQ",
            FormatKind = PriceFormatKind.Points0,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "NQ",
            Symbol = "NQ",
            DisplayName = "Nasdaq Futures",
            ShortLabel = "NQ",
            IconGlyph = "⚡",
            AccentHex = "#0EA5E9",
            Provider = MarketProviderKind.Yahoo,
            PrimarySymbol = "NQ=F",
            FormatKind = PriceFormatKind.Points0,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "SPX",
            Symbol = "SPX",
            DisplayName = "S&P 500",
            ShortLabel = "SPX",
            IconGlyph = "📊",
            AccentHex = "#818CF8",
            Provider = MarketProviderKind.Yahoo,
            PrimarySymbol = "%5EGSPC",
            FallbackProvider = MarketProviderKind.Yahoo,
            FallbackSymbol = "SPY",
            FormatKind = PriceFormatKind.Points0,
            DefaultEnabled = false
        },
        new AssetDefinition
        {
            Id = "MXN",
            Symbol = "USD/MXN",
            DisplayName = "USD / MXN",
            ShortLabel = "MXN",
            IconGlyph = "💵",
            AccentHex = "#10B981",
            Provider = MarketProviderKind.Yahoo,
            PrimarySymbol = "USDMXN=X",
            FallbackProvider = MarketProviderKind.ExchangeRateApi,
            FallbackSymbol = "USD",
            FormatKind = PriceFormatKind.FxMxn,
            DefaultEnabled = true
        },
        new AssetDefinition
        {
            Id = "GOLD",
            Symbol = "XAU",
            DisplayName = "Gold Futures",
            ShortLabel = "GOLD",
            IconGlyph = "🥇",
            AccentHex = "#FBBF24",
            Provider = MarketProviderKind.Yahoo,
            PrimarySymbol = "GC=F",
            FallbackProvider = MarketProviderKind.Binance,
            FallbackSymbol = "PAXGUSDT",
            CoinGeckoId = "pax-gold",
            FormatKind = PriceFormatKind.Currency0,
            DefaultEnabled = false
        }
    ];

    public static IReadOnlyList<string> GetDefaultEnabledIds() =>
        DefaultAssets.Where(a => a.DefaultEnabled).Select(a => a.Id).ToList();

    public static IReadOnlyList<AssetDefinition> GetAllAssets(OverlayConfig? config = null)
    {
        var result = new List<AssetDefinition>(DefaultAssets.Count + (config?.CustomAssets?.Count ?? 0));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in DefaultAssets)
        {
            if (seen.Add(asset.Id))
            {
                result.Add(asset);
            }
        }

        if (config?.CustomAssets is { Count: > 0 })
        {
            foreach (var custom in config.CustomAssets)
            {
                if (custom is null || string.IsNullOrWhiteSpace(custom.Id))
                {
                    continue;
                }

                var id = custom.Id.Trim().ToUpperInvariant();
                if (!seen.Add(id))
                {
                    continue;
                }

                result.Add(custom with
                {
                    Id = id,
                    IsCustom = true,
                    Symbol = string.IsNullOrWhiteSpace(custom.Symbol) ? id : custom.Symbol.Trim(),
                    DisplayName = string.IsNullOrWhiteSpace(custom.DisplayName) ? id : custom.DisplayName.Trim(),
                    ShortLabel = string.IsNullOrWhiteSpace(custom.ShortLabel) ? id : custom.ShortLabel.Trim()
                });
            }
        }

        return result;
    }

    public static IReadOnlyDictionary<string, AssetDefinition> ToDictionary(OverlayConfig? config = null)
    {
        var dict = new Dictionary<string, AssetDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in GetAllAssets(config))
        {
            dict[asset.Id] = asset;
        }
        return dict;
    }

    public static AssetDefinition? FindById(string? id, OverlayConfig? config = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return GetAllAssets(config)
            .FirstOrDefault(a => string.Equals(a.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
    }
}
