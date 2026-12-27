using System.Text.Json;
using MoneyOverlay.Core.MarketData;
using Xunit;

namespace MoneyOverlay.Core.Tests;

public class CandleHistoryStoreTests
{
    [Fact]
    public void SeedCandles_DoesNotWipeNewerLiveTicks()
    {
        var store = new CandleHistoryStore();
        var baseTime = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        // Live ticks recorded AFTER the candle's CloseTimeUtc.
        store.RecordTick("BTC", 95100m, baseTime.AddMinutes(20));
        store.RecordTick("BTC", 95400m, baseTime.AddMinutes(22));

        // Seed candles ending at baseTime + 15m (older than the live ticks).
        store.SeedCandles("BTC",
        [
            new OhlcCandle(
                OpenTimeUtc: baseTime,
                CloseTimeUtc: baseTime.AddMinutes(15),
                High: 95200m,
                Low: 94800m,
                Close: 95000m)
        ]);

        var ticks = store.GetTicks("BTC");
        Assert.Equal(2, ticks.Count);
        Assert.Equal(95100m, ticks[0].Price);
        Assert.Equal(95400m, ticks[1].Price);
        Assert.Single(store.GetCandles("BTC"));
    }

    [Fact]
    public void GetWindowRange_MergesCandlesTicksAndCurrentPriceForTrueHighLow()
    {
        var store = new CandleHistoryStore();
        var now = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        // Outside the 60-minute window (should be ignored).
        store.SeedCandles("ETH",
        [
            new OhlcCandle(now.AddMinutes(-120), now.AddMinutes(-105), High: 4000m, Low: 2000m, Close: 3100m),
            // Partially intersects the 60m window (closes at -55m).
            new OhlcCandle(now.AddMinutes(-70), now.AddMinutes(-55), High: 3250m, Low: 3050m, Close: 3150m),
            // Inside the 60m window.
            new OhlcCandle(now.AddMinutes(-45), now.AddMinutes(-30), High: 3200m, Low: 3080m, Close: 3190m)
        ]);

        // Tick inside window creates new high.
        store.RecordTick("ETH", 3310m, now.AddMinutes(-10));
        // Tick outside window should be ignored.
        store.RecordTick("ETH", 9999m, now.AddMinutes(-90));

        // Current price creates new low.
        var range = store.GetWindowRange("ETH", windowMinutes: 60, utcNow: now, currentPrice: 3010m);

        Assert.NotNull(range);
        Assert.Equal(3010m, range.MinPrice);
        Assert.Equal(3310m, range.MaxPrice);
        Assert.Equal(2, range.CandleCount);
        Assert.Equal(1, range.TickCount);
    }

    [Fact]
    public void RecordTick_PrunesTicksOlderThan25Hours()
    {
        var store = new CandleHistoryStore();
        var start = new DateTime(2026, 12, 26, 0, 0, 0, DateTimeKind.Utc);

        store.RecordTick("SOL", 150m, start);
        store.RecordTick("SOL", 155m, start.AddHours(1));
        store.RecordTick("SOL", 160m, start.AddHours(25).AddMinutes(1));

        var ticks = store.GetTicks("SOL");
        Assert.Equal(2, ticks.Count);
        Assert.Equal(155m, ticks[0].Price);
        Assert.Equal(160m, ticks[1].Price);
    }

    [Fact]
    public void TryGetWindowRange_ReturnsFalseWhenEmpty()
    {
        var store = new CandleHistoryStore();
        var found = store.TryGetWindowRange(
            "NDX",
            windowMinutes: 15,
            utcNow: DateTime.UtcNow,
            currentPrice: 0m,
            out var minPrice,
            out var maxPrice);

        Assert.False(found);
        Assert.Equal(0m, minPrice);
        Assert.Equal(0m, maxPrice);
    }

    [Fact]
    public void YahooParseIntradayCandles_SkipsNullEntriesAndSorts()
    {
        const string sampleJson = """
        {
          "chart": {
            "result": [
              {
                "timestamp": [1735300800, 1735299900, 1735301700],
                "indicators": {
                  "quote": [
                    {
                      "high": [21050.5, null, 21100.0],
                      "low": [20980.0, 20900.0, 21010.0],
                      "close": [21020.0, 20950.0, 21090.0]
                    }
                  ]
                }
              }
            ]
          }
        }
        """;

        using var doc = JsonDocument.Parse(sampleJson);
        var candles = YahooMarketClient.ParseIntradayCandles(doc.RootElement);

        Assert.Equal(2, candles.Count);
        Assert.True(candles[0].OpenTimeUtc < candles[1].OpenTimeUtc);
        Assert.Equal(21050.5m, candles[0].High);
        Assert.Equal(21010.0m, candles[1].Low);
    }

    [Fact]
    public void BinanceTryParseTickerPayload_ParsesCombinedStreamMessage()
    {
        const string payload = """
        {"stream":"pepeusdt@ticker","data":{"s":"PEPEUSDT","c":"0.00000427","P":"-5.12"}}
        """;
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["PEPEUSDT"] = "PEPE"
        };
        var ts = new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc);

        var ok = BinanceMarketClient.TryParseTickerPayload(payload, map, ts, out var quote);

        Assert.True(ok);
        Assert.Equal("PEPE", quote.AssetId);
        Assert.Equal(0.00000427m, quote.Price);
        Assert.Equal("0.00000427", quote.RawPriceString);
        Assert.Equal(-5.12m, quote.Change24hPercent);
        Assert.Equal("Binance-WS", quote.Source);
    }
}
