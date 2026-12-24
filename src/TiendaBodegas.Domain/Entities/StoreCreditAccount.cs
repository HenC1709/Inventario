using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Result of applying a customer payment to a <see cref="StoreCreditAccount"/>.
/// </summary>
public readonly record struct StoreCreditPaymentApplicationResult(
    decimal AppliedAmount,
    decimal ExcessAmount,
    decimal ChangeReturned,
    decimal AddedCreditBalance,
    bool SettledNow);

/// <summary>
/// Represents an internal store credit receivable account opened for a customer on a sale, dispatch, or manual balance.
/// </summary>
public class StoreCreditAccount
{
    /// <summary>Minimum allowed credit principal in COP (0 = no fixed floor; governed by each customer's authorized credit limit).</summary>
    public const decimal MinimumCopAmount = 0m;

    public int Id { get; private set; }
    public string CustomerName { get; private set; } = string.Empty;
    public string CustomerDocument { get; private set; } = string.Empty;
    public string CustomerPhone { get; private set; } = string.Empty;
    public int? MovementId { get; private set; }
    public int? DispatchId { get; private set; }
    public string ProductSummary { get; private set; } = string.Empty;
    public decimal OriginalAmount { get; private set; }
    public decimal PaidAmount { get; private set; }
    public decimal RemainingBalance => Status == StoreCreditStatus.Cancelled
        ? 0m
        : Math.Max(0m, OriginalAmount - PaidAmount);
    public StoreCreditStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }
    public DateTime? DueDate { get; private set; }
    public DateTime UpdatedAt { get; private set; }
    public DateTime? SettledAt { get; private set; }
    public decimal CustomerCreditBalance { get; private set; }
    public int Version { get; private set; } = 1;
    public int ExpectedVersion { get; private set; } = 1;
    public string Notes { get; private set; } = string.Empty;
    public Guid? CreatedByGuid { get; private set; }
    public string CreatedByName { get; private set; } = "Sistema";
    public string CurrencyCode { get; private set; } = string.Empty;
    public int InstallmentCount { get; private set; } = 1;
    public InstallmentFrequency InstallmentFrequency { get; private set; } = InstallmentFrequency.Monthly;
    public int? CustomerId { get; private set; }
    public decimal? SubtotalAmount { get; private set; }
    public decimal FinancingPercent { get; private set; }
    public decimal FinancingAmount { get; private set; }
    public decimal? TotalFinancedAmount { get; private set; }
    public bool IsLegacyManual { get; private set; }
    public string OperationId { get; private set; } = string.Empty;

    /// <summary>Parameterless constructor for serialization and hydration.</summary>
    public StoreCreditAccount() { }

    /// <summary>Initializes a new open store credit account.</summary>
    public StoreCreditAccount(
        string customerName,
        decimal originalAmount,
        string productSummary = "",
        int? movementId = null,
        int? dispatchId = null,
        string customerDocument = "",
        string customerPhone = "",
        DateTime? dueDate = null,
        string notes = "",
        Guid? createdByGuid = null,
        string createdByName = "Sistema",
        DateTime? createdAt = null,
        string currencyCode = "",
        int installmentCount = 1,
        InstallmentFrequency installmentFrequency = InstallmentFrequency.Monthly,
        int? customerId = null,
        decimal? subtotalAmount = null,
        decimal financingPercent = 0m,
        decimal financingAmount = 0m,
        bool isLegacyManual = false,
        string operationId = "")
    {
        if (string.IsNullOrWhiteSpace(customerName))
            throw new ArgumentException("El nombre del cliente es obligatorio para crédito propio.", nameof(customerName));

        var parsedDocument = CustomerDocumentId.Parse(customerDocument, nameof(customerDocument));

        if (originalAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "El monto del crédito debe ser mayor a cero.");

        var normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode)
            ? string.Empty
            : currencyCode.Trim().ToUpperInvariant();

        var normalizedOriginalAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(originalAmount, normalizedCurrency);
        if (normalizedOriginalAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "El monto del crédito debe ser mayor a cero.");

        InstallmentScheduleCatalog.Validate(installmentCount, installmentFrequency);

        var now = createdAt ?? DateTime.Now;
        CustomerName = customerName.Trim();
        CustomerDocument = parsedDocument.CanonicalValue;
        CustomerPhone = (customerPhone ?? string.Empty).Trim();
        MovementId = movementId.HasValue && movementId.Value > 0 ? movementId : null;
        DispatchId = dispatchId.HasValue && dispatchId.Value > 0 ? dispatchId : null;
        ProductSummary = (productSummary ?? string.Empty).Trim();
        OriginalAmount = normalizedOriginalAmount;
        PaidAmount = 0m;
        Status = StoreCreditStatus.Open;
        CreatedAt = now;
        InstallmentCount = installmentCount;
        InstallmentFrequency = installmentFrequency;
        DueDate = dueDate.HasValue
            ? DateTime.SpecifyKind(dueDate.Value.Date, DateTimeKind.Unspecified)
            : InstallmentScheduleCatalog.CalculateDueDate(now, installmentCount, installmentFrequency);
        UpdatedAt = now;
        Notes = (notes ?? string.Empty).Trim();
        CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null;
        CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim();
        CurrencyCode = normalizedCurrency;
        CustomerId = customerId.HasValue && customerId.Value > 0 ? customerId : null;
        SubtotalAmount = subtotalAmount.HasValue ? PaymentMethodCatalog.NormalizeMonetaryAmount(Math.Max(0m, subtotalAmount.Value), normalizedCurrency) : null;
        FinancingPercent = Math.Max(0m, financingPercent);
        FinancingAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(Math.Max(0m, financingAmount), normalizedCurrency);
        TotalFinancedAmount = subtotalAmount.HasValue ? normalizedOriginalAmount : null;
        IsLegacyManual = isLegacyManual;
        OperationId = (operationId ?? string.Empty).Trim();
    }

    /// <summary>Hydrates a persisted store credit account record.</summary>
    public static StoreCreditAccount Hydrate(
        int id,
        string customerName,
        string customerDocument,
        string customerPhone,
        int? movementId,
        int? dispatchId,
        string productSummary,
        decimal originalAmount,
        decimal paidAmount,
        StoreCreditStatus status,
        DateTime createdAt,
        DateTime? dueDate,
        DateTime updatedAt,
        string notes,
        Guid? createdByGuid,
        string createdByName,
        string currencyCode = "",
        int installmentCount = 1,
        InstallmentFrequency installmentFrequency = InstallmentFrequency.Monthly,
        DateTime? settledAt = null,
        decimal customerCreditBalance = 0m,
        int version = 1,
        int? customerId = null,
        decimal? subtotalAmount = null,
        decimal financingPercent = 0m,
        decimal financingAmount = 0m,
        decimal? totalFinancedAmount = null,
        bool isLegacyManual = false,
        string operationId = "")
    {
        if (customerCreditBalance < 0m)
            throw new ArgumentOutOfRangeException(nameof(customerCreditBalance), "El saldo a favor persistido no puede ser negativo.");

        return new StoreCreditAccount
        {
            Id = id,
            CustomerName = customerName,
            CustomerDocument = customerDocument,
            CustomerPhone = customerPhone,
            MovementId = movementId,
            DispatchId = dispatchId,
            ProductSummary = productSummary,
            OriginalAmount = originalAmount,
            PaidAmount = paidAmount,
            Status = status,
            CreatedAt = createdAt,
            DueDate = dueDate,
            UpdatedAt = updatedAt,
            SettledAt = settledAt,
            CustomerCreditBalance = customerCreditBalance,
            Version = Math.Max(1, version),
            ExpectedVersion = Math.Max(1, version),
            Notes = notes,
            CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null,
            CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim(),
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant(),
            InstallmentCount = Math.Max(1, installmentCount),
            InstallmentFrequency = Enum.IsDefined(installmentFrequency) ? installmentFrequency : InstallmentFrequency.Monthly,
            CustomerId = customerId.HasValue && customerId.Value > 0 ? customerId : null,
            SubtotalAmount = subtotalAmount,
            FinancingPercent = Math.Max(0m, financingPercent),
            FinancingAmount = Math.Max(0m, financingAmount),
            TotalFinancedAmount = totalFinancedAmount,
            IsLegacyManual = isLegacyManual,
            OperationId = operationId ?? string.Empty
        };
    }

    /// <summary>Re-denominates the receivable balances when the store changes its operating currency.</summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);
        var convertedOriginal = Math.Round(OriginalAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
        OriginalAmount = OriginalAmount > 0m && convertedOriginal == 0m ? minPositive : convertedOriginal;

        if (SubtotalAmount.HasValue)
        {
            if (FinancingAmount > 0m)
            {
                var convertedSubtotal = Math.Round(SubtotalAmount.Value * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
                var normalizedSubtotal = SubtotalAmount.Value > 0m && convertedSubtotal == 0m ? minPositive : convertedSubtotal;
                SubtotalAmount = Math.Min(OriginalAmount, normalizedSubtotal);
                FinancingAmount = Math.Max(0m, OriginalAmount - SubtotalAmount.Value);
            }
            else
            {
                SubtotalAmount = OriginalAmount;
                FinancingAmount = 0m;
            }

            TotalFinancedAmount = OriginalAmount;
        }
        else if (FinancingAmount > 0m)
        {
            var convertedFinancing = Math.Round(FinancingAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            FinancingAmount = Math.Min(OriginalAmount, convertedFinancing == 0m ? minPositive : convertedFinancing);
            if (TotalFinancedAmount.HasValue)
                TotalFinancedAmount = OriginalAmount;
        }
        else if (TotalFinancedAmount.HasValue)
        {
            TotalFinancedAmount = OriginalAmount;
        }

        if (Status == StoreCreditStatus.Paid)
        {
            PaidAmount = OriginalAmount;
        }
        else if (PaidAmount > 0m)
        {
            var convertedPaid = Math.Round(PaidAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            PaidAmount = Math.Min(OriginalAmount, convertedPaid == 0m ? minPositive : convertedPaid);
        }

        if (CustomerCreditBalance > 0m)
        {
            var convertedCreditBalance = Math.Round(CustomerCreditBalance * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            CustomerCreditBalance = convertedCreditBalance == 0m ? minPositive : convertedCreditBalance;
        }

        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>Aligns optimistic concurrency tracking after a successful persistence update.</summary>
    public void SyncPersistedVersion() => ExpectedVersion = Version;

    /// <summary>Assigns the persisted identifier after insertion.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }

    /// <summary>Applies a customer installment to this account and settles it when the balance reaches zero.</summary>
    public void ApplyPayment(decimal amount, DateTime? timestamp = null) =>
        ApplyPayment(amount, OverpaymentHandlingMode.Reject, timestamp);

    /// <summary>
    /// Applies a customer payment using an explicit overpayment policy, preventing negative balances
    /// and recording <see cref="SettledAt"/> when the credit reaches zero pending debt.
    /// </summary>
    public StoreCreditPaymentApplicationResult ApplyPayment(
        decimal tenderedAmount,
        OverpaymentHandlingMode overpaymentMode,
        DateTime? timestamp = null)
    {
        if (Status == StoreCreditStatus.Paid)
            throw new InvalidOperationException("No se pueden registrar nuevos abonos sobre un crédito ya liquidado.");

        if (Status != StoreCreditStatus.Open)
            throw new InvalidOperationException("Solo se pueden registrar abonos en créditos activos.");

        if (tenderedAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(tenderedAmount), "El monto del abono debe ser mayor a cero.");

        var normalizedTendered = PaymentMethodCatalog.NormalizeMonetaryAmount(tenderedAmount, CurrencyCode);
        if (normalizedTendered <= 0m)
            throw new ArgumentOutOfRangeException(nameof(tenderedAmount), "El monto del abono debe ser mayor a cero.");

        if (!Enum.IsDefined(overpaymentMode))
            throw new ArgumentOutOfRangeException(nameof(overpaymentMode), "La política de excedente no es válida.");

        var pendingBefore = RemainingBalance;
        var roundedPending = PaymentMethodCatalog.NormalizeMonetaryAmount(pendingBefore, CurrencyCode);
        decimal appliedAmount;
        decimal excessAmount = 0m;
        decimal changeReturned = 0m;
        decimal addedCreditBalance = 0m;

        // Legacy hydrated accounts may hold sub-currency dust; matching the currency-rounded balance settles them cleanly.
        if (pendingBefore != roundedPending && normalizedTendered == roundedPending)
        {
            appliedAmount = pendingBefore;
        }
        else if (normalizedTendered > pendingBefore)
        {
            switch (overpaymentMode)
            {
                case OverpaymentHandlingMode.Reject:
                    throw new InvalidOperationException("El monto del abono no puede superar el saldo pendiente del crédito.");
                case OverpaymentHandlingMode.ReturnChange:
                    appliedAmount = pendingBefore;
                    excessAmount = normalizedTendered - appliedAmount;
                    changeReturned = excessAmount;
                    break;
                case OverpaymentHandlingMode.CreditBalance:
                    appliedAmount = pendingBefore;
                    excessAmount = normalizedTendered - appliedAmount;
                    addedCreditBalance = excessAmount;
                    CustomerCreditBalance += addedCreditBalance;
                    break;
                default:
                    throw new InvalidOperationException("La política de excedente no es válida.");
            }
        }
        else
        {
            appliedAmount = normalizedTendered;
        }

        var now = timestamp ?? DateTime.Now;
        PaidAmount += appliedAmount;
        UpdatedAt = now;
        var settledNow = false;
        if (OriginalAmount - PaidAmount <= 0m)
        {
            PaidAmount = OriginalAmount;
            Status = StoreCreditStatus.Paid;
            SettledAt = now;
            settledNow = true;
        }

        Version++;
        return new StoreCreditPaymentApplicationResult(
            appliedAmount,
            excessAmount,
            changeReturned,
            addedCreditBalance,
            settledNow);
    }

    /// <summary>
    /// Recalculates account balances from the authoritative payment ledger after a compensating reversal,
    /// reactivating a settled account back to <see cref="StoreCreditStatus.Open"/> if pending debt reappears.
    /// </summary>
    public bool ApplyLedgerRecalculation(
        decimal netPaidAmount,
        decimal creditBalanceDelta = 0m,
        DateTime? timestamp = null)
    {
        if (Status == StoreCreditStatus.Cancelled)
            throw new InvalidOperationException("No se puede recalcular ni reactivar un crédito anulado.");

        if (netPaidAmount < 0m)
            throw new ArgumentOutOfRangeException(nameof(netPaidAmount), "El total abonado recalculado no puede ser negativo.");

        if (netPaidAmount > OriginalAmount)
            throw new ArgumentOutOfRangeException(nameof(netPaidAmount), "El total abonado recalculado no puede superar el monto original.");

        var now = timestamp ?? DateTime.Now;
        var wasPaid = Status == StoreCreditStatus.Paid;

        var nextCreditBalance = CustomerCreditBalance + creditBalanceDelta;
        if (nextCreditBalance < 0m)
        {
            throw new InvalidOperationException(
                "No se puede revertir este abono porque el saldo a favor generado por su excedente ya fue utilizado o devuelto.");
        }

        PaidAmount = netPaidAmount;
        CustomerCreditBalance = nextCreditBalance;
        UpdatedAt = now;

        var reactivated = false;
        if (OriginalAmount - PaidAmount <= 0m)
        {
            PaidAmount = OriginalAmount;
            Status = StoreCreditStatus.Paid;
            SettledAt ??= now;
        }
        else
        {
            Status = StoreCreditStatus.Open;
            SettledAt = null;
            reactivated = wasPaid;
        }

        Version++;
        return reactivated;
    }

    /// <summary>
    /// Deducts an authorized customer credit balance (saldo a favor) when refunded or applied to another credit.
    /// </summary>
    public void ConsumeCustomerCreditBalance(decimal amount, DateTime? timestamp = null)
    {
        if (Status == StoreCreditStatus.Cancelled)
            throw new InvalidOperationException("No se puede utilizar saldo a favor de un crédito anulado.");

        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto de saldo a favor debe ser mayor a cero.");

        var normalizedAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(amount, CurrencyCode);
        if (normalizedAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto de saldo a favor debe ser mayor a cero.");

        if (normalizedAmount > CustomerCreditBalance)
            throw new InvalidOperationException("El monto solicitado supera el saldo a favor disponible del cliente.");

        CustomerCreditBalance -= normalizedAmount;
        UpdatedAt = timestamp ?? DateTime.Now;
        Version++;
    }

    /// <summary>
    /// Restores a previously applied customer credit balance when the destination payment is reversed.
    /// </summary>
    public void RestoreCustomerCreditBalance(decimal amount, DateTime? timestamp = null)
    {
        if (Status == StoreCreditStatus.Cancelled)
            throw new InvalidOperationException("No se puede restaurar saldo a favor en un crédito anulado.");

        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto de saldo a favor a restaurar debe ser mayor a cero.");

        var normalizedAmount = PaymentMethodCatalog.NormalizeMonetaryAmount(amount, CurrencyCode);
        if (normalizedAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto de saldo a favor a restaurar debe ser mayor a cero.");

        CustomerCreditBalance += normalizedAmount;
        UpdatedAt = timestamp ?? DateTime.Now;
        Version++;
    }

    /// <summary>Voids an open credit account that has no payments recorded yet.</summary>
    public void Cancel(string reason, DateTime? timestamp = null)
    {
        if (Status != StoreCreditStatus.Open)
            throw new InvalidOperationException("Solo se pueden anular créditos en estado Pendiente.");

        if (PaidAmount > 0m)
            throw new InvalidOperationException("No se puede anular directamente un crédito que ya tiene abonos registrados sin reembolsar el monto cobrado.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo para anular el crédito.", nameof(reason));

        Status = StoreCreditStatus.Cancelled;
        SettledAt = null;
        var noteSuffix = $"Anulado: {reason.Trim()}";
        Notes = string.IsNullOrWhiteSpace(Notes) ? noteSuffix : $"{Notes} · {noteSuffix}";
        UpdatedAt = timestamp ?? DateTime.Now;
        Version++;
    }

    /// <summary>
    /// Voids an open or fully paid credit account (for example, when a linked dispatch is stopped or returned),
    /// returning the previously collected amount to be recorded as an explicit refund/credit note.
    /// </summary>
    public decimal RefundAndCancel(string reason, DateTime? timestamp = null)
    {
        if (Status == StoreCreditStatus.Cancelled)
            throw new InvalidOperationException("El crédito ya se encuentra anulado.");

        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("Indique el motivo para anular o reembolsar el crédito.", nameof(reason));

        var refundedAmount = PaidAmount;
        PaidAmount = 0m;
        CustomerCreditBalance = 0m;
        Status = StoreCreditStatus.Cancelled;
        SettledAt = null;
        var noteSuffix = refundedAmount > 0m
            ? $"Anulado con reembolso/nota crédito ({refundedAmount:0.##}): {reason.Trim()}"
            : $"Anulado: {reason.Trim()}";
        Notes = string.IsNullOrWhiteSpace(Notes) ? noteSuffix : $"{Notes} · {noteSuffix}";
        UpdatedAt = timestamp ?? DateTime.Now;
        Version++;
        return refundedAmount;
    }
}
