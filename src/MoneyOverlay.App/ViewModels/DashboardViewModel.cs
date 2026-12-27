using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MoneyOverlay.App.Audio;
using MoneyOverlay.App.Interop;
using MoneyOverlay.App.Services;
using MoneyOverlay.Core.Alerts;
using MoneyOverlay.Core.Assets;
using MoneyOverlay.Core.Config;

namespace MoneyOverlay.App.ViewModels;

public sealed partial class DashboardAssetRowViewModel : ObservableObject
{
    private readonly Action<DashboardAssetRowViewModel, bool> _onEnabledChanged;

    public DashboardAssetRowViewModel(
        AssetDefinition asset,
        bool isEnabled,
        int orderIndex,
        Action<DashboardAssetRowViewModel, bool> onEnabledChanged)
    {
        Asset = asset;
        _isEnabled = isEnabled;
        _orderIndex = orderIndex;
        _onEnabledChanged = onEnabledChanged;
        AccentBrush = DashboardViewModel.CreateFrozenBrush(asset.AccentHex, "#38BDF8");
    }

    public AssetDefinition Asset { get; }
    public string AssetId => Asset.Id;
    public string DisplayName => Asset.DisplayName;
    public string ShortLabel => Asset.ShortLabel;
    public string IconGlyph => Asset.IconGlyph;
    public string ProviderLabel => Asset.Provider == MarketProviderKind.Binance ? "Binance WS" : "Yahoo REST";
    public string PrimarySymbol => Asset.PrimarySymbol;
    public bool IsCustom => Asset.IsCustom;
    public Brush AccentBrush { get; }

    [ObservableProperty]
    private bool _isEnabled;

    [ObservableProperty]
    private int _orderIndex;

    [ObservableProperty]
    private string _formattedPrice = "—";

    [ObservableProperty]
    private string _changeText = "0.00%";

    [ObservableProperty]
    private Brush _changeBrush = DashboardViewModel.NeutralBrush;

    [ObservableProperty]
    private Brush _changeBgBrush = DashboardViewModel.NeutralBgBrush;

    [ObservableProperty]
    private bool _canMoveUp;

    [ObservableProperty]
    private bool _canMoveDown;

    partial void OnIsEnabledChanged(bool value)
    {
        _onEnabledChanged(this, value);
    }

    public void UpdateQuote(AssetQuote? quote, PepeFormatMode pepeMode)
    {
        if (quote is null || quote.Price <= 0)
        {
            FormattedPrice = "—";
            ChangeText = "—";
            ChangeBrush = DashboardViewModel.NeutralBrush;
            ChangeBgBrush = DashboardViewModel.NeutralBgBrush;
            return;
        }

        FormattedPrice = PriceFormatter.FormatOverlayPrice(Asset, quote, pepeMode);
        ChangeText = PriceFormatter.FormatChangeBadge(quote.Change24hPercent);
        if (quote.Change24hPercent > 0)
        {
            ChangeBrush = DashboardViewModel.PositiveBrush;
            ChangeBgBrush = DashboardViewModel.PositiveBgBrush;
        }
        else if (quote.Change24hPercent < 0)
        {
            ChangeBrush = DashboardViewModel.NegativeBrush;
            ChangeBgBrush = DashboardViewModel.NegativeBgBrush;
        }
        else
        {
            ChangeBrush = DashboardViewModel.NeutralBrush;
            ChangeBgBrush = DashboardViewModel.NeutralBgBrush;
        }
    }
}

public sealed partial class DashboardAlarmRowViewModel : ObservableObject
{
    private readonly Action<DashboardAlarmRowViewModel, bool> _onEnabledChanged;

    public DashboardAlarmRowViewModel(
        PriceAlarm alarm,
        AssetDefinition? asset,
        AssetQuote? quote,
        Action<DashboardAlarmRowViewModel, bool> onEnabledChanged)
    {
        Alarm = alarm;
        _isEnabled = alarm.Enabled;
        _onEnabledChanged = onEnabledChanged;
        AssetLabel = asset is not null ? $"{asset.IconGlyph} {asset.ShortLabel}" : alarm.AssetId;
        ConditionLabel = alarm.Condition == AlarmCondition.Below ? "Baja a ≤" : "Sube a ≥";
        ConditionBrush = alarm.Condition == AlarmCondition.Below
            ? DashboardViewModel.PositiveBrush
            : DashboardViewModel.NegativeBrush;
        TargetDisplay = alarm.TargetDisplay;
        Note = alarm.Note ?? string.Empty;
        HasNote = !string.IsNullOrWhiteSpace(Note);
        IsTriggered = alarm.Triggered;
        StatusLabel = alarm.Triggered ? "DISPARADA" : (alarm.Enabled ? "ACTIVA" : "PAUSADA");
        StatusBrush = alarm.Triggered
            ? DashboardViewModel.WarningBrush
            : (alarm.Enabled ? DashboardViewModel.PositiveBrush : DashboardViewModel.NeutralBrush);
        CurrentPriceDisplay = quote is not null && asset is not null
            ? PriceFormatter.FormatAssetPrice(asset, quote.Price, quote.RawPriceString)
            : "—";
        DistanceText = quote is not null && quote.Price > 0 && alarm.TargetPrice > 0
            ? $"{((alarm.TargetPrice - quote.Price) / quote.Price * 100m):+0.00;-0.00;0.00}%"
            : "—";
    }

    public PriceAlarm Alarm { get; }
    public string AlarmId => Alarm.Id;
    public string AssetLabel { get; }
    public string ConditionLabel { get; }
    public Brush ConditionBrush { get; }
    public string TargetDisplay { get; }
    public string CurrentPriceDisplay { get; }
    public string DistanceText { get; }
    public string Note { get; }
    public bool HasNote { get; }
    public bool IsTriggered { get; }
    public string StatusLabel { get; }
    public Brush StatusBrush { get; }

    [ObservableProperty]
    private bool _isEnabled;

    partial void OnIsEnabledChanged(bool value)
    {
        _onEnabledChanged(this, value);
    }
}

public sealed partial class MonitoredAssetChipViewModel : ObservableObject
{
    private readonly Action<MonitoredAssetChipViewModel, bool> _onToggle;

    public MonitoredAssetChipViewModel(
        AssetDefinition asset,
        bool isMonitored,
        Action<MonitoredAssetChipViewModel, bool> onToggle)
    {
        AssetId = asset.Id;
        Label = $"{asset.IconGlyph} {asset.ShortLabel}";
        _isMonitored = isMonitored;
        _onToggle = onToggle;
    }

    public string AssetId { get; }
    public string Label { get; }

    [ObservableProperty]
    private bool _isMonitored;

    partial void OnIsMonitoredChanged(bool value)
    {
        _onToggle(this, value);
    }
}

public sealed class DashboardRadarWindowRowViewModel
{
    public DashboardRadarWindowRowViewModel(RadarWindowMetric metric)
    {
        WindowLabel = metric.WindowLabel;
        Enabled = metric.Enabled;
        ThresholdText = $"{metric.ThresholdPercent:0.#}%";
        RangeText = $"{metric.HighDisplay} ↔ {metric.LowDisplay}";
        BuyTriggerDisplay = metric.BuyTriggerDisplay;
        SellTriggerDisplay = metric.SellTriggerDisplay;
        BuyDistanceText = $"{metric.DistanceToBuyPercent:+0.00;-0.00;0.00}%";
        SellDistanceText = $"{metric.DistanceToSellPercent:+0.00;-0.00;0.00}%";
        IsInBuyZone = metric.IsInBuyZone;
        IsInSellZone = metric.IsInSellZone;
        IsInZone = metric.IsInBuyZone || metric.IsInSellZone;
        ZoneBadgeText = metric.IsInBuyZone ? "EN ZONA COMPRA" : (metric.IsInSellZone ? "EN ZONA VENTA" : "ESPERANDO");
        ZoneBrush = metric.IsInBuyZone
            ? DashboardViewModel.PositiveBrush
            : (metric.IsInSellZone ? DashboardViewModel.NegativeBrush : DashboardViewModel.NeutralBrush);
        ZoneBgBrush = metric.IsInBuyZone
            ? DashboardViewModel.PositiveBgBrush
            : (metric.IsInSellZone ? DashboardViewModel.NegativeBgBrush : DashboardViewModel.NeutralBgBrush);
    }

    public string WindowLabel { get; }
    public bool Enabled { get; }
    public string ThresholdText { get; }
    public string RangeText { get; }
    public string BuyTriggerDisplay { get; }
    public string SellTriggerDisplay { get; }
    public string BuyDistanceText { get; }
    public string SellDistanceText { get; }
    public bool IsInBuyZone { get; }
    public bool IsInSellZone { get; }
    public bool IsInZone { get; }
    public string ZoneBadgeText { get; }
    public Brush ZoneBrush { get; }
    public Brush ZoneBgBrush { get; }
}

public sealed class DashboardRadarAssetViewModel
{
    public DashboardRadarAssetViewModel(AssetRadarSummary summary)
    {
        AssetId = summary.AssetId;
        Header = $"{summary.IconGlyph} {summary.ShortLabel}";
        CurrentPriceDisplay = summary.CurrentPriceDisplay;
        ChangeText = PriceFormatter.FormatChangeBadge(summary.Change24hPercent);
        ChangeBrush = summary.Change24hPercent >= 0
            ? DashboardViewModel.PositiveBrush
            : DashboardViewModel.NegativeBrush;
        AnyInZone = summary.AnyInZone;
        Windows = [.. summary.Windows.Where(w => w.Enabled).Select(w => new DashboardRadarWindowRowViewModel(w))];
    }

    public string AssetId { get; }
    public string Header { get; }
    public string CurrentPriceDisplay { get; }
    public string ChangeText { get; }
    public Brush ChangeBrush { get; }
    public bool AnyInZone { get; }
    public ObservableCollection<DashboardRadarWindowRowViewModel> Windows { get; }
}

public sealed class DashboardHistoryRowViewModel
{
    public DashboardHistoryRowViewModel(AlertHistoryItem item)
    {
        Title = item.Title;
        Message = item.Message;
        TriggerPriceDisplay = item.TriggerPriceDisplay;
        SourceLabel = item.SourceLabel;
        TimestampText = item.TimestampUtc.ToLocalTime().ToString("dd/MM HH:mm:ss");
        AccentBrush = item.Kind switch
        {
            AlertSignalKind.VolatilityDipBuy or AlertSignalKind.PriceAlarmBelow => DashboardViewModel.PositiveBrush,
            _ => DashboardViewModel.NegativeBrush
        };
    }

    public string Title { get; }
    public string Message { get; }
    public string TriggerPriceDisplay { get; }
    public string SourceLabel { get; }
    public string TimestampText { get; }
    public Brush AccentBrush { get; }
}

public sealed record LayoutOptionCard(OverlayLayoutMode Mode, string Title, string Badge, string Description);
public sealed record ThemeOptionCard(OverlayTheme Theme, string Title, string SwatchHex, string BorderHex, string AccentHex);
public sealed record PepeFormatOption(PepeFormatMode Mode, string Label)
{
    public override string ToString() => Label;
}
public sealed record AssetPickerItem(string Id, string Display)
{
    public override string ToString() => Display;
}

public sealed partial class DashboardViewModel : ObservableObject
{
    internal static readonly Brush PositiveBrush = CreateFrozenBrush("#34D399", "#22C55E");
    internal static readonly Brush PositiveBgBrush = CreateFrozenBrush("#2610B981", "#2610B981");
    internal static readonly Brush NegativeBrush = CreateFrozenBrush("#FB7185", "#EF4444");
    internal static readonly Brush NegativeBgBrush = CreateFrozenBrush("#26F43F5E", "#26F43F5E");
    internal static readonly Brush NeutralBrush = CreateFrozenBrush("#94A3B8", "#94A3B8");
    internal static readonly Brush NeutralBgBrush = CreateFrozenBrush("#1F94A3B8", "#1F94A3B8");
    internal static readonly Brush WarningBrush = CreateFrozenBrush("#FBBF24", "#F59E0B");

    private readonly AppController _controller;
    private bool _isLoading;

    public DashboardViewModel(AppController controller)
    {
        _controller = controller;

        LayoutCards =
        [
            new(OverlayLayoutMode.DynamicPill, "Isla Compacta", "PREDETERMINADO", "Cápsula elegante de 34px que se expande al pasar el mouse"),
            new(OverlayLayoutMode.Grid, "Cuadrícula", "2 COLUMNAS", "Vista equilibrada para múltiples tickers simultáneos"),
            new(OverlayLayoutMode.Vertical, "Vertical", "LISTA", "Columna delgada ideal para el borde lateral"),
            new(OverlayLayoutMode.Horizontal, "Horizontal", "BARRA", "Tira panorámica para la parte superior o inferior")
        ];

        ThemeCards =
        [
            new(OverlayTheme.Obsidian, "Obsidian", "#0F1219", "#38BDF8", "#38BDF8"),
            new(OverlayTheme.Oled, "OLED", "#000000", "#52525B", "#A1A1AA"),
            new(OverlayTheme.Cyber, "Cyber", "#0B0E1D", "#22D3EE", "#E879F9"),
            new(OverlayTheme.Emerald, "Emerald", "#071512", "#10B981", "#34D399"),
            new(OverlayTheme.Ghost, "Ghost", "#121620", "#94A3B8", "#CBD5E1")
        ];

        PepeFormatOptions =
        [
            new(PepeFormatMode.Compact, "Compacto ($0.0₅427)"),
            new(PepeFormatMode.Digits, "Dígitos (427)"),
            new(PepeFormatMode.Sig4, "4 Sig. ($0.00000427)"),
            new(PepeFormatMode.Dec4, "Dec. ($0.00000427)")
        ];

        SoundStyles = AlarmAudioService.AvailableStyles;
        IntervalOptions = [5, 10, 15, 30, 60];
        AnchorPresets = ["TopLeft", "TopCenter", "TopRight", "MiddleLeft", "Center", "MiddleRight", "BottomLeft", "BottomCenter", "BottomRight"];

        CurrentVersionText = $"v{_controller.UpdateService.CurrentVersion}";
        UpdateStatusMessage = _controller.UpdateService.StatusMessage;
        IsUpdateInstalled = _controller.UpdateService.IsInstalled;

        _controller.StateChanged += OnControllerStateChanged;
        _controller.QuotesRefreshed += OnControllerQuotesRefreshed;
        _controller.HistoryChanged += OnControllerHistoryChanged;
        _controller.RingingChanged += OnControllerRingingChanged;
        _controller.StartupUpdateAvailable += OnStartupUpdateAvailable;

        RefreshAllData();
    }

    public event EventHandler? ResetDefaultsConfirmationRequested;
    public event EventHandler? HotkeyCaptureRequested;

    public IReadOnlyList<LayoutOptionCard> LayoutCards { get; }
    public IReadOnlyList<ThemeOptionCard> ThemeCards { get; }
    public IReadOnlyList<PepeFormatOption> PepeFormatOptions { get; }
    public IReadOnlyList<AlarmSoundOption> SoundStyles { get; }
    public IReadOnlyList<int> IntervalOptions { get; }
    public IReadOnlyList<string> AnchorPresets { get; }

    public ObservableCollection<DashboardAssetRowViewModel> Assets { get; } = [];
    public ObservableCollection<AssetPickerItem> AlarmAssetChoices { get; } = [];
    public ObservableCollection<DashboardAlarmRowViewModel> ActiveAlarms { get; } = [];
    public ObservableCollection<MonitoredAssetChipViewModel> MonitoredAssetChips { get; } = [];
    public ObservableCollection<DashboardRadarAssetViewModel> RadarAssets { get; } = [];
    public ObservableCollection<DashboardHistoryRowViewModel> AlertHistory { get; } = [];
    public ObservableCollection<MonitorBounds> AvailableMonitors { get; } = [];
    public ObservableCollection<string> HotkeyWarnings { get; } = [];

    // Navigation & Header
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isWsConnected;
    [ObservableProperty] private string _connectionBadgeText = "Iniciando...";
    [ObservableProperty] private string _providerHealthSummary = "Conectando...";
    [ObservableProperty] private string _lastSyncText = "Sin sincronizar";
    [ObservableProperty] private bool _isRinging;
    [ObservableProperty] private bool _isOverlayLocked = true;

    // Tab 0: Assets
    [ObservableProperty] private PepeFormatMode _selectedPepeFormat;
    [ObservableProperty] private string _newAssetSymbol = string.Empty;
    [ObservableProperty] private string _newAssetLabel = string.Empty;
    [ObservableProperty] private MarketProviderKind _newAssetProvider = MarketProviderKind.Binance;
    [ObservableProperty] private PriceFormatKind _newAssetFormat = PriceFormatKind.Currency2;
    [ObservableProperty] private string _newAssetFeedback = string.Empty;

    // Tab 1: Alarms & Radar
    [ObservableProperty] private string _newAlarmAssetId = "BTC";
    [ObservableProperty] private AlarmCondition _newAlarmCondition = AlarmCondition.Below;
    [ObservableProperty] private string _newAlarmTargetInput = string.Empty;
    [ObservableProperty] private string _newAlarmNote = string.Empty;
    [ObservableProperty] private string _newAlarmPreview = string.Empty;
    [ObservableProperty] private string _newAlarmFeedback = string.Empty;

    [ObservableProperty] private bool _radarEnabled;
    [ObservableProperty] private bool _radarAlertOnDipBuy;
    [ObservableProperty] private bool _radarAlertOnPumpSell;
    [ObservableProperty] private int _radarCooldownMinutes;
    [ObservableProperty] private bool _radar15mEnabled;
    [ObservableProperty] private decimal _radar15mThreshold;
    [ObservableProperty] private bool _radar1hEnabled;
    [ObservableProperty] private decimal _radar1hThreshold;
    [ObservableProperty] private bool _radar4hEnabled;
    [ObservableProperty] private decimal _radar4hThreshold;
    [ObservableProperty] private bool _radar24hEnabled;
    [ObservableProperty] private decimal _radar24hThreshold;

    [ObservableProperty] private string _alarmSoundStyle = AlarmAudioService.StyleWakeUpSiren;
    [ObservableProperty] private double _alarmVolumePercent = 85;

    // Tab 2: Design & Anti-Estorbo
    [ObservableProperty] private OverlayLayoutMode _layoutMode;
    [ObservableProperty] private OverlayTheme _theme;
    [ObservableProperty] private bool _pillExpandOnHover;
    [ObservableProperty] private bool _pillRotateAssets;
    [ObservableProperty] private int _pillRotateSeconds;
    [ObservableProperty] private double _scale = 1.0;
    [ObservableProperty] private double _opacityPercent = 92;
    [ObservableProperty] private bool _minimalistMode;
    [ObservableProperty] private bool _showIcons;
    [ObservableProperty] private bool _showChangeBadges;
    [ObservableProperty] private bool _showHeader;
    [ObservableProperty] private bool _flashOnUpdate;

    // Tab 3: Position & Monitors
    [ObservableProperty] private MonitorBounds? _selectedMonitor;
    [ObservableProperty] private string _positionPreset = "TopRight";
    [ObservableProperty] private bool _autoFadeOnMouseHover;
    [ObservableProperty] private double _hoverFadeOpacityPercent = 14;
    [ObservableProperty] private bool _autoPeekOnEdgeHover;

    // Tab 4: System & Updates
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private string _startupStatusMessage = string.Empty;
    [ObservableProperty] private int _intervalSeconds = 10;
    [ObservableProperty] private string _hideHotkeyDisplay = "Ctrl+Alt+H";
    [ObservableProperty] private bool _isCapturingHotkey;
    [ObservableProperty] private string _currentVersionText = "v2.0.0";
    [ObservableProperty] private bool _isUpdateInstalled;
    [ObservableProperty] private string _updateStatusMessage = string.Empty;
    [ObservableProperty] private bool _isCheckingUpdates;
    [ObservableProperty] private bool _isUpdateAvailable;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private bool _isUpdateReadyToInstall;
    [ObservableProperty] private int _updateDownloadProgress;

    public bool IsNewAlarmBelow
    {
        get => NewAlarmCondition == AlarmCondition.Below;
        set
        {
            if (value)
            {
                NewAlarmCondition = AlarmCondition.Below;
            }
        }
    }

    public bool IsNewAlarmAbove
    {
        get => NewAlarmCondition == AlarmCondition.Above;
        set
        {
            if (value)
            {
                NewAlarmCondition = AlarmCondition.Above;
            }
        }
    }

    partial void OnNewAlarmConditionChanged(AlarmCondition value)
    {
        OnPropertyChanged(nameof(IsNewAlarmBelow));
        OnPropertyChanged(nameof(IsNewAlarmAbove));
        UpdateAlarmInputPreview();
    }

    partial void OnNewAlarmAssetIdChanged(string value) => UpdateAlarmInputPreview();
    partial void OnNewAlarmTargetInputChanged(string value) => UpdateAlarmInputPreview();

    partial void OnSelectedPepeFormatChanged(PepeFormatMode value)
    {
        if (_isLoading) return;
        _controller.Config.PepeFormat = value;
        _controller.SaveAndApplyConfig();
        RefreshQuotesAndRadar();
    }

    partial void OnRadarEnabledChanged(bool value) => SaveRadarConfig();
    partial void OnRadarAlertOnDipBuyChanged(bool value) => SaveRadarConfig();
    partial void OnRadarAlertOnPumpSellChanged(bool value) => SaveRadarConfig();
    partial void OnRadarCooldownMinutesChanged(int value) => SaveRadarConfig();
    partial void OnRadar15mEnabledChanged(bool value) => SaveRadarConfig();
    partial void OnRadar15mThresholdChanged(decimal value) => SaveRadarConfig();
    partial void OnRadar1hEnabledChanged(bool value) => SaveRadarConfig();
    partial void OnRadar1hThresholdChanged(decimal value) => SaveRadarConfig();
    partial void OnRadar4hEnabledChanged(bool value) => SaveRadarConfig();
    partial void OnRadar4hThresholdChanged(decimal value) => SaveRadarConfig();
    partial void OnRadar24hEnabledChanged(bool value) => SaveRadarConfig();
    partial void OnRadar24hThresholdChanged(decimal value) => SaveRadarConfig();

    partial void OnAlarmSoundStyleChanged(string value)
    {
        if (_isLoading) return;
        _controller.Config.AlarmSoundStyle = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnAlarmVolumePercentChanged(double value)
    {
        if (_isLoading) return;
        _controller.Config.AlarmVolume = Math.Clamp(value / 100.0, 0.0, 1.0);
        _controller.SaveAndApplyConfig();
    }

    partial void OnLayoutModeChanged(OverlayLayoutMode value)
    {
        if (_isLoading) return;
        _controller.Config.LayoutMode = value;
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    partial void OnThemeChanged(OverlayTheme value)
    {
        if (_isLoading) return;
        _controller.Config.Theme = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnPillExpandOnHoverChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.PillExpandOnHover = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnPillRotateAssetsChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.PillRotateAssets = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnPillRotateSecondsChanged(int value)
    {
        if (_isLoading) return;
        _controller.Config.PillRotateSeconds = Math.Clamp(value, 2, 60);
        _controller.SaveAndApplyConfig();
    }

    partial void OnScaleChanged(double value)
    {
        if (_isLoading) return;
        _controller.Config.Scale = Math.Clamp(Math.Round(value, 2), 0.70, 1.50);
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    partial void OnOpacityPercentChanged(double value)
    {
        if (_isLoading) return;
        _controller.Config.Opacity = Math.Clamp(value / 100.0, 0.35, 1.0);
        _controller.SaveAndApplyConfig();
    }

    partial void OnMinimalistModeChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.MinimalistMode = value;
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    partial void OnShowIconsChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.ShowIcons = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnShowChangeBadgesChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.ShowChangeBadges = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnShowHeaderChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.ShowHeader = value;
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    partial void OnFlashOnUpdateChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.FlashOnUpdate = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnSelectedMonitorChanged(MonitorBounds? value)
    {
        if (_isLoading || value is null) return;
        _controller.Config.MonitorDeviceName = value.DeviceName;
        _controller.Config.CustomX = null;
        _controller.Config.CustomY = null;
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    partial void OnAutoFadeOnMouseHoverChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.AutoFadeOnMouseHover = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnHoverFadeOpacityPercentChanged(double value)
    {
        if (_isLoading) return;
        _controller.Config.HoverFadeOpacity = Math.Clamp(value / 100.0, 0.05, 0.80);
        _controller.SaveAndApplyConfig();
    }

    partial void OnAutoPeekOnEdgeHoverChanged(bool value)
    {
        if (_isLoading) return;
        _controller.Config.AutoPeekOnEdgeHover = value;
        _controller.SaveAndApplyConfig();
    }

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isLoading) return;
        bool ok = _controller.StartupService.SetEnabled(value, out string? error);
        if (!ok)
        {
            StartupStatusMessage = error ?? "No se pudo cambiar el inicio con Windows.";
            _isLoading = true;
            StartWithWindows = _controller.StartupService.IsEnabled();
            _isLoading = false;
            return;
        }

        StartupStatusMessage = value
            ? "Inicio automático habilitado en Windows."
            : "Inicio automático deshabilitado.";
        _controller.Config.StartWithWindows = value;
        _controller.SaveAndApplyConfig();
    }

    public void RefreshAllData()
    {
        _isLoading = true;
        try
        {
            var cfg = _controller.Config;

            SelectedPepeFormat = cfg.PepeFormat;
            LayoutMode = cfg.LayoutMode;
            Theme = cfg.Theme;
            PillExpandOnHover = cfg.PillExpandOnHover;
            PillRotateAssets = cfg.PillRotateAssets;
            PillRotateSeconds = cfg.PillRotateSeconds;
            Scale = cfg.Scale;
            OpacityPercent = Math.Round(cfg.Opacity * 100);
            MinimalistMode = cfg.MinimalistMode;
            ShowIcons = cfg.ShowIcons;
            ShowChangeBadges = cfg.ShowChangeBadges;
            ShowHeader = cfg.ShowHeader;
            FlashOnUpdate = cfg.FlashOnUpdate;

            PositionPreset = cfg.PositionPreset;
            AutoFadeOnMouseHover = cfg.AutoFadeOnMouseHover;
            HoverFadeOpacityPercent = Math.Round(cfg.HoverFadeOpacity * 100);
            AutoPeekOnEdgeHover = cfg.AutoPeekOnEdgeHover;

            StartWithWindows = _controller.StartupService.IsEnabled();
            IntervalSeconds = cfg.IntervalSeconds;
            HideHotkeyDisplay = cfg.HideHotkeyDisplay;

            RadarEnabled = cfg.Volatility.Enabled;
            RadarAlertOnDipBuy = cfg.Volatility.AlertOnDipBuy;
            RadarAlertOnPumpSell = cfg.Volatility.AlertOnPumpSell;
            RadarCooldownMinutes = cfg.Volatility.CooldownMinutes;
            Radar15mEnabled = cfg.Volatility.Window15m.Enabled;
            Radar15mThreshold = cfg.Volatility.Window15m.ThresholdPercent;
            Radar1hEnabled = cfg.Volatility.Window1h.Enabled;
            Radar1hThreshold = cfg.Volatility.Window1h.ThresholdPercent;
            Radar4hEnabled = cfg.Volatility.Window4h.Enabled;
            Radar4hThreshold = cfg.Volatility.Window4h.ThresholdPercent;
            Radar24hEnabled = cfg.Volatility.Window24h.Enabled;
            Radar24hThreshold = cfg.Volatility.Window24h.ThresholdPercent;

            AlarmSoundStyle = cfg.AlarmSoundStyle;
            AlarmVolumePercent = Math.Round(cfg.AlarmVolume * 100);

            RebuildMonitorsList();
            RebuildAssetsList();
            RebuildAlarmAndRadarLists();
            RebuildHistoryList();
            RefreshHeaderState();
            UpdateAlarmInputPreview();
        }
        finally
        {
            _isLoading = false;
        }
    }

    public void ApplyCapturedHotkey(uint modifiers, uint vk, string display)
    {
        IsCapturingHotkey = false;
        HideHotkeyDisplay = display;
        _controller.UpdateHideHotkey(modifiers, vk, display);
        RefreshHeaderState();
    }

    public void CancelHotkeyCapture()
    {
        IsCapturingHotkey = false;
    }

    [RelayCommand]
    private void SelectTab(string indexText)
    {
        if (int.TryParse(indexText, out int idx))
        {
            SelectedTabIndex = idx;
        }
    }

    [RelayCommand]
    private async Task RefreshNowAsync()
    {
        await _controller.RefreshNowAsync(forceCandleSeed: true);
    }

    [RelayCommand]
    private void SilenceAlarm()
    {
        _controller.SilenceAlarm();
    }

    [RelayCommand]
    private void SetLayout(OverlayLayoutMode mode)
    {
        LayoutMode = mode;
    }

    [RelayCommand]
    private void SetTheme(OverlayTheme theme)
    {
        Theme = theme;
    }

    [RelayCommand]
    private void SetAnchorPreset(string preset)
    {
        PositionPreset = preset;
        _controller.Config.PositionPreset = preset;
        _controller.Config.CustomX = null;
        _controller.Config.CustomY = null;
        _controller.SaveAndApplyConfig(repositionOverlay: true);
    }

    [RelayCommand]
    private void SetInterval(int seconds)
    {
        IntervalSeconds = seconds;
        _controller.Config.IntervalSeconds = seconds;
        _controller.SaveAndApplyConfig();
    }

    [RelayCommand]
    private void ToggleLockMove()
    {
        _controller.ToggleOverlayLock();
    }

    [RelayCommand]
    private void RefreshMonitors()
    {
        _isLoading = true;
        RebuildMonitorsList();
        _isLoading = false;
    }

    [RelayCommand]
    private void MoveAssetUp(DashboardAssetRowViewModel? row)
    {
        if (row is null) return;
        MoveAsset(row.AssetId, -1);
    }

    [RelayCommand]
    private void MoveAssetDown(DashboardAssetRowViewModel? row)
    {
        if (row is null) return;
        MoveAsset(row.AssetId, 1);
    }

    [RelayCommand]
    private void RemoveCustomAsset(DashboardAssetRowViewModel? row)
    {
        if (row is null || !row.IsCustom) return;
        _controller.Config.CustomAssets.RemoveAll(a => string.Equals(a.Id, row.AssetId, StringComparison.OrdinalIgnoreCase));
        _controller.Config.EnabledAssetIds.RemoveAll(id => string.Equals(id, row.AssetId, StringComparison.OrdinalIgnoreCase));
        _controller.Config.Volatility.MonitoredAssetIds.RemoveAll(id => string.Equals(id, row.AssetId, StringComparison.OrdinalIgnoreCase));
        _controller.SaveAndApplyConfig(repositionOverlay: true, refreshMarketData: true);
        RebuildAssetsList();
        RebuildAlarmAndRadarLists();
    }

    [RelayCommand]
    private void AddCustomAsset()
    {
        string rawSymbol = NewAssetSymbol.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(rawSymbol))
        {
            NewAssetFeedback = "Escribe un ticker válido (ej. DOGEUSDT o AAPL).";
            return;
        }

        string label = string.IsNullOrWhiteSpace(NewAssetLabel) ? rawSymbol.Replace("USDT", string.Empty) : NewAssetLabel.Trim().ToUpperInvariant();
        if (label.Length > 8)
        {
            label = label[..8];
        }

        string id = label.Replace("=", string.Empty).Replace("^", string.Empty);
        var existing = _controller.GetCatalog();
        if (existing.ContainsKey(id))
        {
            NewAssetFeedback = $"Ya existe un activo con identificador '{id}'.";
            return;
        }

        var custom = new AssetDefinition
        {
            Id = id,
            Symbol = rawSymbol,
            DisplayName = $"{label} ({(NewAssetProvider == MarketProviderKind.Binance ? "Binance" : "Yahoo")})",
            ShortLabel = label,
            IconGlyph = NewAssetProvider == MarketProviderKind.Binance ? "◈" : "◉",
            AccentHex = NewAssetProvider == MarketProviderKind.Binance ? "#F59E0B" : "#38BDF8",
            Provider = NewAssetProvider,
            PrimarySymbol = NewAssetProvider == MarketProviderKind.Binance && !rawSymbol.EndsWith("USDT", StringComparison.OrdinalIgnoreCase)
                ? $"{rawSymbol}USDT"
                : rawSymbol,
            FormatKind = NewAssetFormat,
            DefaultEnabled = true,
            IsCustom = true
        };

        _controller.Config.CustomAssets.Add(custom);
        if (!_controller.Config.EnabledAssetIds.Contains(custom.Id, StringComparer.OrdinalIgnoreCase))
        {
            _controller.Config.EnabledAssetIds.Add(custom.Id);
        }

        NewAssetSymbol = string.Empty;
        NewAssetLabel = string.Empty;
        NewAssetFeedback = $"✓ {custom.ShortLabel} agregado y activado.";
        _controller.SaveAndApplyConfig(repositionOverlay: true, refreshMarketData: true);
        RebuildAssetsList();
        RebuildAlarmAndRadarLists();
    }

    [RelayCommand]
    private void ApplyQuickPercent(string pctText)
    {
        if (!decimal.TryParse(pctText, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal pct))
        {
            return;
        }

        var catalog = _controller.GetCatalog();
        if (!catalog.TryGetValue(NewAlarmAssetId, out var asset)
            || !_controller.Orchestrator.LatestQuotes.TryGetValue(NewAlarmAssetId, out var quote)
            || quote.Price <= 0)
        {
            NewAlarmFeedback = "Espera a recibir precio actual del activo para usar chips %.";
            return;
        }

        decimal target = quote.Price * (1m + pct / 100m);
        NewAlarmCondition = pct < 0 ? AlarmCondition.Below : AlarmCondition.Above;
        NewAlarmTargetInput = asset.FormatKind == PriceFormatKind.Pepe
            ? Math.Round(target / PriceFormatter.DefaultPepeUnitStep, 0).ToString("0")
            : target.ToString(
                asset.FormatKind is PriceFormatKind.Currency2 or PriceFormatKind.FxMxn ? "0.00" : "0",
                System.Globalization.CultureInfo.InvariantCulture);
        NewAlarmFeedback = string.Empty;
    }

    [RelayCommand]
    private void CreateAlarm()
    {
        var catalog = _controller.GetCatalog();
        if (!catalog.TryGetValue(NewAlarmAssetId, out var asset))
        {
            NewAlarmFeedback = "Selecciona un activo válido.";
            return;
        }

        _controller.Orchestrator.LatestQuotes.TryGetValue(NewAlarmAssetId, out var quote);
        if (!PriceFormatter.TryParseUserTargetPrice(asset, NewAlarmTargetInput, quote, out decimal targetPrice, out string displayText))
        {
            NewAlarmFeedback = asset.FormatKind == PriceFormatKind.Pepe
                ? "Ingresa un precio válido o dígitos PEPE (ej. 427)."
                : "Ingresa un precio objetivo numérico válido.";
            return;
        }

        var alarm = new PriceAlarm
        {
            AssetId = asset.Id,
            Condition = NewAlarmCondition,
            TargetPrice = targetPrice,
            TargetDisplay = displayText,
            Enabled = true,
            Triggered = false,
            Note = NewAlarmNote.Trim()
        };

        _controller.Config.Alarms.Add(alarm);
        _controller.SaveAndApplyConfig();

        NewAlarmTargetInput = string.Empty;
        NewAlarmNote = string.Empty;
        NewAlarmPreview = string.Empty;
        NewAlarmFeedback = $"✓ Alarma creada: {asset.ShortLabel} {(alarm.Condition == AlarmCondition.Below ? "≤" : "≥")} {displayText}";
        RebuildAlarmAndRadarLists();
    }

    [RelayCommand]
    private void ResetAlarm(DashboardAlarmRowViewModel? row)
    {
        if (row is null) return;
        row.Alarm.Reset();
        _controller.SaveAndApplyConfig();
        RebuildAlarmAndRadarLists();
    }

    [RelayCommand]
    private void DeleteAlarm(DashboardAlarmRowViewModel? row)
    {
        if (row is null) return;
        _controller.Config.Alarms.RemoveAll(a => a.Id == row.AlarmId);
        _controller.SaveAndApplyConfig();
        RebuildAlarmAndRadarLists();
    }

    [RelayCommand]
    private void PreviewSound()
    {
        _controller.AudioService.PlayPreviewOnce(AlarmSoundStyle, AlarmVolumePercent / 100.0);
    }

    [RelayCommand]
    private void ClearHistory()
    {
        _controller.ClearAlertHistory();
    }

    [RelayCommand]
    private void RequestHotkeyCapture()
    {
        IsCapturingHotkey = true;
        HotkeyCaptureRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private async Task CheckUpdatesAsync()
    {
        if (IsCheckingUpdates) return;
        IsCheckingUpdates = true;
        IsUpdateAvailable = false;
        IsUpdateReadyToInstall = false;
        UpdateDownloadProgress = 0;

        try
        {
            var result = await _controller.UpdateService.CheckForUpdatesAsync();
            UpdateStatusMessage = result.StatusMessage;
            IsUpdateInstalled = result.IsSupported;
            IsUpdateAvailable = result.UpdateAvailable;
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    [RelayCommand]
    private async Task DownloadUpdateAsync()
    {
        if (IsDownloadingUpdate || !IsUpdateAvailable) return;
        IsDownloadingUpdate = true;
        UpdateDownloadProgress = 0;

        var progress = new Progress<int>(pct =>
        {
            UpdateDownloadProgress = pct;
            UpdateStatusMessage = $"Descargando actualización... {pct}%";
        });

        try
        {
            var result = await _controller.UpdateService.DownloadUpdatesAsync(progress);
            UpdateStatusMessage = result.StatusMessage;
            IsUpdateReadyToInstall = result.Succeeded;
            if (result.Succeeded)
            {
                IsUpdateAvailable = false;
                UpdateDownloadProgress = 100;
            }
        }
        finally
        {
            IsDownloadingUpdate = false;
        }
    }

    [RelayCommand]
    private void InstallAndRestart()
    {
        if (!_controller.UpdateService.ApplyUpdatesAndRestart())
        {
            UpdateStatusMessage = _controller.UpdateService.StatusMessage;
        }
    }

    [RelayCommand]
    private void OpenConfigFolder() => _controller.OpenConfigFolder();

    [RelayCommand]
    private void OpenLogsFolder() => _controller.OpenLogsFolder();

    [RelayCommand]
    private void RequestResetDefaults()
    {
        ResetDefaultsConfirmationRequested?.Invoke(this, EventArgs.Empty);
    }

    public void ConfirmResetDefaults()
    {
        _controller.ResetDefaults();
        RefreshAllData();
    }

    private void MoveAsset(string assetId, int delta)
    {
        var list = _controller.Config.EnabledAssetIds;
        int idx = list.FindIndex(id => string.Equals(id, assetId, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        int targetIdx = idx + delta;
        if (targetIdx < 0 || targetIdx >= list.Count) return;

        (list[idx], list[targetIdx]) = (list[targetIdx], list[idx]);
        _controller.SaveAndApplyConfig(repositionOverlay: true);
        RebuildAssetsList();
    }

    private void SaveRadarConfig()
    {
        if (_isLoading) return;
        var v = _controller.Config.Volatility;
        v.Enabled = RadarEnabled;
        v.AlertOnDipBuy = RadarAlertOnDipBuy;
        v.AlertOnPumpSell = RadarAlertOnPumpSell;
        v.CooldownMinutes = Math.Clamp(RadarCooldownMinutes, 1, 1440);
        v.Window15m.Enabled = Radar15mEnabled;
        v.Window15m.ThresholdPercent = Math.Max(0.1m, Radar15mThreshold);
        v.Window1h.Enabled = Radar1hEnabled;
        v.Window1h.ThresholdPercent = Math.Max(0.1m, Radar1hThreshold);
        v.Window4h.Enabled = Radar4hEnabled;
        v.Window4h.ThresholdPercent = Math.Max(0.1m, Radar4hThreshold);
        v.Window24h.Enabled = Radar24hEnabled;
        v.Window24h.ThresholdPercent = Math.Max(0.1m, Radar24hThreshold);
        _controller.SaveAndApplyConfig();
        RefreshQuotesAndRadar();
    }

    private void UpdateAlarmInputPreview()
    {
        if (string.IsNullOrWhiteSpace(NewAlarmTargetInput))
        {
            NewAlarmPreview = string.Empty;
            return;
        }

        var catalog = _controller.GetCatalog();
        if (!catalog.TryGetValue(NewAlarmAssetId, out var asset))
        {
            NewAlarmPreview = string.Empty;
            return;
        }

        _controller.Orchestrator.LatestQuotes.TryGetValue(NewAlarmAssetId, out var quote);
        NewAlarmPreview = PriceFormatter.TryParseUserTargetPrice(asset, NewAlarmTargetInput, quote, out _, out string display)
            ? $"Interpretado como: {display}"
            : "Formato no reconocido";
    }

    private void RebuildMonitorsList()
    {
        AvailableMonitors.Clear();
        var monitors = MonitorHelper.GetAllMonitors();
        foreach (var m in monitors)
        {
            AvailableMonitors.Add(m);
        }

        string? preferred = _controller.Config.MonitorDeviceName;
        SelectedMonitor = monitors.FirstOrDefault(m => string.Equals(m.DeviceName, preferred, StringComparison.OrdinalIgnoreCase))
                          ?? monitors.FirstOrDefault(m => m.IsPrimary)
                          ?? monitors.FirstOrDefault();
    }

    private void RebuildAssetsList()
    {
        Assets.Clear();
        AlarmAssetChoices.Clear();

        var allAssets = AssetCatalog.GetAllAssets(_controller.Config);
        var enabledOrder = _controller.Config.EnabledAssetIds;
        var ordered = allAssets
            .OrderBy(a =>
            {
                int i = enabledOrder.FindIndex(id => string.Equals(id, a.Id, StringComparison.OrdinalIgnoreCase));
                return i >= 0 ? i : 1000;
            })
            .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        int enabledCount = enabledOrder.Count;
        for (int i = 0; i < ordered.Count; i++)
        {
            var asset = ordered[i];
            int orderIdx = enabledOrder.FindIndex(id => string.Equals(id, asset.Id, StringComparison.OrdinalIgnoreCase));
            bool isEnabled = orderIdx >= 0;
            var row = new DashboardAssetRowViewModel(asset, isEnabled, orderIdx, OnAssetRowEnabledChanged)
            {
                CanMoveUp = isEnabled && orderIdx > 0,
                CanMoveDown = isEnabled && orderIdx >= 0 && orderIdx < enabledCount - 1
            };
            if (_controller.Orchestrator.LatestQuotes.TryGetValue(asset.Id, out var quote))
            {
                row.UpdateQuote(quote, _controller.Config.PepeFormat);
            }
            Assets.Add(row);

            AlarmAssetChoices.Add(new AssetPickerItem(asset.Id, $"{asset.IconGlyph} {asset.ShortLabel} — {asset.DisplayName}"));
        }

        if (AlarmAssetChoices.Count > 0 && !AlarmAssetChoices.Any(c => c.Id == NewAlarmAssetId))
        {
            NewAlarmAssetId = AlarmAssetChoices[0].Id;
        }
    }

    private void OnAssetRowEnabledChanged(DashboardAssetRowViewModel row, bool enabled)
    {
        if (_isLoading) return;

        var list = _controller.Config.EnabledAssetIds;
        if (enabled)
        {
            if (!list.Contains(row.AssetId, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(row.AssetId);
            }
        }
        else if (list.Count > 1)
        {
            list.RemoveAll(id => string.Equals(id, row.AssetId, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            _isLoading = true;
            row.IsEnabled = true;
            _isLoading = false;
            return;
        }

        _controller.SaveAndApplyConfig(repositionOverlay: true, refreshMarketData: true);
        RebuildAssetsList();
    }

    private void RebuildAlarmAndRadarLists()
    {
        var catalog = _controller.GetCatalog();

        ActiveAlarms.Clear();
        foreach (var alarm in _controller.Config.Alarms)
        {
            catalog.TryGetValue(alarm.AssetId, out var asset);
            _controller.Orchestrator.LatestQuotes.TryGetValue(alarm.AssetId, out var quote);
            ActiveAlarms.Add(new DashboardAlarmRowViewModel(alarm, asset, quote, OnAlarmRowEnabledChanged));
        }

        MonitoredAssetChips.Clear();
        var monitored = _controller.Config.Volatility.MonitoredAssetIds;
        foreach (var asset in AssetCatalog.GetAllAssets(_controller.Config))
        {
            bool isMon = monitored.Contains(asset.Id, StringComparer.OrdinalIgnoreCase);
            MonitoredAssetChips.Add(new MonitoredAssetChipViewModel(asset, isMon, OnMonitoredChipToggled));
        }

        RefreshRadarSummaries();
    }

    private void OnAlarmRowEnabledChanged(DashboardAlarmRowViewModel row, bool enabled)
    {
        if (_isLoading) return;
        row.Alarm.Enabled = enabled;
        _controller.SaveAndApplyConfig();
        RebuildAlarmAndRadarLists();
    }

    private void OnMonitoredChipToggled(MonitoredAssetChipViewModel chip, bool monitored)
    {
        if (_isLoading) return;
        var list = _controller.Config.Volatility.MonitoredAssetIds;
        if (monitored)
        {
            if (!list.Contains(chip.AssetId, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(chip.AssetId);
            }
        }
        else
        {
            list.RemoveAll(id => string.Equals(id, chip.AssetId, StringComparison.OrdinalIgnoreCase));
        }

        _controller.SaveAndApplyConfig();
        RefreshRadarSummaries();
    }

    private void RebuildHistoryList()
    {
        AlertHistory.Clear();
        foreach (var item in _controller.GetAlertHistory())
        {
            AlertHistory.Add(new DashboardHistoryRowViewModel(item));
        }
    }

    private void RefreshQuotesAndRadar()
    {
        var quotes = _controller.Orchestrator.LatestQuotes;
        var pepeMode = _controller.Config.PepeFormat;
        foreach (var row in Assets)
        {
            quotes.TryGetValue(row.AssetId, out var q);
            row.UpdateQuote(q, pepeMode);
        }

        RefreshRadarSummaries();
    }

    private void RefreshRadarSummaries()
    {
        RadarAssets.Clear();
        var summaries = _controller.AlertEngine.ComputeRadarMetrics(
            _controller.Config,
            _controller.GetCatalog(),
            _controller.Orchestrator.LatestQuotes,
            _controller.Orchestrator.History);

        foreach (var summary in summaries)
        {
            RadarAssets.Add(new DashboardRadarAssetViewModel(summary));
        }
    }

    private void RefreshHeaderState()
    {
        IsWsConnected = _controller.Orchestrator.BinanceWsConnected;
        ConnectionBadgeText = IsWsConnected ? "WS EN VIVO" : "REST FALLBACK";
        ProviderHealthSummary = _controller.Orchestrator.ProviderHealthSummary;
        LastSyncText = _controller.Orchestrator.LastSyncUtc is DateTime syncUtc
            ? $"Sync: {syncUtc.ToLocalTime():HH:mm:ss}"
            : "Sincronizando...";
        IsRinging = _controller.IsRinging;
        IsOverlayLocked = _controller.IsOverlayLocked;

        HotkeyWarnings.Clear();
        foreach (var warning in _controller.HotkeyWarnings)
        {
            HotkeyWarnings.Add(warning);
        }
    }

    private void OnControllerStateChanged(object? sender, EventArgs e) => RefreshHeaderState();
    private void OnControllerQuotesRefreshed(object? sender, EventArgs e)
    {
        RefreshHeaderState();
        RefreshQuotesAndRadar();
    }

    private void OnControllerHistoryChanged(object? sender, EventArgs e)
    {
        RebuildHistoryList();
        RebuildAlarmAndRadarLists();
    }

    private void OnControllerRingingChanged(object? sender, bool isRinging) => IsRinging = isRinging;

    private void OnStartupUpdateAvailable(object? sender, UpdateCheckResult result)
    {
        IsUpdateAvailable = result.UpdateAvailable;
        UpdateStatusMessage = result.StatusMessage;
    }

    public void Cleanup()
    {
        _controller.StateChanged -= OnControllerStateChanged;
        _controller.QuotesRefreshed -= OnControllerQuotesRefreshed;
        _controller.HistoryChanged -= OnControllerHistoryChanged;
        _controller.RingingChanged -= OnControllerRingingChanged;
        _controller.StartupUpdateAvailable -= OnStartupUpdateAvailable;
    }

    internal static Brush CreateFrozenBrush(string hex, string fallbackHex)
    {
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        catch (FormatException)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallbackHex));
            brush.Freeze();
            return brush;
        }
    }
}
