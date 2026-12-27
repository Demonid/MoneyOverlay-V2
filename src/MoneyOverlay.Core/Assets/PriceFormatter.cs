using System.Globalization;
using System.Text;

namespace MoneyOverlay.Core.Assets;

public static class PriceFormatter
{
    public const decimal DefaultPepeUnitStep = 1e-8m;

    private static readonly char[] SubscriptDigits =
        ['₀', '₁', '₂', '₃', '₄', '₅', '₆', '₇', '₈', '₉'];

    public static string FormatOverlayPrice(
        AssetDefinition asset,
        AssetQuote quote,
        PepeFormatMode pepeMode)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(quote);

        return asset.FormatKind == PriceFormatKind.Pepe
            ? FormatPepePrice(quote.Price, quote.RawPriceString, pepeMode)
            : FormatAssetPrice(asset, quote.Price, quote.RawPriceString);
    }

    public static string FormatAssetPrice(
        AssetDefinition asset,
        decimal price,
        string? rawString = null)
    {
        ArgumentNullException.ThrowIfNull(asset);

        return asset.FormatKind switch
        {
            PriceFormatKind.Currency0 => $"${Math.Round(price, 0, MidpointRounding.AwayFromZero).ToString("#,##0", CultureInfo.InvariantCulture)}",
            PriceFormatKind.Currency2 => $"${price.ToString("#,##0.00", CultureInfo.InvariantCulture)}",
            PriceFormatKind.Points0 => Math.Round(price, 0, MidpointRounding.AwayFromZero).ToString("#,##0", CultureInfo.InvariantCulture),
            PriceFormatKind.FxMxn => $"${price.ToString("0.00", CultureInfo.InvariantCulture)}",
            PriceFormatKind.Pepe => FormatPepePrice(price, rawString, PepeFormatMode.Compact),
            _ => $"${price.ToString("#,##0.00", CultureInfo.InvariantCulture)}"
        };
    }

    public static string FormatPepePrice(
        decimal price,
        string? rawString,
        PepeFormatMode mode)
    {
        if (price <= 0m && !TryParseCleanDecimal(rawString, out price))
        {
            return mode == PepeFormatMode.Compact ? "$0.00" : "$0";
        }

        if (price <= 0m)
        {
            return mode == PepeFormatMode.Compact ? "$0.00" : "$0";
        }

        var normalizedDigits = NormalizeDecimalString(price, rawString);

        return mode switch
        {
            PepeFormatMode.Digits => $"${normalizedDigits}",
            PepeFormatMode.Compact => FormatPepeCompact(normalizedDigits, price),
            PepeFormatMode.Sig4 => FormatSignificantDigits(price, 4),
            PepeFormatMode.Dec4 => FormatPepeDec4(price),
            _ => FormatPepeCompact(normalizedDigits, price)
        };
    }

    public static bool TryParseUserTargetPrice(
        AssetDefinition asset,
        string rawInput,
        AssetQuote? currentQuote,
        out decimal targetPrice,
        out string displayText)
    {
        ArgumentNullException.ThrowIfNull(asset);

        targetPrice = 0m;
        displayText = string.Empty;

        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return false;
        }

        var cleaned = rawInput.Trim()
            .Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        if (asset.FormatKind == PriceFormatKind.Pepe)
        {
            if (TryExpandSubscriptDecimal(cleaned, out var expanded))
            {
                cleaned = expanded;
            }

            if (cleaned.All(char.IsAsciiDigit) && cleaned.Length > 0)
            {
                if (!decimal.TryParse(cleaned, NumberStyles.Integer, CultureInfo.InvariantCulture, out var shorthandValue)
                    || shorthandValue <= 0m)
                {
                    return false;
                }

                var unitStep = ResolvePepeUnitStep(shorthandValue, currentQuote);
                targetPrice = shorthandValue * unitStep;
                if (targetPrice <= 0m)
                {
                    return false;
                }

                displayText = FormatPepePrice(targetPrice, null, PepeFormatMode.Compact);
                return true;
            }

            if (decimal.TryParse(
                    cleaned,
                    NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var parsedPepe)
                && parsedPepe > 0m)
            {
                targetPrice = parsedPepe;
                displayText = FormatPepePrice(targetPrice, cleaned, PepeFormatMode.Compact);
                return true;
            }

            return false;
        }

        if (decimal.TryParse(
                cleaned,
                NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture,
                out var parsed)
            && parsed > 0m)
        {
            targetPrice = parsed;
            displayText = FormatAssetPrice(asset, targetPrice);
            return true;
        }

        return false;
    }

    public static string FormatChangeBadge(decimal changePercent)
    {
        var sign = changePercent > 0m ? "+" : string.Empty;
        return $"{sign}{changePercent.ToString("0.00", CultureInfo.InvariantCulture)}%";
    }

    private static decimal ResolvePepeUnitStep(decimal shorthandValue, AssetQuote? currentQuote)
    {
        if (currentQuote is null || currentQuote.Price <= 0m)
        {
            return DefaultPepeUnitStep;
        }

        var reference = (double)currentQuote.Price;
        var raw = (double)shorthandValue;
        var bestExponent = -8;
        var bestDistance = double.MaxValue;

        for (var exp = -12; exp <= -1; exp++)
        {
            var candidate = raw * Math.Pow(10, exp);
            if (candidate <= 0d)
            {
                continue;
            }

            var distance = Math.Abs(Math.Log10(candidate / reference));
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestExponent = exp;
            }
        }

        return (decimal)Math.Pow(10, bestExponent);
    }

    private static string FormatPepeCompact(string normalizedDigits, decimal price)
    {
        if (price >= 0.01m)
        {
            return $"${price.ToString("0.####", CultureInfo.InvariantCulture)}";
        }

        var dotIndex = normalizedDigits.IndexOf('.');
        if (dotIndex < 0)
        {
            return $"${normalizedDigits}";
        }

        var fraction = normalizedDigits[(dotIndex + 1)..];
        var zeroCount = 0;
        while (zeroCount < fraction.Length && fraction[zeroCount] == '0')
        {
            zeroCount++;
        }

        if (zeroCount < 2 || zeroCount >= fraction.Length)
        {
            return $"${normalizedDigits}";
        }

        var activeDigits = fraction[zeroCount..];
        if (activeDigits.Length > 4)
        {
            var rounded = RoundDecimalToSignificantDigits(price, 4);
            var roundedStr = rounded.ToString("0.############################", CultureInfo.InvariantCulture);
            var roundedDot = roundedStr.IndexOf('.');
            if (roundedDot >= 0)
            {
                var rFrac = roundedStr[(roundedDot + 1)..];
                zeroCount = 0;
                while (zeroCount < rFrac.Length && rFrac[zeroCount] == '0')
                {
                    zeroCount++;
                }

                activeDigits = zeroCount < rFrac.Length ? rFrac[zeroCount..].TrimEnd('0') : rFrac;
            }
        }
        else
        {
            activeDigits = activeDigits.TrimEnd('0');
        }

        if (string.IsNullOrEmpty(activeDigits))
        {
            activeDigits = "0";
        }

        return $"$0.0{ToSubscript(zeroCount)}{activeDigits}";
    }

    private static string FormatSignificantDigits(decimal price, int significantDigits)
    {
        var rounded = RoundDecimalToSignificantDigits(price, significantDigits);
        var formatted = rounded.ToString("0.############################", CultureInfo.InvariantCulture);
        if (!formatted.Contains('.'))
        {
            return $"${formatted}";
        }

        var dot = formatted.IndexOf('.');
        var frac = formatted[(dot + 1)..];
        var leadingZeros = 0;
        while (leadingZeros < frac.Length && frac[leadingZeros] == '0')
        {
            leadingZeros++;
        }

        var intPart = formatted[..dot];
        var intDigits = intPart == "0" ? 0 : intPart.Length;
        var neededDecimals = intDigits > 0
            ? Math.Max(0, significantDigits - intDigits)
            : leadingZeros + significantDigits;

        return $"${rounded.ToString($"F{Math.Min(neededDecimals, 16)}", CultureInfo.InvariantCulture)}";
    }

    private static string FormatPepeDec4(decimal price)
    {
        if (price >= 0.01m)
        {
            return $"${price.ToString("0.0000", CultureInfo.InvariantCulture)}";
        }

        if (price >= 0.0001m)
        {
            return $"${price.ToString("0.000000", CultureInfo.InvariantCulture)}";
        }

        return $"${price.ToString("0.00000000", CultureInfo.InvariantCulture)}";
    }

    private static decimal RoundDecimalToSignificantDigits(decimal value, int digits)
    {
        if (value == 0m)
        {
            return 0m;
        }

        var abs = Math.Abs(value);
        var magnitude = (int)Math.Floor(Math.Log10((double)abs));
        var scale = digits - 1 - magnitude;

        if (scale >= 0)
        {
            var clampedScale = Math.Min(scale, 28);
            return Math.Round(value, clampedScale, MidpointRounding.AwayFromZero);
        }

        var factor = (decimal)Math.Pow(10, -scale);
        return Math.Round(value / factor, 0, MidpointRounding.AwayFromZero) * factor;
    }

    private static string NormalizeDecimalString(decimal price, string? rawString)
    {
        if (!string.IsNullOrWhiteSpace(rawString) &&
            !rawString.Contains('e', StringComparison.OrdinalIgnoreCase) &&
            TryParseCleanDecimal(rawString, out var parsed) &&
            parsed > 0m)
        {
            var trimmed = rawString.Trim().Replace("$", string.Empty, StringComparison.Ordinal);
            if (trimmed.Contains('.'))
            {
                trimmed = trimmed.TrimEnd('0').TrimEnd('.');
            }

            if (!string.IsNullOrEmpty(trimmed))
            {
                return trimmed;
            }
        }

        var formatted = price.ToString("0.############################", CultureInfo.InvariantCulture);
        return formatted.Contains('.') ? formatted.TrimEnd('0').TrimEnd('.') : formatted;
    }

    private static bool TryParseCleanDecimal(string? raw, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var cleaned = raw.Trim()
            .Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace(",", string.Empty, StringComparison.Ordinal);

        return decimal.TryParse(
            cleaned,
            NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent | NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out value);
    }

    private static string ToSubscript(int value)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(ch is >= '0' and <= '9' ? SubscriptDigits[ch - '0'] : ch);
        }
        return sb.ToString();
    }

    private static bool TryExpandSubscriptDecimal(string input, out string expanded)
    {
        expanded = input;
        if (!input.StartsWith("0.0", StringComparison.Ordinal))
        {
            return false;
        }

        var i = 3;
        var zeroDigits = new StringBuilder();
        while (i < input.Length)
        {
            var idx = Array.IndexOf(SubscriptDigits, input[i]);
            if (idx < 0)
            {
                break;
            }

            zeroDigits.Append(idx);
            i++;
        }

        if (zeroDigits.Length == 0 || i >= input.Length)
        {
            return false;
        }

        if (!int.TryParse(zeroDigits.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var zeroCount)
            || zeroCount is < 1 or > 20)
        {
            return false;
        }

        var tail = input[i..];
        if (!tail.All(char.IsAsciiDigit))
        {
            return false;
        }

        expanded = "0." + new string('0', zeroCount) + tail;
        return true;
    }
}
