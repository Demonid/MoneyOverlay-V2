using System.Globalization;
using System.Text.Json;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Logging;

namespace MoneyOverlay.Core.MarketData;

public sealed class YahooMarketClient
{
    public const string YahooChartBaseUrl = "https://query1.finance.yahoo.com/v8/finance/chart/";
    public const string ExchangeRateApiUrl = "https://open.er-api.com/v6/latest/USD";
    private const int MaxParallelRequests = 4;

    private readonly HttpClient _httpClient;
    private readonly BinanceMarketClient? _binanceFallback;
    private readonly IAppLogger _logger;

    public YahooMarketClient(
        HttpClient httpClient,
        BinanceMarketClient? binanceFallback = null,
        IAppLogger? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _binanceFallback = binanceFallback;
        _logger = logger ?? NullLogger.Instance;
    }

    public async Task<Dictionary<string, AssetQuote>> FetchQuotesAsync(
        IReadOnlyList<AssetDefinition> assets,
        CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase);
        if (assets is null || assets.Count == 0)
        {
            return results;
        }

        using var throttle = new SemaphoreSlim(MaxParallelRequests, MaxParallelRequests);
        var tasks = assets.Select(async asset =>
        {
            await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var quote = await FetchSingleAssetWithFallbackAsync(asset, cancellationToken).ConfigureAwait(false);
                return (asset.Id, quote);
            }
            finally
            {
                throttle.Release();
            }
        });

        var completed = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var (assetId, quote) in completed)
        {
            if (quote is not null)
            {
                results[assetId] = quote;
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<OhlcCandle>> FetchIntradayCandles15mAsync(
        AssetDefinition asset,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);

        if (!string.IsNullOrWhiteSpace(asset.PrimarySymbol))
        {
            var primary = await FetchYahooCandlesAsync(asset.PrimarySymbol, cancellationToken).ConfigureAwait(false);
            if (primary.Count > 0)
            {
                return primary;
            }
        }

        if (asset.FallbackProvider == MarketProviderKind.Yahoo &&
            !string.IsNullOrWhiteSpace(asset.FallbackSymbol))
        {
            var fallbackYahoo = await FetchYahooCandlesAsync(asset.FallbackSymbol, cancellationToken).ConfigureAwait(false);
            if (fallbackYahoo.Count > 0)
            {
                return fallbackYahoo;
            }
        }

        if (asset.FallbackProvider == MarketProviderKind.Binance &&
            !string.IsNullOrWhiteSpace(asset.FallbackSymbol) &&
            _binanceFallback is not null)
        {
            return await _binanceFallback.FetchKlines15mAsync(asset.FallbackSymbol, 96, cancellationToken)
                .ConfigureAwait(false);
        }

        return [];
    }

    private async Task<AssetQuote?> FetchSingleAssetWithFallbackAsync(
        AssetDefinition asset,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(asset.PrimarySymbol))
        {
            var primary = await FetchYahooQuoteAsync(asset.Id, asset.PrimarySymbol, cancellationToken)
                .ConfigureAwait(false);
            if (primary is not null)
            {
                return primary;
            }
        }

        if (asset.FallbackProvider == MarketProviderKind.Yahoo &&
            !string.IsNullOrWhiteSpace(asset.FallbackSymbol))
        {
            var fallback = await FetchYahooQuoteAsync(asset.Id, asset.FallbackSymbol, cancellationToken)
                .ConfigureAwait(false);
            if (fallback is not null)
            {
                return fallback with { Source = $"Yahoo:{asset.FallbackSymbol}" };
            }
        }
        else if (asset.FallbackProvider == MarketProviderKind.ExchangeRateApi)
        {
            var fx = await FetchUsdMxnExchangeRateAsync(asset.Id, cancellationToken).ConfigureAwait(false);
            if (fx is not null)
            {
                return fx;
            }
        }
        else if (asset.FallbackProvider == MarketProviderKind.Binance &&
                 !string.IsNullOrWhiteSpace(asset.FallbackSymbol) &&
                 _binanceFallback is not null)
        {
            var binanceQuote = await _binanceFallback.FetchSingleTickerAsync(
                asset.FallbackSymbol,
                asset.Id,
                cancellationToken).ConfigureAwait(false);
            if (binanceQuote is not null)
            {
                return binanceQuote;
            }

            if (!string.IsNullOrWhiteSpace(asset.CoinGeckoId))
            {
                var cg = await _binanceFallback.FetchCoinGeckoFallbackAsync([asset], cancellationToken)
                    .ConfigureAwait(false);
                if (cg.TryGetValue(asset.Id, out var cgQuote))
                {
                    return cgQuote;
                }
            }
        }

        return null;
    }

    private async Task<AssetQuote?> FetchYahooQuoteAsync(
        string assetId,
        string symbol,
        CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{YahooChartBaseUrl}{symbol}?interval=1d&range=5d";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 MoneyOverlay/2.0");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!TryGetChartResult(doc.RootElement, out var resultEl) ||
                !resultEl.TryGetProperty("meta", out var metaEl))
            {
                return null;
            }

            if (!TryReadDecimalProperty(metaEl, "regularMarketPrice", out var price) || price <= 0m)
            {
                return null;
            }

            decimal prevClose = 0m;
            if (!TryReadDecimalProperty(metaEl, "chartPreviousClose", out prevClose) || prevClose <= 0m)
            {
                TryReadDecimalProperty(metaEl, "previousClose", out prevClose);
            }

            var changePct = prevClose > 0m ? ((price - prevClose) / prevClose) * 100m : 0m;

            return new AssetQuote(
                AssetId: assetId,
                Price: price,
                Change24hPercent: Math.Round(changePct, 2, MidpointRounding.AwayFromZero),
                RawPriceString: price.ToString("0.############################", CultureInfo.InvariantCulture),
                TimestampUtc: DateTime.UtcNow,
                Source: "Yahoo");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Yahoo quote fetch failed for {assetId} ({symbol}): {ex.Message}");
            return null;
        }
    }

    private async Task<AssetQuote?> FetchUsdMxnExchangeRateAsync(
        string assetId,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, ExchangeRateApiUrl);
            request.Headers.TryAddWithoutValidation("User-Agent", "MoneyOverlay/2.0");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!doc.RootElement.TryGetProperty("rates", out var ratesEl) ||
                !TryReadDecimalProperty(ratesEl, "MXN", out var rate) ||
                rate <= 0m)
            {
                return null;
            }

            return new AssetQuote(
                AssetId: assetId,
                Price: rate,
                Change24hPercent: 0m,
                RawPriceString: rate.ToString("0.####", CultureInfo.InvariantCulture),
                TimestampUtc: DateTime.UtcNow,
                Source: "ExchangeRateApi");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"ExchangeRateApi fetch failed for {assetId}: {ex.Message}");
            return null;
        }
    }

    private async Task<IReadOnlyList<OhlcCandle>> FetchYahooCandlesAsync(
        string symbol,
        CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{YahooChartBaseUrl}{symbol}?interval=15m&range=1d";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 MoneyOverlay/2.0");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            using (json)
            {
                return ParseIntradayCandles(json.RootElement);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Yahoo 15m candles fetch failed for {symbol}: {ex.Message}");
            return [];
        }
    }

    public static IReadOnlyList<OhlcCandle> ParseIntradayCandles(JsonElement root)
    {
        if (!TryGetChartResult(root, out var resultEl) ||
            !resultEl.TryGetProperty("timestamp", out var tsArray) ||
            tsArray.ValueKind != JsonValueKind.Array ||
            !resultEl.TryGetProperty("indicators", out var indEl) ||
            !indEl.TryGetProperty("quote", out var quotesArray) ||
            quotesArray.ValueKind != JsonValueKind.Array ||
            quotesArray.GetArrayLength() == 0)
        {
            return [];
        }

        var quoteEl = quotesArray[0];
        if (!quoteEl.TryGetProperty("high", out var highArray) ||
            !quoteEl.TryGetProperty("low", out var lowArray) ||
            !quoteEl.TryGetProperty("close", out var closeArray))
        {
            return [];
        }

        var count = new[]
        {
            tsArray.GetArrayLength(),
            highArray.GetArrayLength(),
            lowArray.GetArrayLength(),
            closeArray.GetArrayLength()
        }.Min();

        var candles = new List<OhlcCandle>(count);
        for (var i = 0; i < count; i++)
        {
            if (tsArray[i].ValueKind != JsonValueKind.Number ||
                highArray[i].ValueKind != JsonValueKind.Number ||
                lowArray[i].ValueKind != JsonValueKind.Number ||
                closeArray[i].ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            var unixSeconds = tsArray[i].GetInt64();
            var high = highArray[i].GetDecimal();
            var low = lowArray[i].GetDecimal();
            var close = closeArray[i].GetDecimal();

            if (high <= 0m || low <= 0m || close <= 0m || high < low)
            {
                continue;
            }

            var openUtc = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
            candles.Add(new OhlcCandle(
                OpenTimeUtc: openUtc,
                CloseTimeUtc: openUtc.AddMinutes(15),
                High: high,
                Low: low,
                Close: close));
        }

        candles.Sort((a, b) => a.OpenTimeUtc.CompareTo(b.OpenTimeUtc));
        return candles;
    }

    private static bool TryGetChartResult(JsonElement root, out JsonElement resultEl)
    {
        resultEl = default;
        if (!root.TryGetProperty("chart", out var chartEl) ||
            !chartEl.TryGetProperty("result", out var resultsEl) ||
            resultsEl.ValueKind != JsonValueKind.Array ||
            resultsEl.GetArrayLength() == 0)
        {
            return false;
        }

        resultEl = resultsEl[0];
        return true;
    }

    private static bool TryReadDecimalProperty(JsonElement obj, string propertyName, out decimal value)
    {
        value = 0m;
        if (!obj.TryGetProperty(propertyName, out var el))
        {
            return false;
        }

        return el.ValueKind switch
        {
            JsonValueKind.Number => el.TryGetDecimal(out value),
            JsonValueKind.String => decimal.TryParse(
                el.GetString(),
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture,
                out value),
            _ => false
        };
    }
}
