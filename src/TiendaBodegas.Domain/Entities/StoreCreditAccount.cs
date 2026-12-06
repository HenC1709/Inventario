using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents an internal store credit receivable account opened for a customer on a sale, dispatch, or manual balance.
/// </summary>
public class StoreCreditAccount
{
    /// <summary>Minimum allowed credit principal when operating in Colombian Pesos (COP).</summary>
    public const decimal MinimumCopAmount = 300_000m;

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
    public string Notes { get; private set; } = string.Empty;
    public Guid? CreatedByGuid { get; private set; }
    public string CreatedByName { get; private set; } = "Sistema";
    public string CurrencyCode { get; private set; } = string.Empty;
    public int InstallmentCount { get; private set; } = 1;
    public InstallmentFrequency InstallmentFrequency { get; private set; } = InstallmentFrequency.Monthly;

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
        InstallmentFrequency installmentFrequency = InstallmentFrequency.Monthly)
    {
        if (string.IsNullOrWhiteSpace(customerName))
            throw new ArgumentException("El nombre del cliente es obligatorio para crédito propio.", nameof(customerName));

        var parsedDocument = CustomerDocumentId.Parse(customerDocument, nameof(customerDocument));

        if (originalAmount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(originalAmount), "El monto del crédito debe ser mayor a cero.");

        var normalizedCurrency = string.IsNullOrWhiteSpace(currencyCode)
            ? string.Empty
            : currencyCode.Trim().ToUpperInvariant();

        if (string.Equals(normalizedCurrency, "COP", StringComparison.OrdinalIgnoreCase)
            && originalAmount < MinimumCopAmount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(originalAmount),
                "El monto mínimo para crédito propio es de $300.000 COP.");
        }

        InstallmentScheduleCatalog.Validate(installmentCount, installmentFrequency);

        var now = createdAt ?? DateTime.Now;
        CustomerName = customerName.Trim();
        CustomerDocument = parsedDocument.CanonicalValue;
        CustomerPhone = (customerPhone ?? string.Empty).Trim();
        MovementId = movementId.HasValue && movementId.Value > 0 ? movementId : null;
        DispatchId = dispatchId.HasValue && dispatchId.Value > 0 ? dispatchId : null;
        ProductSummary = (productSummary ?? string.Empty).Trim();
        OriginalAmount = originalAmount;
        PaidAmount = 0m;
        Status = StoreCreditStatus.Open;
        CreatedAt = now;
        InstallmentCount = installmentCount;
        InstallmentFrequency = installmentFrequency;
        DueDate = InstallmentScheduleCatalog.CalculateDueDate(now, installmentCount, installmentFrequency);
        UpdatedAt = now;
        Notes = (notes ?? string.Empty).Trim();
        CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null;
        CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim();
        CurrencyCode = normalizedCurrency;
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
        InstallmentFrequency installmentFrequency = InstallmentFrequency.Monthly)
    {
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
            Notes = notes,
            CreatedByGuid = createdByGuid.HasValue && createdByGuid.Value != Guid.Empty ? createdByGuid : null,
            CreatedByName = string.IsNullOrWhiteSpace(createdByName) ? "Sistema" : createdByName.Trim(),
            CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant(),
            InstallmentCount = Math.Max(1, installmentCount),
            InstallmentFrequency = Enum.IsDefined(installmentFrequency) ? installmentFrequency : InstallmentFrequency.Monthly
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

        if (Status == StoreCreditStatus.Paid)
        {
            PaidAmount = OriginalAmount;
        }
        else if (PaidAmount > 0m)
        {
            var convertedPaid = Math.Round(PaidAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            PaidAmount = Math.Min(OriginalAmount, convertedPaid == 0m ? minPositive : convertedPaid);
        }

        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
    }

    /// <summary>Assigns the persisted identifier after insertion.</summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }

    /// <summary>Applies a customer installment to this account and settles it when the balance reaches zero.</summary>
    public void ApplyPayment(decimal amount, DateTime? timestamp = null)
    {
        if (Status != StoreCreditStatus.Open)
            throw new InvalidOperationException("Solo se pueden registrar abonos en créditos en estado Pendiente.");

        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount), "El monto del abono debe ser mayor a cero.");

        if (amount > RemainingBalance)
            throw new InvalidOperationException("El monto del abono no puede superar el saldo pendiente del crédito.");

        PaidAmount += amount;
        UpdatedAt = timestamp ?? DateTime.Now;
        if (OriginalAmount - PaidAmount <= 0m)
        {
            PaidAmount = OriginalAmount;
            Status = StoreCreditStatus.Paid;
        }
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
        var noteSuffix = $"Anulado: {reason.Trim()}";
        Notes = string.IsNullOrWhiteSpace(Notes) ? noteSuffix : $"{Notes} · {noteSuffix}";
        UpdatedAt = timestamp ?? DateTime.Now;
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
        Status = StoreCreditStatus.Cancelled;
        var noteSuffix = refundedAmount > 0m
            ? $"Anulado con reembolso/nota crédito ({refundedAmount:0.##}): {reason.Trim()}"
            : $"Anulado: {reason.Trim()}";
        Notes = string.IsNullOrWhiteSpace(Notes) ? noteSuffix : $"{Notes} · {noteSuffix}";
        UpdatedAt = timestamp ?? DateTime.Now;
        return refundedAmount;
    }
}
