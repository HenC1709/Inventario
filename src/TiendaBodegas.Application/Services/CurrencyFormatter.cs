using System.Globalization;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Shared monetary formatting utility supporting the active store currencies (<c>USD</c>, <c>COP</c>, <c>EUR</c>).
/// </summary>
public static class CurrencyFormatter
{
    private static readonly CultureInfo NumberCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly NumberFormatInfo CopNumberFormat = new()
    {
        NumberGroupSeparator = ".",
        NumberDecimalSeparator = ",",
        NumberGroupSizes = [3]
    };

    private const decimal MaxRateDeviationFactor = 3m;

    private static readonly IReadOnlyDictionary<string, decimal> ReferenceRatesPerUsd =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["USD"] = 1m,
            ["COP"] = 4200m,
            ["EUR"] = 0.92m
        };

    /// <summary>
    /// Formats a decimal monetary amount according to the active ISO currency code or symbol.
    /// COP uses Colombian regional grouping (<c>$300.000</c>, <c>$1.250.000</c>, <c>$0</c>).
    /// </summary>
    /// <param name="amount">Monetary value to format.</param>
    /// <param name="currencyCodeOrSymbol">Active currency code (<c>USD</c>, <c>COP</c>, <c>EUR</c>) or symbol.</param>
    /// <param name="includeCodePrefix">Whether to prepend <c>COP </c> when formatting Colombian pesos (defaults to <c>false</c>).</param>
    public static string Format(decimal amount, string? currencyCodeOrSymbol, bool includeCodePrefix = false)
    {
        var token = (currencyCodeOrSymbol ?? "USD").Trim().ToUpperInvariant();
        var sign = amount < 0m ? "-" : string.Empty;
        var absAmount = Math.Abs(amount);

        if (token is "EUR" or "€")
            return $"{sign}€{absAmount.ToString("#,##0.00", NumberCulture)}";

        if (token == "COP")
        {
            var hasFraction = absAmount != Math.Truncate(absAmount);
            var numberText = absAmount.ToString(hasFraction ? "#,##0.00" : "#,##0", CopNumberFormat);
            return includeCodePrefix ? $"{sign}COP ${numberText}" : $"{sign}${numberText}";
        }

        return $"{sign}${absAmount.ToString("#,##0.00", NumberCulture)}";
    }

    /// <summary>
    /// Normalizes a currency code to uppercase, defaulting to <c>USD</c> when null or whitespace.
    /// </summary>
    public static string NormalizeCurrencyCode(string? currencyCode)
    {
        return string.IsNullOrWhiteSpace(currencyCode)
            ? "USD"
            : currencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>
    /// Returns whether <paramref name="currencyCode"/> is in the allowed store currency whitelist.
    /// </summary>
    public static bool IsSupportedCurrency(string? currencyCode) =>
        !string.IsNullOrWhiteSpace(currencyCode) && ReferenceRatesPerUsd.ContainsKey(currencyCode.Trim());

    /// <summary>
    /// Resolves the local reference cross-rate between two supported currencies.
    /// </summary>
    public static bool TryGetReferenceRate(string? fromCurrency, string? toCurrency, out decimal crossRate)
    {
        crossRate = 0m;
        if (string.IsNullOrWhiteSpace(fromCurrency) || string.IsNullOrWhiteSpace(toCurrency))
            return false;

        if (!ReferenceRatesPerUsd.TryGetValue(fromCurrency.Trim(), out var fromPerUsd)
            || !ReferenceRatesPerUsd.TryGetValue(toCurrency.Trim(), out var toPerUsd))
        {
            return false;
        }

        crossRate = toPerUsd / fromPerUsd;
        return true;
    }

    /// <summary>
    /// Checks that an exchange rate is positive and stays within a 3x sanity band around the local reference rate.
    /// </summary>
    public static bool IsExchangeRateWithinSanityBounds(string? fromCurrency, string? toCurrency, decimal rate)
    {
        if (rate <= 0m)
            return false;

        if (string.Equals(fromCurrency?.Trim(), toCurrency?.Trim(), StringComparison.OrdinalIgnoreCase))
            return rate == 1m;

        if (!TryGetReferenceRate(fromCurrency, toCurrency, out var referenceRate))
            return false;

        var minRate = referenceRate / MaxRateDeviationFactor;
        var maxRate = referenceRate * MaxRateDeviationFactor;
        return rate >= minRate && rate <= maxRate;
    }
}
