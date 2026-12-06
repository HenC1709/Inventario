using System.Globalization;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Read projection of a store credit receivable account displayed in the Cartera view.
/// </summary>
public sealed record StoreCreditAccountDto(
    int Id,
    string CustomerName,
    string CustomerDocument,
    string CustomerPhone,
    int? MovementId,
    int? DispatchId,
    string ProductSummary,
    decimal OriginalAmount,
    decimal PaidAmount,
    decimal RemainingBalance,
    StoreCreditStatus Status,
    DateTime CreatedAt,
    DateTime? DueDate,
    DateTime UpdatedAt,
    string Notes,
    Guid? CreatedByGuid,
    string CreatedByName,
    int InstallmentCount = 1,
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly)
{
    /// <summary>Gets the formatted account folio (for example, <c>#CR-0001</c>).</summary>
    public string FolioCode => $"#CR-{Id:0000}";

    /// <summary>Gets the formatted installment plan label (for example, <c>6 cuotas mensuales</c>).</summary>
    public string InstallmentPlanLabel => InstallmentScheduleCatalog.FormatPlan(InstallmentCount, InstallmentFrequency);

    /// <summary>Gets the estimated amount per installment.</summary>
    public decimal EstimatedInstallmentAmount => InstallmentCount > 0
        ? Math.Round(OriginalAmount / InstallmentCount, 2, MidpointRounding.AwayFromZero)
        : OriginalAmount;

    /// <summary>Gets the origin tag linking the credit to a sale, dispatch, or manual balance.</summary>
    public string OriginLabel => DispatchId.HasValue
        ? $"Envío #ENV-{DispatchId.Value:0000}"
        : (MovementId.HasValue ? $"Venta #V-{MovementId.Value:0000}" : "Saldo manual");

    /// <summary>Gets whether the account is still open and past its due date.</summary>
    public bool IsOverdue => Status == StoreCreditStatus.Open
        && DueDate.HasValue
        && DueDate.Value.Date < DateTime.Today;

    /// <summary>Gets whether the account is currently open with remaining balance.</summary>
    public bool IsOpen => Status == StoreCreditStatus.Open;

    /// <summary>Gets whether the account has been paid in full.</summary>
    public bool IsPaid => Status == StoreCreditStatus.Paid;

    /// <summary>Gets whether the account was voided.</summary>
    public bool IsCancelled => Status == StoreCreditStatus.Cancelled;

    /// <summary>Gets the Spanish status badge text.</summary>
    public string StatusLabel => Status switch
    {
        StoreCreditStatus.Open when IsOverdue => "Vencido",
        StoreCreditStatus.Open => "Pendiente",
        StoreCreditStatus.Paid => "Pagado",
        StoreCreditStatus.Cancelled => "Anulado",
        _ => Status.ToString()
    };

    /// <summary>Gets a compact creation timestamp label.</summary>
    public string CreatedAtShort => CreatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Gets the formatted due date label or a fallback when none was set.</summary>
    public string DueDateLabel => DueDate.HasValue
        ? DueDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        : "Sin fecha límite";

    /// <summary>Gets whether a customer document number was recorded.</summary>
    public bool HasCustomerDocument => !string.IsNullOrWhiteSpace(CustomerDocument);

    /// <summary>Gets whether a customer phone number was recorded.</summary>
    public bool HasCustomerPhone => !string.IsNullOrWhiteSpace(CustomerPhone);

    /// <summary>Gets whether notes were attached to this credit account.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>Gets the compact 8-character GUID code of the employee who created this account.</summary>
    public string CreatedByShortGuid => CreatedByGuid.HasValue && CreatedByGuid.Value != Guid.Empty
        ? CreatedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets the creator display label with compact GUID when available.</summary>
    public string CreatedByDisplay => string.IsNullOrEmpty(CreatedByShortGuid)
        ? CreatedByName
        : $"{CreatedByName} ({CreatedByShortGuid})";
}

/// <summary>
/// Read projection of a customer installment collected toward a store credit account.
/// </summary>
public sealed record StoreCreditPaymentDto(
    int Id,
    int StoreCreditAccountId,
    DateTime Date,
    decimal Amount,
    PaymentMethodType PaymentMethod,
    string ReferenceCode,
    string Notes,
    Guid? ReceivedByGuid,
    string ReceivedByName)
{
    /// <summary>Gets whether this ledger entry represents a refund/credit note reversing collected installments.</summary>
    public bool IsRefund => Amount < 0m;

    /// <summary>Gets the Spanish label for the payment method used for this installment or refund.</summary>
    public string PaymentMethodLabel => IsRefund
        ? $"Reembolso ({PaymentMethodCatalog.GetLabel(PaymentMethod)})"
        : PaymentMethodCatalog.GetLabel(PaymentMethod);

    /// <summary>Gets a compact timestamp label.</summary>
    public string DateShort => Date.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Gets whether a payment reference was recorded.</summary>
    public bool HasReferenceCode => !string.IsNullOrWhiteSpace(ReferenceCode);

    /// <summary>Gets whether notes were recorded.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>Gets the compact 8-character GUID code of the employee who collected this installment.</summary>
    public string ReceivedByShortGuid => ReceivedByGuid.HasValue && ReceivedByGuid.Value != Guid.Empty
        ? ReceivedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets the receiver display name paired with compact GUID when available.</summary>
    public string ReceivedByDisplay => string.IsNullOrEmpty(ReceivedByShortGuid)
        ? ReceivedByName
        : $"{ReceivedByName} ({ReceivedByShortGuid})";
}

/// <summary>
/// Request payload for opening a manual store credit account (for example, migrating an existing customer balance).
/// </summary>
public sealed record CreateStoreCreditRequest(
    string CustomerName,
    decimal OriginalAmount,
    string ProductSummary = "",
    string CustomerDocument = "",
    string CustomerPhone = "",
    DateTime? DueDate = null,
    string Notes = "",
    int InstallmentCount = 1,
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly);

/// <summary>
/// Request payload for recording an installment against an open store credit account.
/// </summary>
public sealed record RegisterStoreCreditPaymentRequest(
    int StoreCreditAccountId,
    decimal Amount,
    PaymentMethodType PaymentMethod,
    string ReferenceCode = "",
    string Notes = "");

/// <summary>
/// Optional filter criteria for querying store credit accounts.
/// </summary>
public sealed record StoreCreditFilter(
    StoreCreditStatus? Status = null,
    bool OverdueOnly = false,
    string? SearchTerm = null);

/// <summary>
/// Aggregated portfolio KPI summary for the internal store credit ledger.
/// </summary>
public sealed record StoreCreditSummaryDto(
    int OpenAccountsCount,
    int OverdueAccountsCount,
    int PaidAccountsCount,
    decimal TotalReceivableBalance,
    decimal TotalCollectedAmount);
