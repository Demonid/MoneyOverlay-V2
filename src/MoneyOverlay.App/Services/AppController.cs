using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using MoneyOverlay.App.Audio;
using MoneyOverlay.App.Interop;
using MoneyOverlay.App.Themes;
using MoneyOverlay.App.Tray;
using MoneyOverlay.App.Views;
using MoneyOverlay.Core.Alerts;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;
using MoneyOverlay.Core.Logging;
using MoneyOverlay.Core.MarketData;

namespace MoneyOverlay.App.Services;

/// <summary>
/// Central application orchestrator connecting config storage, market data orchestration,
/// alert engine, audio synthesizer, overlay HUD, dashboard window, alarm popup, tray icon, and updater.
/// </summary>
public sealed class AppController : IDisposable
{
    private const int MaxHistoryItems = 100;

    private readonly FileLogger _logger;
    private readonly AtomicConfigStore _configStore;
    private readonly MarketDataOrchestrator _orchestrator;
    private readonly AlertEngine _alertEngine;
    private readonly AlarmAudioService _audioService;
    private readonly AppUpdateService _updateService;
    private readonly StartupRegistryService _startupService;
    private readonly TrayIconService _trayService;
    private readonly CancellationTokenSource _shutdownCts = new();
    private readonly object _historySync = new();
    private readonly List<AlertHistoryItem> _alertHistory = [];

    private OverlayConfig _config;
    private IReadOnlyDictionary<string, AssetDefinition> _catalog;
    private OverlayWindow? _overlayWindow;
    private AlarmPopupWindow? _alarmPopup;
    private DashboardWindow? _dashboardWindow;
    private Dispatcher? _uiDispatcher;
    private bool _started;
    private bool _disposed;

    public AppController()
    {
        _logger = new FileLogger();
        _configStore = new AtomicConfigStore(logger: _logger);
        _config = _configStore.Load();
        _catalog = AssetCatalog.ToDictionary(_config);

        _orchestrator = new MarketDataOrchestrator(_logger);
        _alertEngine = new AlertEngine();
        _audioService = new AlarmAudioService((msg, ex) => _logger.Error(msg, ex));
        _updateService = new AppUpdateService(
            msg => _logger.Info(msg),
            (msg, ex) => _logger.Error(msg, ex));
        _startupService = new StartupRegistryService();
        _trayService = new TrayIconService((msg, ex) => _logger.Error(msg, ex));
    }

    public IAppLogger Logger => _logger;
    public OverlayConfig Config => _config;
    public MarketDataOrchestrator Orchestrator => _orchestrator;
    public AlertEngine AlertEngine => _alertEngine;
    public AlarmAudioService AudioService => _audioService;
    public AppUpdateService UpdateService => _updateService;
    public StartupRegistryService StartupService => _startupService;
    public AtomicConfigStore ConfigStore => _configStore;

    public event EventHandler? StateChanged;
    public event EventHandler? QuotesRefreshed;
    public event EventHandler? HistoryChanged;
    public event EventHandler<bool>? RingingChanged;
    public event EventHandler<UpdateCheckResult>? StartupUpdateAvailable;

    public bool IsOverlayLocked => _overlayWindow?.ViewModel.IsLocked ?? true;
    public bool IsOverlaySleepMode => _overlayWindow?.ViewModel.IsSleepMode ?? false;
    public bool IsOverlayHidden => _overlayWindow?.ViewModel.IsOverlayHidden ?? false;
    public bool IsRinging => _audioService.IsRinging;
    public IReadOnlyList<string> HotkeyWarnings => _overlayWindow?.HotkeyWarnings ?? [];

    public IReadOnlyDictionary<string, AssetDefinition> GetCatalog() => _catalog;

    public IReadOnlyList<AlertHistoryItem> GetAlertHistory()
    {
        lock (_historySync)
        {
            return [.. _alertHistory];
        }
    }

    public void ClearAlertHistory()
    {
        lock (_historySync)
        {
            _alertHistory.Clear();
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Start(bool startMinimized)
    {
        if (_started || _disposed)
        {
            return;
        }

        _started = true;
        _uiDispatcher = Application.Current.Dispatcher;

        _logger.Info("Money Overlay V2 starting.");

        // Ensure base Fluent styles & selected theme are loaded before creating windows.
        ThemeManager.EnsureBaseStylesLoaded();
        ThemeManager.ApplyTheme(_config.Theme);

        // Sync startup registry state with actual OS entry.
        _config.StartWithWindows = _startupService.IsEnabled();

        // Create AlarmPopupWindow (hidden until an alert triggers).
        _alarmPopup = new AlarmPopupWindow();
        _alarmPopup.SilenceRequested += (_, _) => SilenceAlarm();
        _alarmPopup.OpenAlarmsRequested += (_, _) => OpenDashboard(initialTabIndex: 1);

        // Create OverlayWindow.
        _overlayWindow = new OverlayWindow();
        _overlayWindow.PositionOrScaleChanged += OnOverlayPositionOrScaleChanged;
        _overlayWindow.HotkeyPressed += OnOverlayHotkeyPressed;
        _overlayWindow.LockStateChanged += _ => SyncTrayAndDashboardState();
        _overlayWindow.SleepStateChanged += _ => SyncTrayAndDashboardState();
        _overlayWindow.VisibilityStateChanged += _ => SyncTrayAndDashboardState();
        _overlayWindow.ApplyConfig(_config, reposition: true);
        _overlayWindow.Show();

        // Audio ringing updates.
        _audioService.RingingChanged += OnAudioRingingChanged;

        // Tray icon.
        _trayService.Initialize();
        _trayService.OpenDashboardRequested += (_, _) => OpenDashboard(initialTabIndex: 0);
        _trayService.ConfigureAlarmsRequested += (_, _) => OpenDashboard(initialTabIndex: 1);
        _trayService.SilenceAlarmRequested += (_, _) => SilenceAlarm();
        _trayService.ToggleLockRequested += (_, _) => _overlayWindow?.ToggleLockMode();
        _trayService.ToggleSleepRequested += (_, _) => _overlayWindow?.ToggleSleepMode();
        _trayService.ToggleVisibilityRequested += (_, _) => _overlayWindow?.ToggleVisibility();
        _trayService.RefreshNowRequested += (_, _) => _ = RefreshNowAsync(forceCandleSeed: true);
        _trayService.ExitRequested += (_, _) => RequestShutdown();
        SyncTrayAndDashboardState();

        // Market data orchestrator.
        _orchestrator.QuoteUpdated += OnOrchestratorQuoteUpdated;
        _orchestrator.SnapshotUpdated += OnOrchestratorSnapshotUpdated;
        _orchestrator.HealthChanged += OnOrchestratorHealthChanged;
        _orchestrator.Start(_config);

        if (!startMinimized)
        {
            OpenDashboard(initialTabIndex: 0);
        }

        // Quiet background update check after a 15-second startup delay.
        _ = RunDelayedStartupUpdateCheckAsync(_shutdownCts.Token);
    }

    public void OpenDashboard(int initialTabIndex = 0)
    {
        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (_dashboardWindow is null)
            {
                _dashboardWindow = new DashboardWindow(this);
            }

            _dashboardWindow.SelectTab(initialTabIndex);
            if (!_dashboardWindow.IsVisible)
            {
                _dashboardWindow.Show();
            }

            if (_dashboardWindow.WindowState == WindowState.Minimized)
            {
                _dashboardWindow.WindowState = WindowState.Normal;
            }

            _dashboardWindow.Activate();
            _dashboardWindow.RefreshAllData();
        });
    }

    public void SaveAndApplyConfig(bool repositionOverlay = false, bool refreshMarketData = false)
    {
        _config.Normalize();
        _catalog = AssetCatalog.ToDictionary(_config);
        _configStore.Save(_config);

        ThemeManager.ApplyTheme(_config.Theme);
        _orchestrator.ApplyConfig(_config);

        RunOnUi(() =>
        {
            _overlayWindow?.ApplyConfig(_config, reposition: repositionOverlay);
            _overlayWindow?.UpdateQuotes(_orchestrator.LatestQuotes.Values);
            SyncTrayAndDashboardState();
        });

        if (refreshMarketData)
        {
            _ = RefreshNowAsync(forceCandleSeed: true);
        }
    }

    public void UpdateHideHotkey(uint modifiers, uint vk, string display)
    {
        _config.HideHotkeyModifiers = modifiers;
        _config.HideHotkeyVk = vk;
        _config.HideHotkeyDisplay = display;
        _configStore.Save(_config);

        RunOnUi(() =>
        {
            _overlayWindow?.UpdateHideHotkey(modifiers, vk, display);
            SyncTrayAndDashboardState();
        });
    }

    public async Task RefreshNowAsync(bool forceCandleSeed = false)
    {
        try
        {
            await _orchestrator.RefreshNowAsync(forceCandleSeed, _shutdownCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Expected during shutdown.
        }
        catch (Exception ex)
        {
            _logger.Error("Manual refresh failed.", ex);
        }
    }

    public void ToggleOverlayLock()
    {
        RunOnUi(() => _overlayWindow?.ToggleLockMode());
    }

    public void ToggleOverlaySleep()
    {
        RunOnUi(() => _overlayWindow?.ToggleSleepMode());
    }

    public void ToggleOverlayVisibility()
    {
        RunOnUi(() => _overlayWindow?.ToggleVisibility());
    }

    public void SilenceAlarm()
    {
        _audioService.StopAlarm();
        RunOnUi(() => _alarmPopup?.ClearAndHide());
        SyncTrayAndDashboardState();
    }

    public void ResetDefaults()
    {
        bool keepStartup = _startupService.IsEnabled();
        _config = OverlayConfig.CreateDefault();
        _config.StartWithWindows = keepStartup;
        _alertEngine.ResetCooldowns();
        SaveAndApplyConfig(repositionOverlay: true, refreshMarketData: true);
        _logger.Info("Configuration reset to defaults.");
    }

    public void OpenConfigFolder()
    {
        OpenFolder(Path.GetDirectoryName(_configStore.FilePath));
    }

    public void OpenLogsFolder()
    {
        OpenFolder(Path.GetDirectoryName(_logger.LogFilePath));
    }

    public void RequestShutdown()
    {
        RunOnUi(() =>
        {
            _logger.Info("Money Overlay V2 shutting down.");
            Dispose();
            Application.Current?.Shutdown();
        });
    }

    private void OnOverlayPositionOrScaleChanged(double? customX, double? customY, string? monitorDeviceName, double scale)
    {
        _config.CustomX = customX;
        _config.CustomY = customY;
        _config.MonitorDeviceName = monitorDeviceName;
        _config.Scale = scale;
        _config.Normalize();
        _configStore.Save(_config);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnOverlayHotkeyPressed(OverlayHotkeyAction action)
    {
        switch (action)
        {
            case OverlayHotkeyAction.ToggleLockMove:
                ToggleOverlayLock();
                break;
            case OverlayHotkeyAction.ToggleSleepMode:
                ToggleOverlaySleep();
                break;
            case OverlayHotkeyAction.ToggleVisibility:
                ToggleOverlayVisibility();
                break;
            case OverlayHotkeyAction.SilenceAlarm:
                SilenceAlarm();
                break;
        }
    }

    private void OnAudioRingingChanged(object? sender, bool isRinging)
    {
        RunOnUi(() =>
        {
            RingingChanged?.Invoke(this, isRinging);
            SyncTrayAndDashboardState();
        });
    }

    private void OnOrchestratorQuoteUpdated(AssetQuote quote)
    {
        EvaluateAlerts();

        RunOnUi(() =>
        {
            _overlayWindow?.UpdateQuotes([quote]);
            QuotesRefreshed?.Invoke(this, EventArgs.Empty);
        });
    }

    private void OnOrchestratorSnapshotUpdated(IReadOnlyDictionary<string, AssetQuote> quotes)
    {
        EvaluateAlerts();

        RunOnUi(() =>
        {
            _overlayWindow?.UpdateQuotes(quotes.Values);
            _overlayWindow?.SetConnectionState(
                _orchestrator.BinanceWsConnected,
                _orchestrator.ProviderHealthSummary,
                _orchestrator.LastSyncUtc);
            QuotesRefreshed?.Invoke(this, EventArgs.Empty);
            SyncTrayAndDashboardState();
        });
    }

    private void OnOrchestratorHealthChanged(bool wsConnected, string summary)
    {
        RunOnUi(() =>
        {
            _overlayWindow?.SetConnectionState(wsConnected, summary, _orchestrator.LastSyncUtc);
            SyncTrayAndDashboardState();
        });
    }

    private void EvaluateAlerts()
    {
        if (_disposed)
        {
            return;
        }

        AlertEvaluationResult result;
        try
        {
            result = _alertEngine.Evaluate(
                _config,
                _catalog,
                _orchestrator.LatestQuotes,
                _orchestrator.History);
        }
        catch (Exception ex)
        {
            _logger.Error("AlertEngine evaluation failed.", ex);
            return;
        }

        if (result.ConfigMutated)
        {
            _configStore.Save(_config);
        }

        if (result.Signals.Count == 0)
        {
            return;
        }

        lock (_historySync)
        {
            foreach (var signal in result.Signals)
            {
                _alertHistory.Insert(0, AlertHistoryItem.FromSignal(signal));
            }

            if (_alertHistory.Count > MaxHistoryItems)
            {
                _alertHistory.RemoveRange(MaxHistoryItems, _alertHistory.Count - MaxHistoryItems);
            }
        }

        RunOnUi(() =>
        {
            if (_disposed)
            {
                return;
            }

            foreach (var signal in result.Signals)
            {
                string accentHex = signal.Kind switch
                {
                    AlertSignalKind.VolatilityDipBuy or AlertSignalKind.PriceAlarmBelow => "#10B981",
                    _ => "#EF4444"
                };

                string badge = signal.ChangePercent.HasValue
                    ? $"{signal.TriggerPriceDisplay}  ({signal.ChangePercent.Value:+0.00;-0.00;0.00}%)"
                    : signal.TriggerPriceDisplay;

                _alarmPopup?.AddAlert(signal.Title, signal.Message, badge, accentHex);
            }

            _audioService.StartAlarmLoop(_config.AlarmSoundStyle, _config.AlarmVolume);
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            SyncTrayAndDashboardState();
        });
    }

    private async Task RunDelayedStartupUpdateCheckAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            if (!_updateService.IsInstalled)
            {
                return;
            }

            var result = await _updateService.CheckForUpdatesAsync(ct).ConfigureAwait(false);
            if (result.UpdateAvailable)
            {
                RunOnUi(() => StartupUpdateAvailable?.Invoke(this, result));
            }
        }
        catch (OperationCanceledException)
        {
            // Normal on shutdown.
        }
        catch (Exception ex)
        {
            _logger.Error("Delayed startup update check failed.", ex);
        }
    }

    private void SyncTrayAndDashboardState()
    {
        _trayService.UpdateState(
            isRinging: _audioService.IsRinging,
            isLocked: IsOverlayLocked,
            isSleepMode: IsOverlaySleepMode,
            isHidden: IsOverlayHidden,
            statusTooltip: _orchestrator.ProviderHealthSummary);

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OpenFolder(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(folderPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = folderPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to open folder '{folderPath}'.", ex);
        }
    }

    private void RunOnUi(Action action)
    {
        var dispatcher = _uiDispatcher ?? Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        if (dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shutdownCts.Cancel();

        _orchestrator.QuoteUpdated -= OnOrchestratorQuoteUpdated;
        _orchestrator.SnapshotUpdated -= OnOrchestratorSnapshotUpdated;
        _orchestrator.HealthChanged -= OnOrchestratorHealthChanged;
        _orchestrator.Dispose();

        _audioService.RingingChanged -= OnAudioRingingChanged;
        _audioService.Dispose();

        _trayService.Dispose();

        if (_dashboardWindow is not null)
        {
            _dashboardWindow.ForceClose();
            _dashboardWindow = null;
        }

        if (_alarmPopup is not null)
        {
            _alarmPopup.ForceClose();
            _alarmPopup = null;
        }

        if (_overlayWindow is not null)
        {
            _overlayWindow.PositionOrScaleChanged -= OnOverlayPositionOrScaleChanged;
            _overlayWindow.HotkeyPressed -= OnOverlayHotkeyPressed;
            _overlayWindow.Dispose();
            _overlayWindow.Close();
            _overlayWindow = null;
        }

        _shutdownCts.Dispose();
    }
}
