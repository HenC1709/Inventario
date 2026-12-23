using System.Globalization;
using System.Windows.Data;
using TiendaBodegas.Application.Services;

namespace TiendaBodegas.UI.Converters;

/// <summary>
/// WPF multi-value converter formatting decimal monetary values according to the active currency code (<c>USD</c>, <c>COP</c>, <c>EUR</c>).
/// </summary>
public sealed class CurrencyAmountConverter : IMultiValueConverter
{
    /// <summary>
    /// Formats a monetary amount according to the active ISO currency code (or symbol).
    /// </summary>
    public static string Format(decimal amount, string? currencyCodeOrSymbol, bool includeCodePrefix = false)
        => CurrencyFormatter.Format(amount, currencyCodeOrSymbol, includeCodePrefix);

    /// <summary>
    /// Formats <c>values[0]</c> (decimal amount) using <c>values[1]</c> (currency code or symbol).
    /// Pass <c>WithPrefix</c> as converter parameter to prepend <c>COP </c>.
    /// </summary>
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length == 0 || values[0] is not decimal amount)
            return string.Empty;

        var currency = values.Length > 1 && values[1] is string s && !string.IsNullOrWhiteSpace(s)
            ? s
            : "USD";

        var includeCodePrefix = parameter is string param
            && string.Equals(param.Trim(), "WithPrefix", StringComparison.OrdinalIgnoreCase);

        return Format(amount, currency, includeCodePrefix);
    }

    /// <summary>
    /// Not supported (one-way converter).
    /// </summary>
    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
