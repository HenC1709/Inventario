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
    public bool HasPhone => !string.IsNullOrWhiteSpace(Phone);
    public bool HasSuspensionReason => LineStatus == CreditLineStatus.Suspended && !string.IsNullOrWhiteSpace(SuspensionReason);
    public bool HasPositiveApprovedLimit => ApprovedLimit > 0m;
    public bool HasPositiveUsedCredit => UsedCredit > 0m;
    public bool HasPositiveAvailableCredit => HasActiveLine && !IsDelinquent && AvailableCredit > 0m;

    public string LineStatusLabel => LineStatus switch
    {
        CreditLineStatus.Active when IsDelinquent => "Bloqueado por mora",
        CreditLineStatus.Active => "Autorizado",
        CreditLineStatus.Suspended => "Suspendido",
        CreditLineStatus.Rejected => "Rechazado",
        _ when HasPendingRequest => "Solicitud pendiente",
        _ => "Sin autorización"
    };

    public string LineStatusTone => LineStatus switch
    {
        CreditLineStatus.Active when IsDelinquent => "Danger",
        CreditLineStatus.Active => "Success",
        CreditLineStatus.Suspended => "Danger",
        CreditLineStatus.Rejected => "Danger",
        _ when HasPendingRequest => "Warning",
        _ => "Neutral"
    };

    public string ApprovedLimitFormatted => CurrencyFormatter.Format(ApprovedLimit, CurrencyCode);
    public string UsedCreditFormatted => CurrencyFormatter.Format(UsedCredit, CurrencyCode);
    public string AvailableCreditFormatted => CurrencyFormatter.Format(AvailableCredit, CurrencyCode);
    public string ScheduledLimitFormatted => ScheduledLimit.HasValue
        ? CurrencyFormatter.Format(ScheduledLimit.Value, CurrencyCode)
        : string.Empty;
    public string ScheduledEffectiveDateLabel => ScheduledEffectiveDate.HasValue
        ? ScheduledEffectiveDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        : string.Empty;
    public string DelinquencySummary => IsDelinquent
        ? (OverdueAccountsCount == 1
            ? "Tiene 1 crédito vencido. Regularice el saldo para habilitar nuevas ventas a crédito."
            : $"Tiene {OverdueAccountsCount} créditos vencidos. Regularice el saldo para habilitar nuevas ventas a crédito.")
        : string.Empty;

    public string ScheduledIncreaseSummary => HasScheduledIncrease
        ? $"Aumento programado a {ScheduledLimitFormatted} desde {ScheduledEffectiveDateLabel}"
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
    public bool IsLimitIncrease => RequestKind == CreditRequestKind.LimitIncrease;
    public bool IsPending => Status == CreditRequestStatus.Pending;
    public bool IsResolved => Status != CreditRequestStatus.Pending;
    public bool HasJustification => !string.IsNullOrWhiteSpace(Justification);
    public bool HasApprovedLimit => ApprovedLimit.HasValue;
    public bool HasReviewNotes => !string.IsNullOrWhiteSpace(ReviewNotes);
    public string RequestKindLabel => IsLimitIncrease ? "Aumento de cupo" : "Autorización inicial";
    public string StatusLabel => Status switch
    {
        CreditRequestStatus.Pending => "Pendiente",
        CreditRequestStatus.Approved => "Aprobada",
        CreditRequestStatus.Rejected => "Rechazada",
        CreditRequestStatus.Cancelled => "Cancelada",
        _ => Status.ToString()
    };

    public string StatusTone => Status switch
    {
        CreditRequestStatus.Pending => "Warning",
        CreditRequestStatus.Approved => "Success",
        CreditRequestStatus.Rejected => "Danger",
        _ => "Neutral"
    };

    public string RequestedLimitFormatted => CurrencyFormatter.Format(RequestedLimit, CurrencyCode);
    public string ApprovedLimitFormatted => ApprovedLimit.HasValue
        ? CurrencyFormatter.Format(ApprovedLimit.Value, CurrencyCode)
        : string.Empty;
    public string RequestedDateShortLabel => RequestedAtUtc.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    public string RequestedAtLocalLabel => RequestedAtUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
    public string ReviewedAtLocalLabel => ReviewedAtUtc.HasValue
        ? ReviewedAtUtc.Value.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
        : string.Empty;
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

/// <summary>Single scheduled installment entry produced by the credit pricing engine.</summary>
public sealed record CreditSaleInstallmentDto(
    int Number,
    DateTime DueDate,
    decimal Amount,
    string CurrencyCode)
{
    public string NumberLabel => $"Cuota {Number}";
    public string DueDateLabel => DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    public string AmountFormatted => CurrencyFormatter.Format(Amount, CurrencyCode);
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
    string BlockReason,
    DateTime? FirstDueDate = null,
    DateTime? FinalDueDate = null,
    decimal? MinimumSubtotalRequired = null,
    IReadOnlyList<CreditSaleInstallmentDto>? InstallmentSchedule = null)
{
    public string SubtotalFormatted => CurrencyFormatter.Format(Subtotal, CurrencyCode);
    public string FinancingAmountFormatted => CurrencyFormatter.Format(FinancingAmount, CurrencyCode);
    public string TotalFinancedFormatted => CurrencyFormatter.Format(TotalFinanced, CurrencyCode);
    public string EstimatedInstallmentFormatted => CurrencyFormatter.Format(EstimatedInstallmentAmount, CurrencyCode);
    public string RemainingCreditAfterSaleFormatted => CurrencyFormatter.Format(Math.Max(0m, RemainingCreditAfterSale), CurrencyCode);
    public string RemainingCreditSignedFormatted => CurrencyFormatter.Format(RemainingCreditAfterSale, CurrencyCode);
    public string FinancingLabel => AppliedFinancingPercent > 0m
        ? $"Financiación ({AppliedFinancingPercent.ToString("0.##", CultureInfo.InvariantCulture)}%)"
        : "Financiación (0%)";
    public string FirstDueDateLabel => FirstDueDate.HasValue
        ? FirstDueDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        : "-";
    public string FinalDueDateLabel => FinalDueDate.HasValue
        ? FinalDueDate.Value.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)
        : "-";
    public bool HasMinimumSubtotalRequired => MinimumSubtotalRequired.HasValue && MinimumSubtotalRequired.Value > 0m;
    public string MinimumSubtotalFormatted => MinimumSubtotalRequired.HasValue
        ? CurrencyFormatter.Format(MinimumSubtotalRequired.Value, CurrencyCode)
        : string.Empty;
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
