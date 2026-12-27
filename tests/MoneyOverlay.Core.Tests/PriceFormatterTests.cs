using MoneyOverlay.Core.Assets;
using Xunit;

namespace MoneyOverlay.Core.Tests;

public class PriceFormatterTests
{
    private static readonly AssetDefinition Btc = AssetCatalog.FindById("BTC")!;
    private static readonly AssetDefinition Pepe = AssetCatalog.FindById("PEPE")!;
    private static readonly AssetDefinition Ndx = AssetCatalog.FindById("NDX")!;
    private static readonly AssetDefinition Sol = AssetCatalog.FindById("SOL")!;
    private static readonly AssetDefinition Mxn = AssetCatalog.FindById("MXN")!;

    [Theory]
    [InlineData(PepeFormatMode.Digits, "$0.00000427")]
    [InlineData(PepeFormatMode.Compact, "$0.0₅427")]
    [InlineData(PepeFormatMode.Sig4, "$0.000004270")]
    [InlineData(PepeFormatMode.Dec4, "$0.00000427")]
    public void FormatPepePrice_SupportsAllModes(PepeFormatMode mode, string expected)
    {
        var result = PriceFormatter.FormatPepePrice(0.00000427m, "0.0000042700", mode);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void FormatPepePrice_CompactRoundsLongActiveDigits()
    {
        var result = PriceFormatter.FormatPepePrice(0.0000042789m, null, PepeFormatMode.Compact);
        Assert.Equal("$0.0₅4279", result);
    }

    [Fact]
    public void FormatPepePrice_HandlesNonPositiveValues()
    {
        Assert.Equal("$0.00", PriceFormatter.FormatPepePrice(0m, null, PepeFormatMode.Compact));
        Assert.Equal("$0", PriceFormatter.FormatPepePrice(-1m, null, PepeFormatMode.Digits));
    }

    [Fact]
    public void FormatOverlayPrice_FormatsMajorAssets()
    {
        var btcQuote = new AssetQuote("BTC", 95123.45m, 2.34m, Source: "test");
        var ndxQuote = new AssetQuote("NDX", 21000.4m, -1.25m, Source: "test");
        var solQuote = new AssetQuote("SOL", 184.5m, 0m, Source: "test");
        var mxnQuote = new AssetQuote("MXN", 19.876m, 0.12m, Source: "test");

        Assert.Equal("$95,123", PriceFormatter.FormatOverlayPrice(Btc, btcQuote, PepeFormatMode.Compact));
        Assert.Equal("21,000", PriceFormatter.FormatOverlayPrice(Ndx, ndxQuote, PepeFormatMode.Compact));
        Assert.Equal("$184.50", PriceFormatter.FormatOverlayPrice(Sol, solQuote, PepeFormatMode.Compact));
        Assert.Equal("$19.88", PriceFormatter.FormatOverlayPrice(Mxn, mxnQuote, PepeFormatMode.Compact));
    }

    [Fact]
    public void TryParseUserTargetPrice_PepeShorthandWithoutLiveQuote_UsesDefaultUnitStep()
    {
        var ok = PriceFormatter.TryParseUserTargetPrice(
            Pepe,
            "427",
            currentQuote: null,
            out var targetPrice,
            out var displayText);

        Assert.True(ok);
        Assert.Equal(427m * PriceFormatter.DefaultPepeUnitStep, targetPrice);
        Assert.Equal("$0.0₅427", displayText);
    }

    [Fact]
    public void TryParseUserTargetPrice_PepeShorthandWithLiveQuote_MatchesQuoteScale()
    {
        var lowQuote = new AssetQuote("PEPE", 0.00000412m, 0m, Source: "test");
        var okLow = PriceFormatter.TryParseUserTargetPrice(Pepe, "427", lowQuote, out var targetLow, out var displayLow);
        Assert.True(okLow);
        Assert.Equal(0.00000427m, targetLow);
        Assert.Equal("$0.0₅427", displayLow);

        var highQuote = new AssetQuote("PEPE", 0.0000412m, 0m, Source: "test");
        var okHigh = PriceFormatter.TryParseUserTargetPrice(Pepe, "427", highQuote, out var targetHigh, out var displayHigh);
        Assert.True(okHigh);
        Assert.Equal(0.0000427m, targetHigh);
        Assert.Equal("$0.0₄427", displayHigh);
    }

    [Fact]
    public void TryParseUserTargetPrice_PepeFullAndSubscriptInputs_ParseCorrectly()
    {
        var okFull = PriceFormatter.TryParseUserTargetPrice(Pepe, "0.00000427", null, out var targetFull, out var displayFull);
        Assert.True(okFull);
        Assert.Equal(0.00000427m, targetFull);
        Assert.Equal("$0.0₅427", displayFull);

        var okSub = PriceFormatter.TryParseUserTargetPrice(Pepe, "$0.0₅427", null, out var targetSub, out var displaySub);
        Assert.True(okSub);
        Assert.Equal(0.00000427m, targetSub);
        Assert.Equal("$0.0₅427", displaySub);
    }

    [Fact]
    public void TryParseUserTargetPrice_BtcWithDollarAndComma_ParsesCorrectly()
    {
        var ok = PriceFormatter.TryParseUserTargetPrice(Btc, "$95,000", null, out var targetPrice, out var displayText);

        Assert.True(ok);
        Assert.Equal(95000m, targetPrice);
        Assert.Equal("$95,000", displayText);
    }

    [Theory]
    [InlineData("21000")]
    [InlineData("21,000")]
    public void TryParseUserTargetPrice_NdxPoints_ParsesCorrectly(string input)
    {
        var ok = PriceFormatter.TryParseUserTargetPrice(Ndx, input, null, out var targetPrice, out var displayText);

        Assert.True(ok);
        Assert.Equal(21000m, targetPrice);
        Assert.Equal("21,000", displayText);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-500")]
    [InlineData("$0")]
    public void TryParseUserTargetPrice_InvalidInputs_ReturnFalse(string input)
    {
        Assert.False(PriceFormatter.TryParseUserTargetPrice(Btc, input, null, out var btcPrice, out var btcDisplay));
        Assert.Equal(0m, btcPrice);
        Assert.Equal(string.Empty, btcDisplay);

        Assert.False(PriceFormatter.TryParseUserTargetPrice(Pepe, input, null, out var pepePrice, out var pepeDisplay));
        Assert.Equal(0m, pepePrice);
        Assert.Equal(string.Empty, pepeDisplay);
    }

    [Fact]
    public void FormatChangeBadge_FormatsSignsCorrectly()
    {
        Assert.Equal("+3.45%", PriceFormatter.FormatChangeBadge(3.45m));
        Assert.Equal("-1.20%", PriceFormatter.FormatChangeBadge(-1.2m));
        Assert.Equal("0.00%", PriceFormatter.FormatChangeBadge(0m));
    }
}
