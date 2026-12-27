using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using MoneyOverlay.Core.Assets;

namespace MoneyOverlay.App.ViewModels;

public enum PriceDirection
{
    None = 0,
    Up = 1,
    Down = 2
}

/// <summary>
/// ViewModel for a single asset tile inside the Overlay HUD and collapsed Dynamic Pill.
/// </summary>
public sealed partial class AssetTileViewModel : ObservableObject
{
    private static readonly SolidColorBrush DefaultAccentBrush = CreateFrozenBrush("#38BDF8");

    private decimal _lastRawPrice;
    private bool _hasLastPrice;

    [ObservableProperty]
    private string _assetId = string.Empty;

    [ObservableProperty]
    private string _shortLabel = string.Empty;

    [ObservableProperty]
    private string _displayName = string.Empty;

    [ObservableProperty]
    private string _iconGlyph = string.Empty;

    [ObservableProperty]
    private Brush _accentBrush = DefaultAccentBrush;

    [ObservableProperty]
    private string _formattedPrice = "—";

    [ObservableProperty]
    private string _changeText = "0.00%";

    [ObservableProperty]
    private string _miniChangeText = "0.0%";

    [ObservableProperty]
    private decimal _change24hPercent;

    [ObservableProperty]
    private bool _isPositive;

    [ObservableProperty]
    private bool _isNegative;

    [ObservableProperty]
    private bool _isNeutral = true;

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _source = string.Empty;

    [ObservableProperty]
    private PriceDirection _priceDirection = PriceDirection.None;

    [ObservableProperty]
    private int _flashTrigger;

    public AssetDefinition Definition { get; private set; }

    public AssetTileViewModel(AssetDefinition definition)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        UpdateDefinition(definition);
    }

    public void UpdateDefinition(AssetDefinition definition)
    {
        Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        AssetId = definition.Id;
        ShortLabel = string.IsNullOrWhiteSpace(definition.ShortLabel) ? definition.Id : definition.ShortLabel;
        DisplayName = definition.DisplayName;
        IconGlyph = definition.IconGlyph;
        AccentBrush = CreateFrozenBrush(definition.AccentHex);
    }

    public void ApplyQuote(AssetQuote quote, PepeFormatMode pepeFormat, bool enableFlash)
    {
        ArgumentNullException.ThrowIfNull(quote);

        PriceDirection nextDirection = PriceDirection.None;
        if (_hasLastPrice && quote.Price > 0m && quote.Price != _lastRawPrice)
        {
            nextDirection = quote.Price > _lastRawPrice ? PriceDirection.Up : PriceDirection.Down;
        }

        _lastRawPrice = quote.Price;
        _hasLastPrice = quote.Price > 0m;

        FormattedPrice = quote.Price > 0m
            ? PriceFormatter.FormatOverlayPrice(Definition, quote, pepeFormat)
            : "—";

        Change24hPercent = quote.Change24hPercent;
        ChangeText = PriceFormatter.FormatChangeBadge(quote.Change24hPercent);
        MiniChangeText = FormatMiniChange(quote.Change24hPercent);

        IsPositive = quote.Change24hPercent > 0.005m;
        IsNegative = quote.Change24hPercent < -0.005m;
        IsNeutral = !IsPositive && !IsNegative;
        HasData = quote.Price > 0m;
        Source = quote.Source ?? string.Empty;

        if (nextDirection != PriceDirection.None && enableFlash)
        {
            PriceDirection = nextDirection;
            FlashTrigger++;
        }
        else if (nextDirection != PriceDirection.None)
        {
            PriceDirection = nextDirection;
        }
    }

    private static string FormatMiniChange(decimal pct)
    {
        if (pct > 0m) return $"+{pct:0.0}%";
        if (pct < 0m) return $"{pct:0.0}%";
        return "0.0%";
    }

    private static SolidColorBrush CreateFrozenBrush(string? hex)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) &&
                ColorConverter.ConvertFromString(hex) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch (FormatException)
        {
            // Fallback below for malformed custom accent hex
        }

        var fallback = new SolidColorBrush(Color.FromRgb(0x38, 0xBD, 0xF8));
        fallback.Freeze();
        return fallback;
    }
}
