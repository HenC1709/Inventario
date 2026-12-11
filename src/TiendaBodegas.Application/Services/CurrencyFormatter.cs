using System.Globalization;

namespace TiendaBodegas.Application.Services;

/// <summary>
/// Shared monetary formatting utility supporting the active store currencies (<c>USD</c>, <c>COP</c>, <c>EUR</c>).
/// </summary>
public static class CurrencyFormatter
{
    private static readonly CultureInfo NumberCulture = CultureInfo.GetCultureInfo("en-US");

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
    /// </summary>
    /// <param name="amount">Monetary value to format.</param>
    /// <param name="currencyCodeOrSymbol">Active currency code (<c>USD</c>, <c>COP</c>, <c>EUR</c>) or symbol.</param>
    /// <param name="includeCodePrefix">Whether to prepend <c>COP </c> when formatting Colombian pesos.</param>
    public static string Format(decimal amount, string? currencyCodeOrSymbol, bool includeCodePrefix = true)
    {
        var token = (currencyCodeOrSymbol ?? "USD").Trim().ToUpperInvariant();

        if (token is "EUR" or "€")
            return "€" + amount.ToString("#,##0.00", NumberCulture);

        if (token == "COP")
        {
            var hasFraction = amount != Math.Truncate(amount);
            var numberText = amount.ToString(hasFraction ? "#,##0.00" : "#,##0", NumberCulture);
            return includeCodePrefix ? $"COP ${numberText}" : $"${numberText}";
        }

        return "$" + amount.ToString("#,##0.00", NumberCulture);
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
