namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Supported point-of-sale payment methods including external BNPL credit providers (Addi, Sistecrédito)
/// and internal store credit accounts.
/// </summary>
public enum PaymentMethodType
{
    /// <summary>Cash paid directly at the counter or on delivery.</summary>
    Cash = 0,

    /// <summary>Bank transfer or digital wallet (Nequi, Daviplata, Bancolombia, etc.).</summary>
    Transfer = 1,

    /// <summary>Debit or credit card terminal payment.</summary>
    Card = 2,

    /// <summary>External consumer credit originated through Addi.</summary>
    Addi = 3,

    /// <summary>External consumer credit originated through Sistecrédito.</summary>
    Sistecredito = 4,

    /// <summary>Internal store credit receivable tracked in the local ledger.</summary>
    StoreCredit = 5
}

/// <summary>
/// Controls how the configured Addi/Sistecrédito percentage affects the transaction total.
/// </summary>
public enum CreditFeeMode
{
    /// <summary>Adds the percentage as a visible surcharge to the customer's total (store preserves base price).</summary>
    AddToCustomer = 0,

    /// <summary>Keeps the shelf price for the customer and deducts the merchant commission from the store's net payout.</summary>
    DeductFromStore = 1
}

/// <summary>
/// Computed monetary breakdown for a payment method percentage under a <see cref="CreditFeeMode"/>.
/// </summary>
public readonly record struct PaymentFeeBreakdown(
    decimal BaseAmount,
    decimal FeeAmount,
    decimal CustomerTotal,
    decimal StoreNetAmount,
    bool AddedToCustomer);

/// <summary>
/// Canonical metadata and serialization helpers for <see cref="PaymentMethodType"/> values.
/// </summary>
public static class PaymentMethodCatalog
{
    /// <summary>Default comma-separated list enabling every supported payment method.</summary>
    public const string DefaultEnabledCsv = "Cash,Transfer,Card,Addi,Sistecredito,StoreCredit";

    /// <summary>
    /// Reference Addi Colombia ally percentage (market average ~5% to 8%; actual tariff depends on each store's contract).
    /// </summary>
    public const decimal DefaultAddiCommissionPercent = 6.0m;

    /// <summary>
    /// Reference Sistecrédito Colombia ally percentage (market average ~4% to 6%; actual tariff depends on each store's contract).
    /// </summary>
    public const decimal DefaultSistecreditoCommissionPercent = 5.0m;

    /// <summary>All supported payment methods in standard POS display order.</summary>
    public static IReadOnlyList<PaymentMethodType> All { get; } =
    [
        PaymentMethodType.Cash,
        PaymentMethodType.Transfer,
        PaymentMethodType.Card,
        PaymentMethodType.Addi,
        PaymentMethodType.Sistecredito,
        PaymentMethodType.StoreCredit
    ];

    /// <summary>Payment methods valid when collecting an installment toward a store credit account.</summary>
    public static IReadOnlyList<PaymentMethodType> InstallmentMethods { get; } =
    [
        PaymentMethodType.Cash,
        PaymentMethodType.Transfer,
        PaymentMethodType.Card
    ];

    /// <summary>Returns whether the payment method is defined and allowed for store credit installments.</summary>
    public static bool IsInstallmentMethod(PaymentMethodType method) =>
        Enum.IsDefined(method) && InstallmentMethods.Contains(method);

    /// <summary>Returns the number of decimal places used by the given currency code.</summary>
    public static int GetCurrencyDecimalPlaces(string? currencyCode) =>
        string.Equals(currencyCode?.Trim(), "COP", StringComparison.OrdinalIgnoreCase) ? 0 : 2;

    /// <summary>Rounds a monetary amount to the decimal precision of the given currency.</summary>
    public static decimal NormalizeMonetaryAmount(decimal amount, string? currencyCode) =>
        Math.Round(amount, GetCurrencyDecimalPlaces(currencyCode), MidpointRounding.AwayFromZero);

    /// <summary>Returns the localized Spanish display name for a payment method.</summary>
    public static string GetLabel(PaymentMethodType method) => method switch
    {
        PaymentMethodType.Cash => "Efectivo",
        PaymentMethodType.Transfer => "Transferencia",
        PaymentMethodType.Card => "Tarjeta",
        PaymentMethodType.Addi => "Addi",
        PaymentMethodType.Sistecredito => "Sistecrédito",
        PaymentMethodType.StoreCredit => "Crédito propio",
        _ => method.ToString()
    };

    /// <summary>Returns whether the payment method requires an external approval or disbursement code.</summary>
    public static bool RequiresApprovalReference(PaymentMethodType method) =>
        method is PaymentMethodType.Addi or PaymentMethodType.Sistecredito;

    /// <summary>Returns whether the payment method supports a configurable provider commission rate.</summary>
    public static bool SupportsCommission(PaymentMethodType method) =>
        method is PaymentMethodType.Addi or PaymentMethodType.Sistecredito;

    /// <summary>Returns whether the payment method creates an internal receivable account requiring a customer name.</summary>
    public static bool RequiresCustomerName(PaymentMethodType method) =>
        method == PaymentMethodType.StoreCredit;

    /// <summary>Parses a persisted comma-separated enabled-method list, falling back to Cash when empty.</summary>
    public static IReadOnlyList<PaymentMethodType> ParseEnabledMethods(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return All;

        var parsed = new List<PaymentMethodType>();
        foreach (var token in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<PaymentMethodType>(token, ignoreCase: true, out var method) && !parsed.Contains(method))
                parsed.Add(method);
        }

        if (parsed.Count == 0)
            return [PaymentMethodType.Cash];

        return All.Where(parsed.Contains).ToList();
    }

    /// <summary>Serializes a set of enabled payment methods into a canonical comma-separated string.</summary>
    public static string SerializeEnabledMethods(IEnumerable<PaymentMethodType> methods)
    {
        ArgumentNullException.ThrowIfNull(methods);

        var selected = methods.Distinct().ToHashSet();
        var ordered = All.Where(selected.Contains).Select(m => m.ToString()).ToList();
        return ordered.Count == 0 ? string.Empty : string.Join(',', ordered);
    }

    /// <summary>Computes provider commission and net store payout rounded for the active currency.</summary>
    public static (decimal CommissionAmount, decimal NetAmount) CalculateCommission(
        decimal grossAmount,
        decimal commissionPercent,
        string? currencyCode)
    {
        var breakdown = CalculateFeeBreakdown(grossAmount, commissionPercent, CreditFeeMode.DeductFromStore, currencyCode);
        return (breakdown.FeeAmount, breakdown.StoreNetAmount);
    }

    /// <summary>
    /// Computes the exact fee, customer-facing total, and store net payout for a base amount
    /// under the selected <see cref="CreditFeeMode"/>.
    /// </summary>
    public static PaymentFeeBreakdown CalculateFeeBreakdown(
        decimal baseAmount,
        decimal percent,
        CreditFeeMode mode,
        string? currencyCode)
    {
        var safeBase = Math.Max(0m, baseAmount);
        var safePercent = Math.Clamp(percent, 0m, 100m);
        var decimals = GetCurrencyDecimalPlaces(currencyCode);
        var fee = safePercent == 0m
            ? 0m
            : Math.Round(safeBase * (safePercent / 100m), decimals, MidpointRounding.AwayFromZero);

        if (mode == CreditFeeMode.AddToCustomer)
        {
            return new PaymentFeeBreakdown(
                BaseAmount: safeBase,
                FeeAmount: fee,
                CustomerTotal: safeBase + fee,
                StoreNetAmount: safeBase,
                AddedToCustomer: fee > 0m);
        }

        return new PaymentFeeBreakdown(
            BaseAmount: safeBase,
            FeeAmount: fee,
            CustomerTotal: safeBase,
            StoreNetAmount: Math.Max(0m, safeBase - fee),
            AddedToCustomer: false);
    }
}
