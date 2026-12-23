using System.Text.Json.Serialization;
using TiendaBodegas.Domain.Enums;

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

    /// <summary>Gets the comma-separated list of enabled POS payment method names.</summary>
    [JsonInclude]
    [JsonPropertyName("MediosPagoActivos")]
    public string EnabledPaymentMethods { get; private set; } = PaymentMethodCatalog.DefaultEnabledCsv;

    /// <summary>Gets the store-configured Addi percentage (0 to 100). Defaults to market reference (6%).</summary>
    [JsonInclude]
    [JsonPropertyName("ComisionAddiPorcentaje")]
    public decimal AddiCommissionPercent { get; private set; } = PaymentMethodCatalog.DefaultAddiCommissionPercent;

    /// <summary>Gets the store-configured Sistecrédito percentage (0 to 100). Defaults to market reference (5%).</summary>
    [JsonInclude]
    [JsonPropertyName("ComisionSistecreditoPorcentaje")]
    public decimal SistecreditoCommissionPercent { get; private set; } = PaymentMethodCatalog.DefaultSistecreditoCommissionPercent;

    /// <summary>Gets whether Addi/Sistecrédito percentages are added to the customer price or deducted from the store payout.</summary>
    [JsonInclude]
    [JsonPropertyName("ModoComisionCredito")]
    public CreditFeeMode CreditFeeMode { get; private set; } = CreditFeeMode.AddToCustomer;

    /// <summary>Gets the owner-configured monthly financing rate percent applied automatically to store credit sales.</summary>
    [JsonInclude]
    [JsonPropertyName("TasaMensualCreditoPropio")]
    public decimal StoreCreditMonthlyFinancingRatePercent { get; private set; }

    /// <summary>Gets the owner-maintained legal maximum effective annual rate (E.A.) reference (Colombia SFC usury cap).</summary>
    [JsonInclude]
    [JsonPropertyName("TopeLegalAnualCreditoPropio")]
    public decimal StoreCreditMaxLegalAnnualRatePercent { get; private set; } = DefaultMaxLegalAnnualRatePercent;

    /// <summary>Gets the grace period in business calendar days after due date before delinquency blocks new credit sales.</summary>
    [JsonInclude]
    [JsonPropertyName("DiasGraciaMoraCreditoPropio")]
    public int StoreCreditDelinquencyGraceDays { get; private set; }

    /// <summary>Gets the business time zone identifier used for next-day scheduled credit increases and delinquency dates.</summary>
    [JsonInclude]
    [JsonPropertyName("ZonaHorariaNegocio")]
    public string BusinessTimeZoneId { get; private set; } = DefaultBusinessTimeZoneId;

    /// <summary>Default legal maximum effective annual rate reference (Colombian SFC ordinary consumer usury cap).</summary>
    public const decimal DefaultMaxLegalAnnualRatePercent = 29.27m;

    /// <summary>Default business time zone identifier (Colombia).</summary>
    public const string DefaultBusinessTimeZoneId = "America/Bogota";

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
        decimal shippingRatePerMinute = 0m,
        string? enabledPaymentMethods = null,
        decimal? addiCommissionPercent = null,
        decimal? sistecreditoCommissionPercent = null,
        CreditFeeMode creditFeeMode = CreditFeeMode.AddToCustomer,
        decimal? storeCreditMonthlyFinancingRatePercent = null,
        decimal? storeCreditMaxLegalAnnualRatePercent = null,
        int? storeCreditDelinquencyGraceDays = null,
        string? businessTimeZoneId = null)
    {
        Update(
            businessName,
            currencyCode,
            defaultLowStockThreshold,
            themeMode,
            shippingBaseFee,
            shippingRatePerKm,
            shippingRatePerMinute,
            enabledPaymentMethods ?? PaymentMethodCatalog.DefaultEnabledCsv,
            addiCommissionPercent ?? PaymentMethodCatalog.DefaultAddiCommissionPercent,
            sistecreditoCommissionPercent ?? PaymentMethodCatalog.DefaultSistecreditoCommissionPercent,
            creditFeeMode,
            storeCreditMonthlyFinancingRatePercent,
            storeCreditMaxLegalAnnualRatePercent,
            storeCreditDelinquencyGraceDays,
            businessTimeZoneId);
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
        decimal? shippingRatePerMinute = null,
        string? enabledPaymentMethods = null,
        decimal? addiCommissionPercent = null,
        decimal? sistecreditoCommissionPercent = null,
        CreditFeeMode? creditFeeMode = null,
        decimal? storeCreditMonthlyFinancingRatePercent = null,
        decimal? storeCreditMaxLegalAnnualRatePercent = null,
        int? storeCreditDelinquencyGraceDays = null,
        string? businessTimeZoneId = null)
    {
        if (themeMode != null)
            ThemeMode = ThemeModes.Normalize(themeMode);

        if (shippingBaseFee.HasValue)
            ShippingBaseFee = Math.Max(0m, shippingBaseFee.Value);
        if (shippingRatePerKm.HasValue)
            ShippingRatePerKm = Math.Max(0m, shippingRatePerKm.Value);
        if (shippingRatePerMinute.HasValue)
            ShippingRatePerMinute = Math.Max(0m, shippingRatePerMinute.Value);

        if (enabledPaymentMethods != null)
        {
            var normalized = PaymentMethodCatalog.ParseEnabledMethods(enabledPaymentMethods);
            EnabledPaymentMethods = PaymentMethodCatalog.SerializeEnabledMethods(normalized);
        }

        if (addiCommissionPercent.HasValue)
            AddiCommissionPercent = Math.Clamp(addiCommissionPercent.Value, 0m, 100m);

        if (sistecreditoCommissionPercent.HasValue)
            SistecreditoCommissionPercent = Math.Clamp(sistecreditoCommissionPercent.Value, 0m, 100m);

        if (creditFeeMode.HasValue)
            CreditFeeMode = creditFeeMode.Value;

        if (storeCreditMonthlyFinancingRatePercent.HasValue)
            StoreCreditMonthlyFinancingRatePercent = Math.Clamp(storeCreditMonthlyFinancingRatePercent.Value, 0m, 100m);

        if (storeCreditMaxLegalAnnualRatePercent.HasValue)
            StoreCreditMaxLegalAnnualRatePercent = Math.Clamp(storeCreditMaxLegalAnnualRatePercent.Value, 0m, 200m);

        if (storeCreditDelinquencyGraceDays.HasValue)
            StoreCreditDelinquencyGraceDays = Math.Max(0, storeCreditDelinquencyGraceDays.Value);

        if (!string.IsNullOrWhiteSpace(businessTimeZoneId))
            BusinessTimeZoneId = businessTimeZoneId.Trim();

        BusinessName = businessName.Trim();
        CurrencyCode = currencyCode.Trim().ToUpperInvariant();
        DefaultLowStockThreshold = defaultLowStockThreshold;
    }

    /// <summary>Returns the ordered list of payment methods currently enabled for this store.</summary>
    public IReadOnlyList<PaymentMethodType> GetEnabledPaymentMethods() =>
        PaymentMethodCatalog.ParseEnabledMethods(EnabledPaymentMethods);

    /// <summary>Returns whether a specific payment method is enabled in store settings.</summary>
    public bool IsPaymentMethodEnabled(PaymentMethodType method) =>
        GetEnabledPaymentMethods().Contains(method);

    /// <summary>Returns the configured provider commission percentage for the given payment method.</summary>
    public decimal GetCommissionPercent(PaymentMethodType method) => method switch
    {
        PaymentMethodType.Addi => AddiCommissionPercent,
        PaymentMethodType.Sistecredito => SistecreditoCommissionPercent,
        _ => 0m
    };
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

