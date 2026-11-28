using System.Text.Json.Serialization;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Persisted application-wide store and inventory configuration preferences.
/// </summary>
public class AppSettings
{
    [JsonInclude]
    [JsonPropertyName("NombreNegocio")]
    public string BusinessName { get; private set; } = "Almacén Central";

    [JsonInclude]
    [JsonPropertyName("MonedaPrincipal")]
    public string CurrencyCode { get; private set; } = "USD";

    [JsonInclude]
    [JsonPropertyName("UmbralBajoStock")]
    public int DefaultLowStockThreshold { get; private set; } = 10;

    /// <summary>
    /// Gets the persisted visual theme preference (<see cref="ThemeModes"/>): Light, Dark, or System.
    /// </summary>
    [JsonInclude]
    [JsonPropertyName("Tema")]
    public string ThemeMode { get; private set; } = ThemeModes.Light;

    /// <summary>Gets the owner-configured base shipping fee applied to dispatches.</summary>
    [JsonInclude]
    [JsonPropertyName("TarifaBaseEnvio")]
    public decimal ShippingBaseFee { get; private set; }

    /// <summary>Gets the owner-configured shipping rate per kilometer.</summary>
    [JsonInclude]
    [JsonPropertyName("TarifaPorKm")]
    public decimal ShippingRatePerKm { get; private set; }

    /// <summary>Gets the owner-configured shipping rate per estimated delivery minute.</summary>
    [JsonInclude]
    [JsonPropertyName("TarifaPorMinuto")]
    public decimal ShippingRatePerMinute { get; private set; }

    /// <summary>
    /// Gets the currency symbol corresponding to <see cref="CurrencyCode"/>.
    /// </summary>
    [JsonIgnore]
    public string CurrencySymbol => string.Equals(CurrencyCode, "EUR", StringComparison.OrdinalIgnoreCase) ? "€" : "$";

    /// <summary>
    /// Parameterless constructor required for JSON deserialization.
    /// </summary>
    public AppSettings() { }

    /// <summary>
    /// Initializes a new <see cref="AppSettings"/> instance with explicit configuration values.
    /// </summary>
    public AppSettings(
        string businessName,
        string currencyCode,
        int defaultLowStockThreshold,
        string? themeMode = null,
        decimal shippingBaseFee = 0m,
        decimal shippingRatePerKm = 0m,
        decimal shippingRatePerMinute = 0m)
    {
        Update(businessName, currencyCode, defaultLowStockThreshold, themeMode, shippingBaseFee, shippingRatePerKm, shippingRatePerMinute);
    }

    /// <summary>
    /// Updates the editable preference fields while normalizing whitespace and currency casing.
    /// </summary>
    public void Update(
        string businessName,
        string currencyCode,
        int defaultLowStockThreshold,
        string? themeMode = null,
        decimal? shippingBaseFee = null,
        decimal? shippingRatePerKm = null,
        decimal? shippingRatePerMinute = null)
    {
        if (themeMode != null)
            ThemeMode = ThemeModes.Normalize(themeMode);

        if (shippingBaseFee.HasValue)
            ShippingBaseFee = Math.Max(0m, shippingBaseFee.Value);
        if (shippingRatePerKm.HasValue)
            ShippingRatePerKm = Math.Max(0m, shippingRatePerKm.Value);
        if (shippingRatePerMinute.HasValue)
            ShippingRatePerMinute = Math.Max(0m, shippingRatePerMinute.Value);

        BusinessName = businessName.Trim();
        CurrencyCode = currencyCode.Trim().ToUpperInvariant();
        DefaultLowStockThreshold = defaultLowStockThreshold;
    }
}

/// <summary>
/// Supported visual theme identifiers persisted in settings.
/// </summary>
public static class ThemeModes
{
    /// <summary>Light pearl theme.</summary>
    public const string Light = "Light";

    /// <summary>Dark theme.</summary>
    public const string Dark = "Dark";

    /// <summary>Follows the Windows app-mode preference.</summary>
    public const string System = "System";

    /// <summary>Returns whether <paramref name="value"/> is a supported theme identifier.</summary>
    public static bool IsValid(string? value) =>
        string.Equals(value, Light, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, Dark, StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, System, StringComparison.OrdinalIgnoreCase);

    /// <summary>Normalizes casing, falling back to <see cref="Light"/> for unknown values.</summary>
    public static string Normalize(string? value) =>
        string.Equals(value?.Trim(), Dark, StringComparison.OrdinalIgnoreCase) ? Dark
        : string.Equals(value?.Trim(), System, StringComparison.OrdinalIgnoreCase) ? System
        : Light;
}

