using System.Globalization;
using TiendaBodegas.Application.Services;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>Request to register or update a customer's basic contact details keyed by CC/PPT.</summary>
public sealed record RegisterCustomerRequest(
    string FullName,
    CustomerDocumentType DocumentType,
    string DocumentNumber,
    string Phone = "",
    string Notes = "");

/// <summary>Request to submit an initial credit authorization or limit-increase request for owner review.</summary>
public sealed record SubmitCreditAuthorizationRequest(
    int CustomerId,
    decimal RequestedLimit,
    string Justification = "");

/// <summary>Owner command approving a pending authorization or limit-increase request.</summary>
public sealed record ApproveCreditRequestCommand(
    int RequestId,
    decimal ApprovedLimit,
    string ReviewNotes = "");

/// <summary>Owner command rejecting a pending authorization or limit-increase request.</summary>
public sealed record RejectCreditRequestCommand(
    int RequestId,
    string Reason);

/// <summary>Owner command directly authorizing a new line, scheduling a limit increase, or reducing an existing limit.</summary>
public sealed record OwnerSetCreditLimitCommand(
    int CustomerId,
    decimal NewLimit,
    string Notes = "");

/// <summary>Owner command suspending an active credit line immediately.</summary>
public sealed record SuspendCreditLineCommand(
    int CustomerId,
    string Reason);

/// <summary>Owner command reactivating a suspended credit line.</summary>
public sealed record ReactivateCreditLineCommand(
    int CustomerId,
    string Notes = "");

/// <summary>Owner command updating store credit financing rate, legal annual cap, delinquency grace days, and business timezone.</summary>
public sealed record UpdateCreditFinancingSettingsCommand(
    decimal MonthlyFinancingRatePercent,
    decimal MaxLegalAnnualRatePercent,
    int DelinquencyGraceDays,
    string BusinessTimeZoneId);

/// <summary>Catalog line item requested for an authorized credit sale (unit price is never accepted from UI).</summary>
public sealed record CreditSaleItemRequest(int ProductId, int Quantity);

/// <summary>Preview request for computing catalog totals, owner financing, and remaining credit availability.</summary>
public sealed record CreditSalePreviewRequest(
    int CustomerId,
    IReadOnlyList<CreditSaleItemRequest> Items,
    int InstallmentCount = 1,
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly);

/// <summary>Transactional command to confirm and persist an authorized credit sale.</summary>
public sealed record CreateAuthorizedCreditSaleRequest(
    int CustomerId,
    IReadOnlyList<CreditSaleItemRequest> Items,
    int InstallmentCount = 1,
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly,
    string Notes = "",
    string OperationId = "");

/// <summary>Internal authorization validation output used when external workflows (such as Dispatches) create credit obligations.</summary>
public sealed record AuthorizedCreditValidationResult(
    int CustomerId,
    string CanonicalDocument,
    string CustomerName,
    string CustomerPhone,
    decimal SubtotalAmount,
    decimal AppliedFinancingPercent,
    decimal FinancingAmount,
    decimal TotalFinancedAmount,
    decimal AvailableBeforeSale);

/// <summary>Complete credit profile for a customer including active line, real-time utilization, delinquency, and pending request.</summary>
public sealed record CustomerCreditProfileDto(
    int CustomerId,
    Guid CustomerGuid,
    CustomerDocumentType DocumentType,
    string DocumentNumber,
    string CanonicalDocument,
    string FullName,
    string Phone,
    string Notes,
    int? CreditLineId,
    CreditLineStatus LineStatus,
    decimal ApprovedLimit,
    decimal UsedCredit,
    decimal AvailableCredit,
    string CurrencyCode,
    DateTime? ApprovedAtUtc,
    Guid? OwnerGuid,
    string OwnerName,
    decimal? ScheduledLimit,
    DateTime? ScheduledEffectiveDate,
    DateTime? SuspendedAtUtc,
    string SuspensionReason,
    int OpenAccountsCount,
    int OverdueAccountsCount,
    bool IsDelinquent,
    CreditAuthorizationRequestDto? PendingRequest)
{
    public bool HasActiveLine => LineStatus == CreditLineStatus.Active;
    public bool HasPendingRequest => PendingRequest != null;
    public bool HasScheduledIncrease => ScheduledLimit.HasValue && ScheduledEffectiveDate.HasValue;
    public bool CanPurchaseOnCredit => HasActiveLine && !IsDelinquent && AvailableCredit > 0m;

    public string LineStatusLabel => LineStatus switch
    {
        CreditLineStatus.Active when IsDelinquent => "Bloqueado por mora",
        CreditLineStatus.Active => "Autorizado",
        CreditLineStatus.Suspended => "Suspendido",
        CreditLineStatus.Rejected => "Rechazado",
        _ when HasPendingRequest => "Solicitud pendiente",
        _ => "Sin autorización"
    };

    public string ApprovedLimitFormatted => CurrencyFormatter.Format(ApprovedLimit, CurrencyCode);
    public string UsedCreditFormatted => CurrencyFormatter.Format(UsedCredit, CurrencyCode);
    public string AvailableCreditFormatted => CurrencyFormatter.Format(AvailableCredit, CurrencyCode);

    public string ScheduledIncreaseSummary => HasScheduledIncrease
        ? $"Aumento programado a {CurrencyFormatter.Format(ScheduledLimit!.Value, CurrencyCode)} desde {ScheduledEffectiveDate!.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"
        : string.Empty;
}

/// <summary>Projection of a credit authorization or limit-increase request for owner review.</summary>
public sealed record CreditAuthorizationRequestDto(
    int Id,
    int CustomerId,
    string CustomerName,
    string CanonicalDocument,
    CreditRequestKind RequestKind,
    CreditRequestStatus Status,
    decimal RequestedLimit,
    decimal? ApprovedLimit,
    string CurrencyCode,
    string Justification,
    Guid RequestedByGuid,
    string RequestedByName,
    DateTime RequestedAtUtc,
    Guid? ReviewedByGuid,
    string ReviewedByName,
    DateTime? ReviewedAtUtc,
    string ReviewNotes)
{
    public string FolioCode => $"#SOL-{Id:0000}";
    public string RequestKindLabel => RequestKind == CreditRequestKind.LimitIncrease ? "Aumento de cupo" : "Autorización inicial";
    public string StatusLabel => Status switch
    {
        CreditRequestStatus.Pending => "Pendiente",
        CreditRequestStatus.Approved => "Aprobada",
        CreditRequestStatus.Rejected => "Rechazada",
        CreditRequestStatus.Cancelled => "Cancelada",
        _ => Status.ToString()
    };

    public string RequestedLimitFormatted => CurrencyFormatter.Format(RequestedLimit, CurrencyCode);
    public string RequestedAtLocalLabel => RequestedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>Resolved line item in a credit sale preview sourced directly from the real catalog.</summary>
public sealed record CreditSalePreviewLineDto(
    int ProductId,
    string ProductSku,
    string ProductName,
    bool IsCombo,
    int Quantity,
    int AvailableStock,
    decimal UnitSalePrice,
    decimal LineSubtotal,
    string CurrencyCode)
{
    public string UnitPriceFormatted => CurrencyFormatter.Format(UnitSalePrice, CurrencyCode);
    public string LineSubtotalFormatted => CurrencyFormatter.Format(LineSubtotal, CurrencyCode);
}

/// <summary>Live read-only financial breakdown for an authorized credit sale before confirmation.</summary>
public sealed record CreditSalePreviewDto(
    CustomerCreditProfileDto Customer,
    IReadOnlyList<CreditSalePreviewLineDto> Items,
    string CurrencyCode,
    decimal Subtotal,
    decimal MonthlyRatePercent,
    decimal AppliedFinancingPercent,
    decimal FinancingAmount,
    decimal TotalFinanced,
    int InstallmentCount,
    InstallmentFrequency InstallmentFrequency,
    decimal EstimatedInstallmentAmount,
    decimal EquivalentAnnualRatePercent,
    decimal RemainingCreditAfterSale,
    bool CanConfirm,
    string BlockReason)
{
    public string SubtotalFormatted => CurrencyFormatter.Format(Subtotal, CurrencyCode);
    public string FinancingAmountFormatted => CurrencyFormatter.Format(FinancingAmount, CurrencyCode);
    public string TotalFinancedFormatted => CurrencyFormatter.Format(TotalFinanced, CurrencyCode);
    public string EstimatedInstallmentFormatted => CurrencyFormatter.Format(EstimatedInstallmentAmount, CurrencyCode);
    public string RemainingCreditAfterSaleFormatted => CurrencyFormatter.Format(Math.Max(0m, RemainingCreditAfterSale), CurrencyCode);
    public string FinancingLabel => AppliedFinancingPercent > 0m
        ? $"Financiación ({AppliedFinancingPercent.ToString("0.##", CultureInfo.InvariantCulture)}%)"
        : "Financiación (0%)";
}

/// <summary>Governance audit log entry projection for display in Cartera and Audit views.</summary>
public sealed record CreditGovernanceAuditLogDto(
    int Id,
    Guid EventGuid,
    DateTime OccurredAtUtc,
    string EventType,
    int? CustomerId,
    int? CreditLineId,
    int? RequestId,
    int? StoreCreditAccountId,
    Guid? ActorGuid,
    string ActorName,
    string ActorRole,
    string PreviousValueJson,
    string NewValueJson,
    string CurrencyCode,
    string Notes);
