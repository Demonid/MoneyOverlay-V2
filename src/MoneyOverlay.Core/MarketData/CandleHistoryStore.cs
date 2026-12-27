namespace MoneyOverlay.Core.MarketData;

public sealed class CandleHistoryStore
{
    public static readonly TimeSpan RetentionWindow = TimeSpan.FromHours(25);

    private readonly object _sync = new();
    private readonly Dictionary<string, AssetBucket> _buckets = new(StringComparer.OrdinalIgnoreCase);

    public void SeedCandles(string assetId, IEnumerable<OhlcCandle> candles)
    {
        if (string.IsNullOrWhiteSpace(assetId) || candles is null)
        {
            return;
        }

        var key = assetId.Trim().ToUpperInvariant();

        lock (_sync)
        {
            var bucket = GetOrCreateBucketLocked(key);
            var byOpenTime = new Dictionary<DateTime, OhlcCandle>(bucket.Candles.Count + 96);

            foreach (var existing in bucket.Candles)
            {
                byOpenTime[existing.OpenTimeUtc] = existing;
            }

            foreach (var raw in candles)
            {
                if (raw is null || raw.High <= 0m || raw.Low <= 0m || raw.Close <= 0m || raw.High < raw.Low)
                {
                    continue;
                }

                var openUtc = EnsureUtc(raw.OpenTimeUtc);
                var closeUtc = EnsureUtc(raw.CloseTimeUtc);
                if (closeUtc < openUtc)
                {
                    closeUtc = openUtc;
                }

                byOpenTime[openUtc] = new OhlcCandle(openUtc, closeUtc, raw.High, raw.Low, raw.Close);
            }

            var sorted = byOpenTime.Values
                .OrderBy(c => c.OpenTimeUtc)
                .ToList();

            if (sorted.Count > 0)
            {
                var latestCandleTime = sorted[^1].CloseTimeUtc;
                var latestTickTime = bucket.Ticks.Count > 0 ? bucket.Ticks[^1].TimestampUtc : DateTime.MinValue;
                var referenceUtc = latestTickTime > latestCandleTime ? latestTickTime : latestCandleTime;
                var cutoff = referenceUtc - RetentionWindow;

                sorted.RemoveAll(c => c.CloseTimeUtc < cutoff);

                // Never wipe live ticks newer than the latest candle CloseTimeUtc; only prune ticks older than retention cutoff.
                bucket.Ticks.RemoveAll(t => t.TimestampUtc < cutoff && t.TimestampUtc <= latestCandleTime);
            }

            bucket.Candles = sorted;
        }
    }

    public void RecordTick(string assetId, decimal price, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(assetId) || price <= 0m)
        {
            return;
        }

        var key = assetId.Trim().ToUpperInvariant();
        var timestamp = EnsureUtc(utcNow);
        var cutoff = timestamp - RetentionWindow;

        lock (_sync)
        {
            var bucket = GetOrCreateBucketLocked(key);
            bucket.Ticks.Add(new PriceTick(timestamp, price));

            if (bucket.Ticks.Count > 1 && bucket.Ticks[^1].TimestampUtc < bucket.Ticks[^2].TimestampUtc)
            {
                bucket.Ticks.Sort((a, b) => a.TimestampUtc.CompareTo(b.TimestampUtc));
            }

            bucket.Ticks.RemoveAll(t => t.TimestampUtc < cutoff);
        }
    }

    public bool TryGetWindowRange(
        string assetId,
        int windowMinutes,
        DateTime utcNow,
        decimal currentPrice,
        out decimal minPrice,
        out decimal maxPrice)
    {
        var range = GetWindowRange(assetId, windowMinutes, utcNow, currentPrice > 0m ? currentPrice : null);
        if (range is null)
        {
            minPrice = 0m;
            maxPrice = 0m;
            return false;
        }

        minPrice = range.MinPrice;
        maxPrice = range.MaxPrice;
        return true;
    }

    public WindowPriceRange? GetWindowRange(
        string assetId,
        int windowMinutes,
        DateTime utcNow,
        decimal? currentPrice = null)
    {
        if (string.IsNullOrWhiteSpace(assetId) || windowMinutes <= 0)
        {
            return null;
        }

        var key = assetId.Trim().ToUpperInvariant();
        var now = EnsureUtc(utcNow);
        var windowStart = now - TimeSpan.FromMinutes(windowMinutes);

        decimal min = decimal.MaxValue;
        decimal max = decimal.MinValue;
        var hasValue = false;
        var candleCount = 0;
        var tickCount = 0;

        lock (_sync)
        {
            if (_buckets.TryGetValue(key, out var bucket))
            {
                foreach (var candle in bucket.Candles)
                {
                    if (candle.CloseTimeUtc < windowStart || candle.OpenTimeUtc > now)
                    {
                        continue;
                    }

                    if (candle.Low > 0m)
                    {
                        min = Math.Min(min, candle.Low);
                        hasValue = true;
                    }

                    if (candle.High > 0m)
                    {
                        max = Math.Max(max, candle.High);
                        hasValue = true;
                    }

                    candleCount++;
                }

                foreach (var tick in bucket.Ticks)
                {
                    if (tick.TimestampUtc < windowStart || tick.TimestampUtc > now || tick.Price <= 0m)
                    {
                        continue;
                    }

                    min = Math.Min(min, tick.Price);
                    max = Math.Max(max, tick.Price);
                    hasValue = true;
                    tickCount++;
                }
            }
        }

        if (currentPrice.HasValue && currentPrice.Value > 0m)
        {
            min = Math.Min(min, currentPrice.Value);
            max = Math.Max(max, currentPrice.Value);
            hasValue = true;
        }

        return hasValue ? new WindowPriceRange(min, max, candleCount, tickCount) : null;
    }

    public IReadOnlyList<OhlcCandle> GetCandles(string assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return [];
        }

        lock (_sync)
        {
            return _buckets.TryGetValue(assetId.Trim(), out var bucket)
                ? bucket.Candles.ToList()
                : [];
        }
    }

    public IReadOnlyList<PriceTick> GetTicks(string assetId)
    {
        if (string.IsNullOrWhiteSpace(assetId))
        {
            return [];
        }

        lock (_sync)
        {
            return _buckets.TryGetValue(assetId.Trim(), out var bucket)
                ? bucket.Ticks.ToList()
                : [];
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            _buckets.Clear();
        }
    }

    private AssetBucket GetOrCreateBucketLocked(string normalizedKey)
    {
        if (!_buckets.TryGetValue(normalizedKey, out var bucket))
        {
            bucket = new AssetBucket();
            _buckets[normalizedKey] = bucket;
        }

        return bucket;
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private sealed class AssetBucket
    {
        public List<OhlcCandle> Candles { get; set; } = [];
        public List<PriceTick> Ticks { get; } = [];
    }
}
