using System.Globalization;
using System.Text;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Parses and formats monetary text inputs supporting dot thousands grouping (e.g. <c>300.000</c>, <c>1.250.000,50</c>)
/// as well as standard decimal notation (e.g. <c>12.50</c>, <c>2.5</c>).
/// </summary>
public static class MonetaryInputParser
{
    /// <summary>Parses a non-negative monetary amount from user input text.</summary>
    public static bool TryParseNonNegative(string? text, string? currencyCode, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var trimmed = text.Trim()
            .Replace("COP", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("USD", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("EUR", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("$", string.Empty, StringComparison.Ordinal)
            .Replace("€", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);

        if (string.IsNullOrEmpty(trimmed))
            return false;

        var dotCount = trimmed.Count(c => c == '.');
        var commaCount = trimmed.Count(c => c == ',');

        if (dotCount > 0 && commaCount > 0)
        {
            trimmed = trimmed.LastIndexOf(',') > trimmed.LastIndexOf('.')
                ? trimmed.Replace(".", string.Empty, StringComparison.Ordinal).Replace(',', '.')
                : trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (commaCount > 1)
        {
            trimmed = trimmed.Replace(",", string.Empty, StringComparison.Ordinal);
        }
        else if (dotCount > 1)
        {
            trimmed = trimmed.Replace(".", string.Empty, StringComparison.Ordinal);
        }
        else if (commaCount == 1)
        {
            var parts = trimmed.Split(',');
            trimmed = IsThousandsGroup(parts[0], parts[1])
                ? parts[0] + parts[1]
                : parts[0] + "." + parts[1];
        }
        else if (dotCount == 1)
        {
            var parts = trimmed.Split('.');
            if (IsThousandsGroup(parts[0], parts[1]))
                trimmed = parts[0] + parts[1];
        }

        return decimal.TryParse(trimmed, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            && value >= 0m;
    }

    /// <summary>Parses a strictly positive monetary amount from user input text.</summary>
    public static bool TryParsePositive(string? text, string? currencyCode, out decimal value)
    {
        return TryParseNonNegative(text, currencyCode, out value) && value > 0m;
    }

    /// <summary>
    /// Formats a numeric amount for editable TextBoxes using dot thousands grouping and optional comma decimals
    /// (for example: <c>300000</c> -> <c>300.000</c>, <c>12500.5</c> -> <c>12.500,5</c>, <c>100</c> -> <c>100</c>).
    /// </summary>
    public static string FormatEditableAmount(decimal amount, string? currencyCode = null)
    {
        var decimals = string.Equals(currencyCode, "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;
        var rounded = Math.Round(Math.Max(0m, amount), decimals, MidpointRounding.AwayFromZero);
        var raw = decimals == 0
            ? rounded.ToString("0", CultureInfo.InvariantCulture)
            : rounded.ToString("0.##", CultureInfo.InvariantCulture);

        var parts = raw.Split('.');
        var groupedInteger = GroupDigitsWithDots(parts[0]);
        return parts.Length == 2 ? $"{groupedInteger},{parts[1]}" : groupedInteger;
    }

    /// <summary>Groups a string of integer digits from right to left using dots every 3 digits.</summary>
    public static string GroupDigitsWithDots(string digits)
    {
        if (string.IsNullOrEmpty(digits) || digits.Length <= 3)
            return digits;

        var sb = new StringBuilder(digits.Length + (digits.Length / 3));
        var firstGroupLen = digits.Length % 3;
        if (firstGroupLen == 0)
            firstGroupLen = 3;

        sb.Append(digits, 0, firstGroupLen);
        for (var i = firstGroupLen; i < digits.Length; i += 3)
        {
            sb.Append('.');
            sb.Append(digits, i, 3);
        }

        return sb.ToString();
    }

    private static bool IsThousandsGroup(string integerPart, string trailingPart)
    {
        return trailingPart.Length == 3
            && trailingPart.All(char.IsDigit)
            && integerPart.Length is >= 1 and <= 3
            && integerPart.All(char.IsDigit)
            && !string.Equals(integerPart, "0", StringComparison.Ordinal);
    }
}
