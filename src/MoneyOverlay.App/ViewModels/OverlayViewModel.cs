using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;

namespace MoneyOverlay.App.ViewModels;

/// <summary>
/// ViewModel orchestrating active overlay tiles, Dynamic Pill collapsed rotation,
/// layout mode, appearance settings, and live market connection state.
/// </summary>
public sealed partial class OverlayViewModel : ObservableObject, IDisposable
{
    private readonly Dictionary<string, AssetTileViewModel> _tilesById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, AssetQuote> _latestQuotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _pinnedAssetIds = [];
    private readonly DispatcherTimer _pillRotationTimer;

    private int _rotationOffset;
    private bool _disposed;

    public ObservableCollection<AssetTileViewModel> ActiveTiles { get; } = [];
    public ObservableCollection<AssetTileViewModel> CollapsedPillTiles { get; } = [];
    public ObservableCollection<AssetTileViewModel> SleepTiles { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillCollapsed))]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillExpanded))]
    [NotifyPropertyChangedFor(nameof(ShowExpandedView))]
    [NotifyPropertyChangedFor(nameof(IsHorizontalLayout))]
    [NotifyPropertyChangedFor(nameof(IsVerticalLayout))]
    [NotifyPropertyChangedFor(nameof(IsGridLayout))]
    [NotifyPropertyChangedFor(nameof(GridColumns))]
    private OverlayLayoutMode _layoutMode = OverlayLayoutMode.DynamicPill;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillCollapsed))]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillExpanded))]
    [NotifyPropertyChangedFor(nameof(ShowExpandedView))]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isLocked = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillCollapsed))]
    [NotifyPropertyChangedFor(nameof(IsDynamicPillExpanded))]
    [NotifyPropertyChangedFor(nameof(ShowExpandedView))]
    [NotifyPropertyChangedFor(nameof(ShowCompactHeader))]
    private bool _isSleepMode;

    [ObservableProperty]
    private bool _isOverlayHidden;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompactHeader))]
    private bool _minimalistMode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompactHeader))]
    private bool _showHeader = true;

    [ObservableProperty]
    private bool _showChangeBadges = true;

    [ObservableProperty]
    private bool _showIcons = true;

    [ObservableProperty]
    private bool _flashOnUpdate = true;

    [ObservableProperty]
    private double _scale = 1.0;

    [ObservableProperty]
    private double _opacity = 0.92;

    [ObservableProperty]
    private bool _pillExpandOnHover = true;

    [ObservableProperty]
    private bool _pillRotateAssets = true;

    [ObservableProperty]
    private int _pillRotateSeconds = 5;

    [ObservableProperty]
    private bool _autoFadeOnMouseHover;

    [ObservableProperty]
    private double _hoverFadeOpacity = 0.14;

    [ObservableProperty]
    private bool _autoPeekOnEdgeHover;

    [ObservableProperty]
    private PepeFormatMode _pepeFormat = PepeFormatMode.Digits;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionStateKey))]
    private bool _binanceWsConnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionStateKey))]
    private bool _hasAnyData;

    [ObservableProperty]
    private string _statusTooltip = "Conectando a mercados...";

    [ObservableProperty]
    private string _lastSyncText = "—";

    [ObservableProperty]
    private string _hideHotkeyDisplay = "Ctrl+Alt+H";

    public bool IsDynamicPillCollapsed =>
        LayoutMode == OverlayLayoutMode.DynamicPill && !IsExpanded && !IsSleepMode;

    public bool IsDynamicPillExpanded =>
        LayoutMode == OverlayLayoutMode.DynamicPill && IsExpanded && !IsSleepMode;

    public bool ShowExpandedView =>
        !IsSleepMode && (LayoutMode != OverlayLayoutMode.DynamicPill || IsExpanded);

    public bool ShowCompactHeader =>
        ShowHeader && !MinimalistMode && !IsSleepMode;

    public bool IsHorizontalLayout => LayoutMode == OverlayLayoutMode.Horizontal;
    public bool IsVerticalLayout => LayoutMode == OverlayLayoutMode.Vertical;
    public bool IsGridLayout => LayoutMode is OverlayLayoutMode.Grid or OverlayLayoutMode.DynamicPill;

    public int GridColumns =>
        ActiveTiles.Count <= 1 ? 1 :
        ActiveTiles.Count <= 4 ? 2 :
        ActiveTiles.Count <= 6 ? 2 : 3;

    public string ConnectionStateKey =>
        BinanceWsConnected ? "Online" :
        HasAnyData ? "Fallback" : "Offline";

    public OverlayViewModel()
    {
        _pillRotationTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _pillRotationTimer.Tick += (_, _) => AdvancePillRotation();
    }

    public void ApplyConfig(OverlayConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        LayoutMode = config.LayoutMode;
        MinimalistMode = config.MinimalistMode;
        ShowHeader = config.ShowHeader;
        ShowChangeBadges = config.ShowChangeBadges;
        ShowIcons = config.ShowIcons;
        FlashOnUpdate = config.FlashOnUpdate;
        Scale = Math.Clamp(config.Scale, 0.6, 2.2);
        Opacity = Math.Clamp(config.Opacity, 0.25, 1.0);
        PillExpandOnHover = config.PillExpandOnHover;
        PillRotateAssets = config.PillRotateAssets;
        PillRotateSeconds = Math.Clamp(config.PillRotateSeconds, 2, 60);
        AutoFadeOnMouseHover = config.AutoFadeOnMouseHover;
        HoverFadeOpacity = Math.Clamp(config.HoverFadeOpacity, 0.05, 0.9);
        AutoPeekOnEdgeHover = config.AutoPeekOnEdgeHover;
        PepeFormat = config.PepeFormat;
        HideHotkeyDisplay = string.IsNullOrWhiteSpace(config.HideHotkeyDisplay)
            ? "Ctrl+Alt+H"
            : config.HideHotkeyDisplay;

        _pillRotationTimer.Interval = TimeSpan.FromSeconds(PillRotateSeconds);

        _pinnedAssetIds.Clear();
        if (config.PillPinnedAssetIds is not null)
        {
            foreach (string id in config.PillPinnedAssetIds)
            {
                if (!string.IsNullOrWhiteSpace(id) &&
                    !_pinnedAssetIds.Contains(id, StringComparer.OrdinalIgnoreCase))
                {
                    _pinnedAssetIds.Add(id);
                }
            }
        }

        SyncActiveAssets(config);

        // If unlocked in DynamicPill mode, stay expanded for easy positioning.
        if (!IsLocked && LayoutMode == OverlayLayoutMode.DynamicPill)
            IsExpanded = true;

        RefreshCollapsedPill();
        RefreshSleepTiles();
        UpdateRotationTimerState();

        OnPropertyChanged(nameof(GridColumns));
        OnPropertyChanged(nameof(ShowExpandedView));
        OnPropertyChanged(nameof(IsDynamicPillCollapsed));
        OnPropertyChanged(nameof(IsDynamicPillExpanded));
        OnPropertyChanged(nameof(ShowCompactHeader));
    }

    public void UpdateQuotes(IEnumerable<AssetQuote> quotes)
    {
        ArgumentNullException.ThrowIfNull(quotes);

        bool anyPositive = false;
        foreach (var quote in quotes)
        {
            if (quote is null || string.IsNullOrWhiteSpace(quote.AssetId))
                continue;

            _latestQuotes[quote.AssetId] = quote;
            if (quote.Price > 0m)
                anyPositive = true;

            if (_tilesById.TryGetValue(quote.AssetId, out var tile))
            {
                tile.ApplyQuote(quote, PepeFormat, FlashOnUpdate);
            }
        }

        if (anyPositive && !HasAnyData)
            HasAnyData = true;
    }

    public void SetConnectionState(bool wsConnected, string? statusTooltip = null, DateTime? lastSyncUtc = null)
    {
        BinanceWsConnected = wsConnected;

        if (!string.IsNullOrWhiteSpace(statusTooltip))
        {
            StatusTooltip = statusTooltip;
        }
        else
        {
            StatusTooltip = wsConnected
                ? "Binance WebSocket en vivo · REST sincronizado"
                : HasAnyData
                    ? "Modo respaldo REST (WebSocket reconectando)"
                    : "Esperando conexión con mercados...";
        }

        if (lastSyncUtc.HasValue && lastSyncUtc.Value != default)
        {
            LastSyncText = lastSyncUtc.Value.ToLocalTime().ToString("HH:mm:ss");
        }
    }

    public void SetExpanded(bool expanded)
    {
        if (IsExpanded == expanded) return;
        IsExpanded = expanded;
        UpdateRotationTimerState();
    }

    partial void OnIsLockedChanged(bool value)
    {
        if (!value && LayoutMode == OverlayLayoutMode.DynamicPill)
            IsExpanded = true;
        UpdateRotationTimerState();
    }

    partial void OnIsSleepModeChanged(bool value) => UpdateRotationTimerState();
    partial void OnIsOverlayHiddenChanged(bool value) => UpdateRotationTimerState();
    partial void OnLayoutModeChanged(OverlayLayoutMode value)
    {
        if (value == OverlayLayoutMode.DynamicPill && IsLocked)
            IsExpanded = false;
        UpdateRotationTimerState();
    }

    public void RefreshCollapsedPill()
    {
        var desired = PickCollapsedPillTiles();

        // Update in place only when changed to avoid unnecessary WPF layout churn.
        bool same = desired.Count == CollapsedPillTiles.Count &&
                    desired.Zip(CollapsedPillTiles, (a, b) => ReferenceEquals(a, b)).All(eq => eq);
        if (same) return;

        CollapsedPillTiles.Clear();
        foreach (var tile in desired)
            CollapsedPillTiles.Add(tile);
    }

    public void AdvancePillRotation()
    {
        if (ActiveTiles.Count <= 2 || !PillRotateAssets)
            return;

        _rotationOffset = (_rotationOffset + 1) % ActiveTiles.Count;
        RefreshCollapsedPill();
    }

    public void RefreshSleepTiles()
    {
        SleepTiles.Clear();
        foreach (var tile in ActiveTiles.Take(2))
            SleepTiles.Add(tile);
    }

    public void UpdateRotationTimerState()
    {
        bool shouldRun =
            !_disposed &&
            !IsOverlayHidden &&
            !IsSleepMode &&
            LayoutMode == OverlayLayoutMode.DynamicPill &&
            !IsExpanded &&
            PillRotateAssets &&
            ActiveTiles.Count > 2;

        if (shouldRun && !_pillRotationTimer.IsEnabled)
        {
            _pillRotationTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(PillRotateSeconds, 2, 60));
            _pillRotationTimer.Start();
        }
        else if (!shouldRun && _pillRotationTimer.IsEnabled)
        {
            _pillRotationTimer.Stop();
        }
    }

    private void SyncActiveAssets(OverlayConfig config)
    {
        var catalog = AssetCatalog.GetAllAssets(config)
            .ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);

        var enabledIds = config.EnabledAssetIds?
            .Where(id => !string.IsNullOrWhiteSpace(id) && catalog.ContainsKey(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

        if (enabledIds.Count == 0)
            enabledIds = AssetCatalog.GetDefaultEnabledIds().Where(catalog.ContainsKey).ToList();

        // Update or add active tiles in exact user-configured order.
        var desiredTiles = new List<AssetTileViewModel>(enabledIds.Count);
        foreach (string id in enabledIds)
        {
            var def = catalog[id];
            if (_tilesById.TryGetValue(id, out var existing))
            {
                existing.UpdateDefinition(def);
                if (_latestQuotes.TryGetValue(id, out var q))
                    existing.ApplyQuote(q, PepeFormat, enableFlash: false);
                desiredTiles.Add(existing);
            }
            else
            {
                var created = new AssetTileViewModel(def);
                if (_latestQuotes.TryGetValue(id, out var q))
                    created.ApplyQuote(q, PepeFormat, enableFlash: false);
                _tilesById[id] = created;
                desiredTiles.Add(created);
            }
        }

        // Remove stale entries no longer in catalog.
        var enabledSet = new HashSet<string>(enabledIds, StringComparer.OrdinalIgnoreCase);
        foreach (string staleId in _tilesById.Keys.Where(k => !enabledSet.Contains(k)).ToList())
        {
            _tilesById.Remove(staleId);
        }

        bool orderMatches = desiredTiles.Count == ActiveTiles.Count &&
                            desiredTiles.Zip(ActiveTiles, (a, b) => ReferenceEquals(a, b)).All(eq => eq);

        if (!orderMatches)
        {
            ActiveTiles.Clear();
            foreach (var tile in desiredTiles)
                ActiveTiles.Add(tile);
        }
    }

    private List<AssetTileViewModel> PickCollapsedPillTiles()
    {
        var result = new List<AssetTileViewModel>(2);
        if (ActiveTiles.Count == 0)
            return result;

        // Gather valid pinned tiles first (up to 2).
        var pinnedTiles = new List<AssetTileViewModel>(2);
        foreach (string pinnedId in _pinnedAssetIds)
        {
            var match = ActiveTiles.FirstOrDefault(t =>
                string.Equals(t.AssetId, pinnedId, StringComparison.OrdinalIgnoreCase));
            if (match is not null && !pinnedTiles.Contains(match))
                pinnedTiles.Add(match);
            if (pinnedTiles.Count == 2)
                break;
        }

        if (!PillRotateAssets)
        {
            if (pinnedTiles.Count > 0)
                return pinnedTiles;
            return ActiveTiles.Take(2).ToList();
        }

        // Rotation enabled: if user pinned exactly 1 asset, keep it anchored and rotate the 2nd slot.
        if (pinnedTiles.Count == 1 && ActiveTiles.Count > 1)
        {
            result.Add(pinnedTiles[0]);
            var candidates = ActiveTiles.Where(t => !ReferenceEquals(t, pinnedTiles[0])).ToList();
            result.Add(candidates[_rotationOffset % candidates.Count]);
            return result;
        }

        // If user pinned 2 assets and rotation is enabled, rotate only if ActiveTiles > 2;
        // otherwise keep the pinned pair.
        int count = Math.Min(2, ActiveTiles.Count);
        for (int i = 0; i < count; i++)
        {
            int idx = (_rotationOffset + i) % ActiveTiles.Count;
            result.Add(ActiveTiles[idx]);
        }

        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pillRotationTimer.Stop();
    }
}
