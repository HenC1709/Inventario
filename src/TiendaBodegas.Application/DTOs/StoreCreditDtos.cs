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
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly,
    DateTime? SettledAt = null,
    decimal CustomerCreditBalance = 0m,
    string CurrencyCode = "",
    int? CustomerId = null,
    decimal? SubtotalAmount = null,
    decimal FinancingPercent = 0m,
    decimal FinancingAmount = 0m,
    bool IsLegacyManual = false,
    DateTime? ReferenceBusinessDate = null,
    int DelinquencyGraceDays = 0)
{
    /// <summary>Gets the formatted account folio (for example, <c>#CR-0001</c>).</summary>
    public string FolioCode => $"#CR-{Id:0000}";

    /// <summary>Gets whether this credit has an explicit subtotal + financing snapshot.</summary>
    public bool HasFinancingBreakdown => SubtotalAmount.HasValue;

    /// <summary>Gets the formatted installment plan label (for example, <c>6 cuotas mensuales</c>).</summary>
    public string InstallmentPlanLabel => InstallmentScheduleCatalog.FormatPlan(InstallmentCount, InstallmentFrequency);

    /// <summary>Gets the estimated amount per installment.</summary>
    public decimal EstimatedInstallmentAmount => InstallmentCount > 0
        ? Math.Round(OriginalAmount / InstallmentCount, 2, MidpointRounding.AwayFromZero)
        : OriginalAmount;

    /// <summary>Gets the origin tag linking the credit to an authorized credit sale, dispatch, or legacy manual balance.</summary>
    public string OriginLabel => DispatchId.HasValue
        ? $"Envío #ENV-{DispatchId.Value:0000}"
        : (MovementId.HasValue
            ? $"Venta #V-{MovementId.Value:0000}"
            : (IsLegacyManual ? "Saldo manual histórico" : "Venta a crédito"));

    private DateTime EffectiveReferenceDate => (ReferenceBusinessDate ?? DateTime.Today).Date;
    private int EffectiveGraceDays => Math.Max(0, DelinquencyGraceDays);

    /// <summary>Gets whether the account is past its due date but still within the configured grace period.</summary>
    public bool IsInGracePeriod => Status == StoreCreditStatus.Open
        && DueDate.HasValue
        && EffectiveGraceDays > 0
        && DueDate.Value.Date < EffectiveReferenceDate
        && EffectiveReferenceDate <= DueDate.Value.Date.AddDays(EffectiveGraceDays);

    /// <summary>Gets whether the account is open and past its due date plus any configured delinquency grace days.</summary>
    public bool IsOverdue => Status == StoreCreditStatus.Open
        && DueDate.HasValue
        && EffectiveReferenceDate > DueDate.Value.Date.AddDays(EffectiveGraceDays);

    /// <summary>Gets whether the account is active and due within the next 7 days (including today).</summary>
    public bool IsDueSoon => Status == StoreCreditStatus.Open
        && DueDate.HasValue
        && !IsOverdue
        && !IsInGracePeriod
        && (DueDate.Value.Date - EffectiveReferenceDate).Days <= 7;

    /// <summary>Gets the signed calendar days remaining until due date (negative when past due).</summary>
    public int? DaysUntilDue => DueDate.HasValue
        ? (DueDate.Value.Date - EffectiveReferenceDate).Days
        : null;

    /// <summary>Gets a semantic urgency token driving visual due-date feedback in the UI.</summary>
    public string DueDateUrgency => Status switch
    {
        StoreCreditStatus.Paid => "Settled",
        StoreCreditStatus.Cancelled => "Cancelled",
        _ when !DueDate.HasValue => "NoDueDate",
        _ when IsOverdue => "Overdue",
        _ when IsInGracePeriod => "InGracePeriod",
        _ when IsDueSoon => "DueSoon",
        _ => "OnTrack"
    };

    /// <summary>Gets a human-readable due-date feedback banner with days remaining, grace days, or days overdue.</summary>
    public string DueDateCountdownLabel
    {
        get
        {
            if (Status == StoreCreditStatus.Paid)
                return HasSettledAt ? $"Liquidado el {SettledAtShort}" : "Crédito liquidado";

            if (Status == StoreCreditStatus.Cancelled)
                return "Crédito anulado";

            if (!DueDate.HasValue)
                return "Sin fecha límite";

            if (IsInGracePeriod)
            {
                var graceRemaining = (DueDate.Value.Date.AddDays(EffectiveGraceDays) - EffectiveReferenceDate).Days;
                return graceRemaining switch
                {
                    <= 0 => "En gracia (último día antes de mora)",
                    1 => "En gracia (1 día antes de mora)",
                    _ => $"En gracia ({graceRemaining} días antes de mora)"
                };
            }

            var days = (DueDate.Value.Date - EffectiveReferenceDate).Days;
            return days switch
            {
                < -1 => $"Vencido hace {Math.Abs(days)} días",
                -1 => "Vencido hace 1 día",
                0 => "Vence hoy",
                1 => "Vence mañana",
                <= 7 => $"Vence en {days} días",
                _ => $"Faltan {days} días"
            };
        }
    }

    /// <summary>Gets the amortization progress percentage (0 to 100) for progress indicators.</summary>
    public double PaidProgressPercent => OriginalAmount > 0m
        ? Math.Clamp((double)Math.Round(PaidAmount / OriginalAmount * 100m, 1, MidpointRounding.AwayFromZero), 0.0, 100.0)
        : 0.0;

    /// <summary>Gets a concise percentage label describing repayment progress.</summary>
    public string PaidProgressLabel => $"{Math.Round(PaidProgressPercent, 0, MidpointRounding.AwayFromZero):0}% pagado";

    /// <summary>Gets whether the account is currently open with remaining balance.</summary>
    public bool IsOpen => Status == StoreCreditStatus.Open;

    /// <summary>Gets whether the account is active and already has partial installments collected.</summary>
    public bool IsPartiallyPaid => Status == StoreCreditStatus.Open && PaidAmount > 0m && RemainingBalance > 0m;

    /// <summary>Gets whether the account has been paid in full (liquidated).</summary>
    public bool IsPaid => Status == StoreCreditStatus.Paid;

    /// <summary>Gets whether the account has been settled completely.</summary>
    public bool IsSettled => Status == StoreCreditStatus.Paid;

    /// <summary>Gets whether the account was voided.</summary>
    public bool IsCancelled => Status == StoreCreditStatus.Cancelled;

    /// <summary>Gets whether the customer holds an authorized credit balance (saldo a favor) on this account.</summary>
    public bool HasCustomerCreditBalance => CustomerCreditBalance > 0m;

    /// <summary>Gets whether a liquidation timestamp is available.</summary>
    public bool HasSettledAt => SettledAt.HasValue;

    /// <summary>Gets the Spanish status badge text.</summary>
    public string StatusLabel => Status switch
    {
        StoreCreditStatus.Open when IsOverdue => "Vencido",
        StoreCreditStatus.Open when IsPartiallyPaid => "Parcial",
        StoreCreditStatus.Open => "Activo",
        StoreCreditStatus.Paid => "Liquidado",
        StoreCreditStatus.Cancelled => "Anulado",
        _ => Status.ToString()
    };

    /// <summary>Gets a compact creation timestamp label.</summary>
    public string CreatedAtShort => CreatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Gets a compact settlement timestamp label when the credit is liquidated.</summary>
    public string SettledAtShort => SettledAt.HasValue
        ? SettledAt.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
        : string.Empty;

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
/// Read projection of a customer installment, settlement, reversal, or refund recorded toward a store credit account.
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
    string ReceivedByName,
    StoreCreditPaymentKind EntryKind = StoreCreditPaymentKind.Installment,
    string OperationId = "",
    int? ReversedPaymentId = null,
    string ReceiptCode = "",
    bool IsReversed = false,
    decimal TenderedAmount = 0m,
    decimal ExcessAmount = 0m,
    OverpaymentHandlingMode OverpaymentMode = OverpaymentHandlingMode.Reject,
    int? SourceStoreCreditAccountId = null)
{
    /// <summary>Gets whether this ledger entry originated from an internal customer credit balance transfer.</summary>
    public bool IsCreditBalanceTransfer => SourceStoreCreditAccountId.HasValue;

    /// <summary>Gets whether this ledger entry represents a refund/credit note reversing collected installments.</summary>
    public bool IsRefund => EntryKind == StoreCreditPaymentKind.Refund || (Amount < 0m && EntryKind != StoreCreditPaymentKind.Reversal);

    /// <summary>Gets whether this entry is a compensating reversal of an earlier payment.</summary>
    public bool IsReversal => EntryKind == StoreCreditPaymentKind.Reversal;

    /// <summary>Gets whether this payment settled the credit completely.</summary>
    public bool IsSettlement => EntryKind == StoreCreditPaymentKind.Settlement;

    /// <summary>Gets whether this positive payment can still be reversed via a compensating movement.</summary>
    public bool CanReverse => Amount > 0m && !IsRefund && !IsReversal && !IsReversed;

    /// <summary>Gets whether this entry generated a settlement receipt reference.</summary>
    public bool HasReceiptCode => !string.IsNullOrWhiteSpace(ReceiptCode);

    /// <summary>Gets the entry classification badge displayed alongside the payment method.</summary>
    public string EntryKindLabel => EntryKind switch
    {
        StoreCreditPaymentKind.Settlement => "Liquidación",
        StoreCreditPaymentKind.Reversal => "Reversión",
        StoreCreditPaymentKind.Refund => "Reembolso",
        _ when IsReversed => "Abono (revertido)",
        _ => "Abono"
    };

    /// <summary>Gets the Spanish label for the payment method used for this installment, settlement, reversal, or refund.</summary>
    public string PaymentMethodLabel => IsCreditBalanceTransfer
        ? EntryKind switch
        {
            StoreCreditPaymentKind.Reversal => $"Reversión (Saldo a favor #CR-{SourceStoreCreditAccountId!.Value:0000})",
            StoreCreditPaymentKind.Settlement => $"Liquidación (Saldo a favor #CR-{SourceStoreCreditAccountId!.Value:0000})",
            _ => $"Saldo a favor (#CR-{SourceStoreCreditAccountId!.Value:0000})"
        }
        : EntryKind switch
        {
            StoreCreditPaymentKind.Reversal => $"Reversión ({PaymentMethodCatalog.GetLabel(PaymentMethod)})",
            StoreCreditPaymentKind.Refund => $"Reembolso ({PaymentMethodCatalog.GetLabel(PaymentMethod)})",
            StoreCreditPaymentKind.Settlement => $"Liquidación ({PaymentMethodCatalog.GetLabel(PaymentMethod)})",
            _ when Amount < 0m => $"Reembolso ({PaymentMethodCatalog.GetLabel(PaymentMethod)})",
            _ => PaymentMethodCatalog.GetLabel(PaymentMethod)
        };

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

    /// <summary>Gets a clean metadata subtitle omitting empty reference or receipt tokens.</summary>
    public string MetadataSummary
    {
        get
        {
            var parts = new List<string> { ReceivedByDisplay };
            if (HasReferenceCode)
                parts.Add($"Ref: {ReferenceCode}");
            if (HasReceiptCode)
                parts.Add(ReceiptCode);
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>
/// Definitive settlement receipt projection used for viewing, verifying via QR, and 80 mm thermal printing/reprinting.
/// </summary>
public sealed record StoreCreditSettlementReceiptDto(
    string OperationId,
    string ReceiptCode,
    int CreditId,
    string CreditFolio,
    int PaymentId,
    string CustomerName,
    string CustomerDocument,
    string CustomerPhone,
    string ProductSummary,
    decimal OriginalAmount,
    decimal PreviousPaymentsTotal,
    decimal LastPaymentAmount,
    decimal TenderedAmount,
    decimal ExcessAmount,
    OverpaymentHandlingMode OverpaymentMode,
    decimal CustomerCreditBalance,
    decimal TotalPaid,
    decimal RemainingBalance,
    PaymentMethodType PaymentMethod,
    string PaymentMethodLabel,
    string PaymentReference,
    DateTime SettledAt,
    Guid? ResponsibleUserGuid,
    string ResponsibleUserName,
    string CreditStatusLabel,
    string CurrencyCode,
    string QrPayload,
    string VerificationCode)
{
    public string SettledAtShort => SettledAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public string ResponsibleShortGuid => ResponsibleUserGuid.HasValue && ResponsibleUserGuid.Value != Guid.Empty
        ? ResponsibleUserGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    public string ResponsibleDisplay => string.IsNullOrEmpty(ResponsibleShortGuid)
        ? ResponsibleUserName
        : $"{ResponsibleUserName} ({ResponsibleShortGuid})";

    public bool HasExcess => ExcessAmount > 0m;
}

/// <summary>
/// Read projection of a persisted financial audit entry on a store credit account.
/// </summary>
public sealed record StoreCreditAuditEntryDto(
    int Id,
    string TransactionId,
    int StoreCreditAccountId,
    int? PaymentId,
    string EventType,
    DateTime OccurredAt,
    Guid? ActorGuid,
    string ActorName,
    decimal PreviousBalance,
    decimal NewBalance,
    decimal Amount,
    PaymentMethodType? PaymentMethod,
    StoreCreditStatus PreviousStatus,
    StoreCreditStatus NewStatus,
    string ReceiptReference,
    string Notes,
    string CurrencyCode)
{
    public string OccurredAtShort => OccurredAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    public string PaymentMethodLabel => PaymentMethod.HasValue
        ? PaymentMethodCatalog.GetLabel(PaymentMethod.Value)
        : "-";

    public string EventTypeLabel => EventType switch
    {
        "Creation" => "Apertura",
        "Payment" => "Abono",
        "Settlement" => "Liquidación",
        "Reversal" => "Reversión",
        "Reactivation" => "Reactivación por reversión",
        "Refund" => "Reembolso",
        "Cancellation" => "Anulación",
        "CreditBalanceRefund" => "Devolución saldo a favor",
        "CreditBalanceAppliedOut" => "Saldo a favor aplicado",
        "CreditBalanceRestored" => "Saldo a favor restaurado",
        _ => EventType
    };
}

/// <summary>
/// Catalog product line attached to a manual store credit so stock is validated and deducted atomically.
/// </summary>
public sealed record StoreCreditProductItem(int ProductId, int Quantity);

/// <summary>
/// Request payload for opening a manual store credit account (for example, migrating an existing customer balance
/// or fiando catalog products with atomic inventory deduction).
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
    InstallmentFrequency InstallmentFrequency = InstallmentFrequency.Monthly,
    IReadOnlyList<StoreCreditProductItem>? Items = null);

/// <summary>
/// Request payload for recording an installment or final settlement against an open store credit account.
/// </summary>
public sealed record RegisterStoreCreditPaymentRequest(
    int StoreCreditAccountId,
    decimal Amount,
    PaymentMethodType PaymentMethod,
    string ReferenceCode = "",
    string Notes = "",
    string? OperationId = null,
    OverpaymentHandlingMode OverpaymentHandling = OverpaymentHandlingMode.Reject);

/// <summary>
/// Request payload for reversing an existing store credit payment via a compensating ledger entry.
/// </summary>
public sealed record ReverseStoreCreditPaymentRequest(
    int StoreCreditAccountId,
    int PaymentId,
    string Reason,
    string? OperationId = null);

/// <summary>
/// Request payload for refunding part or all of a customer's authorized credit balance (saldo a favor).
/// </summary>
public sealed record RefundCustomerCreditBalanceRequest(
    int StoreCreditAccountId,
    decimal Amount,
    PaymentMethodType PaymentMethod,
    string ReferenceCode = "",
    string Notes = "",
    string? OperationId = null);

/// <summary>
/// Request payload for applying a customer's authorized credit balance (saldo a favor) toward an open credit account.
/// </summary>
public sealed record ApplyCustomerCreditBalanceRequest(
    int SourceAccountId,
    int TargetAccountId,
    decimal Amount,
    string Notes = "",
    string? OperationId = null);

/// <summary>
/// Optional filter criteria for querying store credit accounts across active portfolio and history.
/// </summary>
public sealed record StoreCreditFilter(
    StoreCreditStatus? Status = null,
    bool OverdueOnly = false,
    string? SearchTerm = null,
    bool ActiveOnly = false,
    bool PartiallyPaidOnly = false);

/// <summary>
/// Aggregated portfolio KPI summary separating active receivables from historical granted and recovered totals.
/// </summary>
public sealed record StoreCreditSummaryDto(
    int OpenAccountsCount,
    int OverdueAccountsCount,
    int PaidAccountsCount,
    decimal TotalReceivableBalance,
    decimal TotalCollectedAmount,
    int PartiallyPaidAccountsCount = 0,
    int CancelledAccountsCount = 0,
    decimal TotalHistoricalGrantedAmount = 0m,
    decimal TotalHistoricalRecoveredAmount = 0m,
    decimal TotalCustomerCreditBalance = 0m,
    bool IncludesFinancialTotals = true);
