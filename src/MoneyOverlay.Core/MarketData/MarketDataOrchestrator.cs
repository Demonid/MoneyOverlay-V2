using System.Collections.Concurrent;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;
using MoneyOverlay.Core.Logging;

namespace MoneyOverlay.Core.MarketData;

public sealed class MarketDataOrchestrator : IDisposable
{
    public static readonly TimeSpan CandleSeedThrottle = TimeSpan.FromMinutes(5);

    private readonly IAppLogger _logger;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly BinanceMarketClient _binanceClient;
    private readonly YahooMarketClient _yahooClient;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly object _lifecycleSync = new();

    private CancellationTokenSource? _runCts;
    private CancellationTokenSource? _wsCts;
    private Task? _pollLoopTask;
    private Task? _wsTask;

    private IReadOnlyList<AssetDefinition> _activeAssets = [];
    private string _activeBinanceSignature = string.Empty;
    private int _intervalSeconds = 10;
    private DateTime _lastCandleSeedUtc = DateTime.MinValue;
    private bool _binanceWsConnected;
    private bool _disposed;

    public ConcurrentDictionary<string, AssetQuote> LatestQuotes { get; } = new(StringComparer.OrdinalIgnoreCase);
    public CandleHistoryStore History { get; } = new();

    public bool BinanceWsConnected => Volatile.Read(ref _binanceWsConnected);
    public DateTime? LastSyncUtc { get; private set; }
    public string ProviderHealthSummary { get; private set; } = "Iniciando...";

    public event Action<AssetQuote>? QuoteUpdated;
    public event Action<IReadOnlyDictionary<string, AssetQuote>>? SnapshotUpdated;
    public event Action<bool, string>? HealthChanged;

    public MarketDataOrchestrator(IAppLogger? logger = null, HttpClient? httpClient = null)
    {
        _logger = logger ?? NullLogger.Instance;

        if (httpClient is null)
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = System.Net.DecompressionMethods.All
            };
            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(12)
            };
            _ownsHttpClient = true;
        }
        else
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }

        _binanceClient = new BinanceMarketClient(_httpClient, _logger);
        _yahooClient = new YahooMarketClient(_httpClient, _binanceClient, _logger);
    }

    public void Start(OverlayConfig config)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(config);

        lock (_lifecycleSync)
        {
            if (_runCts is not null)
            {
                ApplyConfigLocked(config);
                return;
            }

            _runCts = new CancellationTokenSource();
            ApplyConfigLocked(config);
            _pollLoopTask = Task.Run(() => RunPollingLoopAsync(_runCts.Token));
        }
    }

    public void ApplyConfig(OverlayConfig config)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(config);

        lock (_lifecycleSync)
        {
            ApplyConfigLocked(config);
        }
    }

    public async Task RefreshNowAsync(bool forceCandleSeed = false, CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        if (!await _refreshGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            _logger.Debug("RefreshNowAsync skipped: refresh already in progress.");
            return;
        }

        try
        {
            IReadOnlyList<AssetDefinition> snapshotAssets;
            lock (_lifecycleSync)
            {
                snapshotAssets = _activeAssets;
            }

            if (snapshotAssets.Count == 0)
            {
                return;
            }

            var binanceAssets = snapshotAssets.Where(a => a.Provider == MarketProviderKind.Binance).ToList();
            var yahooAssets = snapshotAssets.Where(a => a.Provider != MarketProviderKind.Binance).ToList();

            var tasks = new List<Task<Dictionary<string, AssetQuote>>>(2);

            if (binanceAssets.Count > 0 && !BinanceWsConnected)
            {
                tasks.Add(_binanceClient.FetchBatchTickersAsync(binanceAssets, cancellationToken));
            }

            if (yahooAssets.Count > 0)
            {
                tasks.Add(_yahooClient.FetchQuotesAsync(yahooAssets, cancellationToken));
            }

            if (tasks.Count > 0)
            {
                var results = await Task.WhenAll(tasks).ConfigureAwait(false);
                var now = DateTime.UtcNow;
                var updatedAny = false;

                foreach (var dict in results)
                {
                    foreach (var quote in dict.Values)
                    {
                        ApplyQuote(quote);
                        updatedAny = true;
                    }
                }

                if (updatedAny)
                {
                    LastSyncUtc = now;
                    SnapshotUpdated?.Invoke(new Dictionary<string, AssetQuote>(LatestQuotes, StringComparer.OrdinalIgnoreCase));
                }
            }

            var shouldSeedCandles = forceCandleSeed ||
                                    _lastCandleSeedUtc == DateTime.MinValue ||
                                    DateTime.UtcNow - _lastCandleSeedUtc >= CandleSeedThrottle;

            if (shouldSeedCandles)
            {
                await SeedCandlesAsync(binanceAssets, yahooAssets, cancellationToken).ConfigureAwait(false);
                _lastCandleSeedUtc = DateTime.UtcNow;
            }

            UpdateHealthSummary();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Normal shutdown cancellation
        }
        catch (Exception ex)
        {
            _logger.Error("MarketDataOrchestrator refresh failed.", ex);
            UpdateHealthSummary("Error de red");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public async Task StopAsync()
    {
        CancellationTokenSource? runCts;
        CancellationTokenSource? wsCts;
        Task? pollTask;
        Task? wsTask;

        lock (_lifecycleSync)
        {
            runCts = _runCts;
            wsCts = _wsCts;
            pollTask = _pollLoopTask;
            wsTask = _wsTask;
            _runCts = null;
            _wsCts = null;
            _pollLoopTask = null;
            _wsTask = null;
        }

        try
        {
            wsCts?.Cancel();
            runCts?.Cancel();
        }
        catch (ObjectDisposedException ex)
        {
            _logger.Debug($"CancellationTokenSource already disposed during StopAsync: {ex.Message}");
        }

        var pending = new List<Task>(2);
        if (wsTask is not null) pending.Add(wsTask);
        if (pollTask is not null) pending.Add(pollTask);

        if (pending.Count > 0)
        {
            try
            {
                await Task.WhenAll(pending).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
            catch (Exception ex)
            {
                _logger.Warn($"Error awaiting background market tasks: {ex.Message}");
            }
        }

        wsCts?.Dispose();
        runCts?.Dispose();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            StopAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.Warn($"MarketDataOrchestrator Dispose shutdown warning: {ex.Message}");
        }

        _refreshGate.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private void ApplyConfigLocked(OverlayConfig config)
    {
        _intervalSeconds = Math.Clamp(config.IntervalSeconds, 2, 300);

        var allAssets = AssetCatalog.ToDictionary(config);
        var activeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in config.EnabledAssetIds)
        {
            activeIds.Add(id);
        }

        foreach (var alarm in config.Alarms)
        {
            if (alarm.Enabled && !alarm.Triggered && !string.IsNullOrWhiteSpace(alarm.AssetId))
            {
                activeIds.Add(alarm.AssetId);
            }
        }

        if (config.Volatility.Enabled)
        {
            foreach (var id in config.Volatility.MonitoredAssetIds)
            {
                activeIds.Add(id);
            }
        }

        _activeAssets = activeIds
            .Select(id => allAssets.TryGetValue(id, out var def) ? def : null)
            .Where(def => def is not null)
            .Cast<AssetDefinition>()
            .OrderBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var binanceAssets = _activeAssets
            .Where(a => a.Provider == MarketProviderKind.Binance && !string.IsNullOrWhiteSpace(a.PrimarySymbol))
            .OrderBy(a => a.PrimarySymbol, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var newSignature = string.Join('|', binanceAssets.Select(a => $"{a.Id}:{a.PrimarySymbol.ToUpperInvariant()}"));

        if (_runCts is not null && !string.Equals(newSignature, _activeBinanceSignature, StringComparison.Ordinal))
        {
            _activeBinanceSignature = newSignature;
            RestartBinanceWebSocketLocked(binanceAssets, _runCts.Token);
        }
    }

    private void RestartBinanceWebSocketLocked(
        IReadOnlyList<AssetDefinition> binanceAssets,
        CancellationToken parentToken)
    {
        var previousWsCts = _wsCts;
        var previousWsTask = _wsTask;

        _wsCts = null;
        _wsTask = null;

        if (previousWsCts is not null)
        {
            previousWsCts.Cancel();
            _ = DisposePreviousWsAsync(previousWsCts, previousWsTask);
        }

        if (binanceAssets.Count == 0)
        {
            SetBinanceWsConnected(false);
            return;
        }

        var nextWsCts = CancellationTokenSource.CreateLinkedTokenSource(parentToken);
        _wsCts = nextWsCts;
        _wsTask = Task.Run(() => _binanceClient.RunCombinedStreamAsync(
            binanceAssets,
            onQuote: quote =>
            {
                ApplyQuote(quote);
                LastSyncUtc = DateTime.UtcNow;
            },
            onConnectionChanged: SetBinanceWsConnected,
            cancellationToken: nextWsCts.Token));
    }

    private async Task DisposePreviousWsAsync(CancellationTokenSource cts, Task? task)
    {
        try
        {
            if (task is not null)
            {
                await task.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on WS restart
        }
        catch (Exception ex)
        {
            _logger.Warn($"Previous Binance WS task exited with error: {ex.Message}");
        }
        finally
        {
            cts.Dispose();
        }
    }

    private async Task RunPollingLoopAsync(CancellationToken cancellationToken)
    {
        await RefreshNowAsync(forceCandleSeed: true, cancellationToken).ConfigureAwait(false);

        while (!cancellationToken.IsCancellationRequested)
        {
            int delaySeconds;
            lock (_lifecycleSync)
            {
                delaySeconds = _intervalSeconds;
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(delaySeconds), cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            await RefreshNowAsync(forceCandleSeed: false, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task SeedCandlesAsync(
        IReadOnlyList<AssetDefinition> binanceAssets,
        IReadOnlyList<AssetDefinition> yahooAssets,
        CancellationToken cancellationToken)
    {
        using var throttle = new SemaphoreSlim(4, 4);
        var tasks = new List<Task>(binanceAssets.Count + yahooAssets.Count);

        foreach (var asset in binanceAssets)
        {
            tasks.Add(Task.Run(async () =>
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var candles = await _binanceClient.FetchKlines15mAsync(asset.PrimarySymbol, 96, cancellationToken)
                        .ConfigureAwait(false);
                    if (candles.Count > 0)
                    {
                        History.SeedCandles(asset.Id, candles);
                    }
                }
                finally
                {
                    throttle.Release();
                }
            }, cancellationToken));
        }

        foreach (var asset in yahooAssets)
        {
            tasks.Add(Task.Run(async () =>
            {
                await throttle.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var candles = await _yahooClient.FetchIntradayCandles15mAsync(asset, cancellationToken)
                        .ConfigureAwait(false);
                    if (candles.Count > 0)
                    {
                        History.SeedCandles(asset.Id, candles);
                    }
                }
                finally
                {
                    throttle.Release();
                }
            }, cancellationToken));
        }

        if (tasks.Count > 0)
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
    }

    private void ApplyQuote(AssetQuote quote)
    {
        LatestQuotes[quote.AssetId] = quote;
        History.RecordTick(quote.AssetId, quote.Price, quote.EffectiveTimestampUtc);
        QuoteUpdated?.Invoke(quote);
    }

    private void SetBinanceWsConnected(bool connected)
    {
        var previous = Volatile.Read(ref _binanceWsConnected);
        Volatile.Write(ref _binanceWsConnected, connected);

        if (previous != connected)
        {
            UpdateHealthSummary();
        }
    }

    private void UpdateHealthSummary(string? overrideText = null)
    {
        var summary = overrideText ?? (BinanceWsConnected
            ? "WS en vivo • REST activo"
            : "REST fallback activo");
        ProviderHealthSummary = summary;
        HealthChanged?.Invoke(BinanceWsConnected, summary);
    }
}
