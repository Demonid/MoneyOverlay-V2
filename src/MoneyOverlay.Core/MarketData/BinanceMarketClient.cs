using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Logging;

namespace MoneyOverlay.Core.MarketData;

public sealed class BinanceMarketClient
{
    public const string RestBaseUrl = "https://api.binance.com";
    public const string CoinGeckoBaseUrl = "https://api.coingecko.com";
    public const string WsCombinedBaseUrl = "wss://stream.binance.com:9443/stream?streams=";

    public static readonly TimeSpan[] ReconnectBackoffSteps =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(30)
    ];

    private readonly HttpClient _httpClient;
    private readonly IAppLogger _logger;

    public BinanceMarketClient(HttpClient httpClient, IAppLogger? logger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger ?? NullLogger.Instance;
    }

    public async Task RunCombinedStreamAsync(
        IReadOnlyList<AssetDefinition> binanceAssets,
        Action<AssetQuote> onQuote,
        Action<bool> onConnectionChanged,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(binanceAssets);
        ArgumentNullException.ThrowIfNull(onQuote);
        ArgumentNullException.ThrowIfNull(onConnectionChanged);

        var symbolToAssetId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var streamNames = new List<string>(binanceAssets.Count);

        foreach (var asset in binanceAssets)
        {
            if (string.IsNullOrWhiteSpace(asset.PrimarySymbol))
            {
                continue;
            }

            var symbol = asset.PrimarySymbol.Trim().ToUpperInvariant();
            if (symbolToAssetId.TryAdd(symbol, asset.Id))
            {
                streamNames.Add($"{symbol.ToLowerInvariant()}@ticker");
            }
        }

        if (streamNames.Count == 0)
        {
            onConnectionChanged(false);
            return;
        }

        var wsUri = new Uri(WsCombinedBaseUrl + string.Join('/', streamNames));
        var backoffIndex = 0;

        while (!cancellationToken.IsCancellationRequested)
        {
            var connected = false;
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

                _logger.Info($"Connecting Binance WS: {streamNames.Count} stream(s)");
                await ws.ConnectAsync(wsUri, cancellationToken).ConfigureAwait(false);

                connected = true;
                backoffIndex = 0;
                onConnectionChanged(true);
                _logger.Info("Binance WS connected.");

                await ReceiveLoopAsync(ws, symbolToAssetId, onQuote, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Warn($"Binance WS stream interrupted: {ex.Message}");
            }
            finally
            {
                if (connected)
                {
                    onConnectionChanged(false);
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            var delay = ReconnectBackoffSteps[Math.Min(backoffIndex, ReconnectBackoffSteps.Length - 1)];
            backoffIndex = Math.Min(backoffIndex + 1, ReconnectBackoffSteps.Length - 1);
            _logger.Info($"Reconnecting Binance WS in {delay.TotalSeconds:0}s...");

            try
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
        }

        onConnectionChanged(false);
    }

    public async Task<Dictionary<string, AssetQuote>> FetchBatchTickersAsync(
        IReadOnlyList<AssetDefinition> assets,
        CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase);
        if (assets is null || assets.Count == 0)
        {
            return results;
        }

        var symbolToAssetId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var asset in assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.PrimarySymbol))
            {
                symbolToAssetId[asset.PrimarySymbol.Trim().ToUpperInvariant()] = asset.Id;
            }
        }

        if (symbolToAssetId.Count > 0)
        {
            try
            {
                var symbolsJson = JsonSerializer.Serialize(symbolToAssetId.Keys.ToArray());
                var url = $"{RestBaseUrl}/api/v3/ticker/24hr?symbols={Uri.EscapeDataString(symbolsJson)}";
                using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

                var now = DateTime.UtcNow;
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        if (!item.TryGetProperty("symbol", out var symEl) ||
                            !item.TryGetProperty("lastPrice", out var priceEl))
                        {
                            continue;
                        }

                        var symbol = symEl.GetString();
                        var rawPrice = priceEl.GetString();
                        if (string.IsNullOrWhiteSpace(symbol) ||
                            !symbolToAssetId.TryGetValue(symbol, out var assetId) ||
                            !TryParseDecimal(rawPrice, out var price) ||
                            price <= 0m)
                        {
                            continue;
                        }

                        decimal changePct = 0m;
                        if (item.TryGetProperty("priceChangePercent", out var chgEl))
                        {
                            TryParseDecimal(chgEl.GetString(), out changePct);
                        }

                        results[assetId] = new AssetQuote(
                            AssetId: assetId,
                            Price: price,
                            Change24hPercent: changePct,
                            RawPriceString: rawPrice,
                            TimestampUtc: now,
                            Source: "Binance-REST");
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Warn($"Binance batch ticker fetch failed: {ex.Message}");
            }
        }

        var missingForCoinGecko = assets
            .Where(a => !results.ContainsKey(a.Id) && !string.IsNullOrWhiteSpace(a.CoinGeckoId))
            .ToList();

        if (missingForCoinGecko.Count > 0)
        {
            var fallbackQuotes = await FetchCoinGeckoFallbackAsync(missingForCoinGecko, cancellationToken)
                .ConfigureAwait(false);
            foreach (var kvp in fallbackQuotes)
            {
                results[kvp.Key] = kvp.Value;
            }
        }

        return results;
    }

    public async Task<AssetQuote?> FetchSingleTickerAsync(
        string symbol,
        string assetId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol) || string.IsNullOrWhiteSpace(assetId))
        {
            return null;
        }

        try
        {
            var url = $"{RestBaseUrl}/api/v3/ticker/24hr?symbol={Uri.EscapeDataString(symbol.Trim().ToUpperInvariant())}";
            using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            var root = doc.RootElement;

            if (!root.TryGetProperty("lastPrice", out var priceEl))
            {
                return null;
            }

            var rawPrice = priceEl.GetString();
            if (!TryParseDecimal(rawPrice, out var price) || price <= 0m)
            {
                return null;
            }

            decimal changePct = 0m;
            if (root.TryGetProperty("priceChangePercent", out var chgEl))
            {
                TryParseDecimal(chgEl.GetString(), out changePct);
            }

            return new AssetQuote(
                AssetId: assetId,
                Price: price,
                Change24hPercent: changePct,
                RawPriceString: rawPrice,
                TimestampUtc: DateTime.UtcNow,
                Source: $"Binance:{symbol.Trim().ToUpperInvariant()}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Binance single ticker fetch failed for {symbol}: {ex.Message}");
            return null;
        }
    }

    public async Task<Dictionary<string, AssetQuote>> FetchCoinGeckoFallbackAsync(
        IReadOnlyList<AssetDefinition> assets,
        CancellationToken cancellationToken = default)
    {
        var results = new Dictionary<string, AssetQuote>(StringComparer.OrdinalIgnoreCase);
        var idMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var asset in assets)
        {
            if (!string.IsNullOrWhiteSpace(asset.CoinGeckoId))
            {
                idMap[asset.CoinGeckoId.Trim().ToLowerInvariant()] = asset.Id;
            }
        }

        if (idMap.Count == 0)
        {
            return results;
        }

        try
        {
            var ids = Uri.EscapeDataString(string.Join(',', idMap.Keys));
            var url = $"{CoinGeckoBaseUrl}/api/v3/simple/price?ids={ids}&vs_currencies=usd&include_24hr_change=true";

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "MoneyOverlay/2.0");

            using var response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

            var now = DateTime.UtcNow;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!idMap.TryGetValue(prop.Name, out var assetId) || prop.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!prop.Value.TryGetProperty("usd", out var usdEl) || !usdEl.TryGetDecimal(out var price) || price <= 0m)
                {
                    continue;
                }

                decimal changePct = 0m;
                if (prop.Value.TryGetProperty("usd_24h_change", out var chgEl) && chgEl.ValueKind == JsonValueKind.Number)
                {
                    changePct = chgEl.GetDecimal();
                }

                results[assetId] = new AssetQuote(
                    AssetId: assetId,
                    Price: price,
                    Change24hPercent: changePct,
                    RawPriceString: price.ToString("0.############################", CultureInfo.InvariantCulture),
                    TimestampUtc: now,
                    Source: "CoinGecko");
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"CoinGecko batch fallback failed: {ex.Message}");
        }

        return results;
    }

    public async Task<IReadOnlyList<OhlcCandle>> FetchKlines15mAsync(
        string symbol,
        int limit = 96,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return [];
        }

        var clampedLimit = Math.Clamp(limit, 1, 1000);
        try
        {
            var url = $"{RestBaseUrl}/api/v3/klines?symbol={Uri.EscapeDataString(symbol.Trim().ToUpperInvariant())}&interval=15m&limit={clampedLimit}";
            using var response = await _httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);

            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var candles = new List<OhlcCandle>(clampedLimit);
            foreach (var row in doc.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 7)
                {
                    continue;
                }

                var openMs = row[0].GetInt64();
                var closeMs = row[6].GetInt64();
                if (!TryParseDecimal(row[2].GetString(), out var high) ||
                    !TryParseDecimal(row[3].GetString(), out var low) ||
                    !TryParseDecimal(row[4].GetString(), out var close) ||
                    high <= 0m || low <= 0m || close <= 0m || high < low)
                {
                    continue;
                }

                candles.Add(new OhlcCandle(
                    OpenTimeUtc: DateTimeOffset.FromUnixTimeMilliseconds(openMs).UtcDateTime,
                    CloseTimeUtc: DateTimeOffset.FromUnixTimeMilliseconds(closeMs).UtcDateTime,
                    High: high,
                    Low: low,
                    Close: close));
            }

            candles.Sort((a, b) => a.OpenTimeUtc.CompareTo(b.OpenTimeUtc));
            return candles;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.Warn($"Binance klines fetch failed for {symbol}: {ex.Message}");
            return [];
        }
    }

    private async Task ReceiveLoopAsync(
        ClientWebSocket ws,
        Dictionary<string, string> symbolToAssetId,
        Action<AssetQuote> onQuote,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var messageStream = new MemoryStream(8192);

        while (ws.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            messageStream.SetLength(0);
            ValueWebSocketReceiveResult result;

            do
            {
                result = await ws.ReceiveAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                messageStream.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType != WebSocketMessageType.Text || messageStream.Length == 0)
            {
                continue;
            }

            var json = Encoding.UTF8.GetString(messageStream.GetBuffer(), 0, (int)messageStream.Length);
            if (TryParseTickerPayload(json, symbolToAssetId, DateTime.UtcNow, out var quote))
            {
                onQuote(quote);
            }
        }
    }

    public static bool TryParseTickerPayload(
        string json,
        IReadOnlyDictionary<string, string> symbolToAssetId,
        DateTime timestampUtc,
        out AssetQuote quote)
    {
        quote = null!;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var data = root.TryGetProperty("data", out var nested) && nested.ValueKind == JsonValueKind.Object
                ? nested
                : root;

            if (!data.TryGetProperty("s", out var symEl) ||
                !data.TryGetProperty("c", out var priceEl))
            {
                return false;
            }

            var symbol = symEl.GetString();
            var rawPrice = priceEl.GetString();
            if (string.IsNullOrWhiteSpace(symbol) ||
                !symbolToAssetId.TryGetValue(symbol, out var assetId) ||
                !TryParseDecimal(rawPrice, out var price) ||
                price <= 0m)
            {
                return false;
            }

            decimal changePct = 0m;
            if (data.TryGetProperty("P", out var chgEl))
            {
                TryParseDecimal(chgEl.GetString(), out changePct);
            }

            quote = new AssetQuote(
                AssetId: assetId,
                Price: price,
                Change24hPercent: changePct,
                RawPriceString: rawPrice,
                TimestampUtc: timestampUtc,
                Source: "Binance-WS");
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseDecimal(string? raw, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return decimal.TryParse(
            raw,
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture,
            out value);
    }
}
