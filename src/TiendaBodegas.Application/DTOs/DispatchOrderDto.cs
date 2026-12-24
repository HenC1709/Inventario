using System.Globalization;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Read projection of a managed <see cref="Domain.Entities.DispatchOrder"/> for rectification and printing workflows.
/// </summary>
public sealed record DispatchOrderDto(
    int Id,
    DateTime CreatedAt,
    DateTime UpdatedAt,
    int MovementId,
    int ProductId,
    string ProductSku,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    decimal SubtotalAmount,
    decimal DistanceKm,
    int EstimatedMinutes,
    decimal ShippingFee,
    decimal TotalAmount,
    DispatchPaymentMethod PaymentMethod,
    DispatchStatus Status,
    string RecipientName,
    string DestinationAddress,
    string ReferenceCode,
    string Notes,
    string CreatedBy,
    string ReviewedBy,
    string ReviewNotes,
    bool StockRestored,
    string OriginChannel = "",
    string PaymentPlatform = "",
    string ProofFilePath = "",
    string CourierName = "",
    bool ShippingPaidByCustomerOnDelivery = false,
    Guid? CreatedByGuid = null,
    Guid? ReviewedByGuid = null,
    PaymentMethodType SalePaymentMethod = PaymentMethodType.Cash,
    decimal CommissionPercent = 0m,
    decimal CommissionAmount = 0m,
    bool FeeAddedToCustomer = false,
    DateTime? CollectedAt = null,
    Guid? CollectedByGuid = null,
    string CollectedByName = "",
    decimal? CollectedAmount = null,
    PaymentMethodType? CollectedPaymentMethod = null,
    DateTime? RefundedAt = null,
    Guid? RefundedByGuid = null,
    string RefundedByName = "",
    PaymentMethodType? RefundedPaymentMethod = null,
    bool IsLegacyPreV29 = false)
{
    /// <summary>Gets the compact 8-character GUID code of the employee who created this dispatch.</summary>
    public string CreatedByShortGuid => CreatedByGuid.HasValue && CreatedByGuid.Value != Guid.Empty
        ? CreatedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets the creator display name paired with their compact GUID code when available.</summary>
    public string CreatedByDisplay => string.IsNullOrEmpty(CreatedByShortGuid)
        ? CreatedBy
        : $"{CreatedBy} ({CreatedByShortGuid})";

    /// <summary>Gets the formatted folio identifier (for example, <c>#ENV-0001</c>).</summary>
    public string FolioCode => $"#ENV-{Id:0000}";

    /// <summary>Gets a compact timestamp label for the detail header.</summary>
    public string CreatedAtShort => CreatedAt.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Gets whether customer delivery notes were provided.</summary>
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);

    /// <summary>Gets whether an administrator review or halt/return note was recorded.</summary>
    public bool HasReviewNotes => !string.IsNullOrWhiteSpace(ReviewNotes);

    /// <summary>Gets the contextual label for the shipping cost line in the detail summary.</summary>
    public string ShippingLineLabel => IsCashOnDelivery
        ? (ShippingPaidByCustomerOnDelivery ? "Domicilio (Al recibir)" : "Domicilio (Incluido)")
        : "Tarifa envío";

    /// <summary>Gets the contextual label for the final total line in the detail summary.</summary>
    public string FinalTotalLabel => IsCashOnDelivery
        ? (ShippingPaidByCustomerOnDelivery ? "Cobrar productos" : "Cobrar al entregar")
        : "Total envío";

    /// <summary>Gets the Spanish label for the dispatch lifecycle state.</summary>
    public string StatusLabel => Status switch
    {
        DispatchStatus.PendingReview => "Pendiente revisión",
        DispatchStatus.Approved => "Aceptado",
        DispatchStatus.Dispatched => "Enviado",
        DispatchStatus.Stopped => "Detenido",
        DispatchStatus.Returned => "Devuelto",
        _ => Status.ToString()
    };

    /// <summary>Gets a compact lifecycle badge label designed for dense table columns.</summary>
    public string ShortStatusLabel => Status switch
    {
        DispatchStatus.PendingReview => "Pendiente",
        DispatchStatus.Approved => "Ticket listo",
        DispatchStatus.Dispatched => "Enviado",
        DispatchStatus.Stopped => "Detenido",
        DispatchStatus.Returned => "Devuelto",
        _ => Status.ToString()
    };

    /// <summary>Gets the Spanish label for the payment modality.</summary>
    public string PaymentMethodLabel => PaymentMethod switch
    {
        DispatchPaymentMethod.CashOnDelivery => "Contra entrega",
        DispatchPaymentMethod.Prepaid => SalePaymentMethod switch
        {
            PaymentMethodType.Addi => "Addi",
            PaymentMethodType.Sistecredito => "Sistecrédito",
            PaymentMethodType.StoreCredit => "Crédito propio",
            PaymentMethodType.Card => "Tarjeta",
            _ => "Pago previo"
        },
        _ => PaymentMethod.ToString()
    };

    /// <summary>Gets the localized Spanish label for the underlying POS payment method.</summary>
    public string SalePaymentMethodLabel => PaymentMethodCatalog.GetLabel(SalePaymentMethod);

    /// <summary>Gets whether a provider commission (Addi or Sistecrédito) applies to this dispatch.</summary>
    public bool HasCommission => CommissionAmount > 0m;

    /// <summary>Gets the net store payout after any provider commission, excluding courier-collected COD shipping.</summary>
    public decimal NetAmount
    {
        get
        {
            if (IsCashOnDelivery && ShippingPaidByCustomerOnDelivery)
                return Math.Max(0m, SubtotalAmount - CommissionAmount);

            return FeeAddedToCustomer
                ? SubtotalAmount + ShippingFee
                : Math.Max(0m, TotalAmount - CommissionAmount);
        }
    }

    /// <summary>Gets whether this dispatch uses cash-on-delivery modality.</summary>
    public bool IsCashOnDelivery => PaymentMethod == DispatchPaymentMethod.CashOnDelivery;

    /// <summary>Gets whether this dispatch uses prepaid transfer modality.</summary>
    public bool IsPrepaid => PaymentMethod == DispatchPaymentMethod.Prepaid;

    /// <summary>Gets whether an origin channel (WhatsApp, Instagram, Tienda, etc.) was recorded.</summary>
    public bool HasOriginChannel => !string.IsNullOrWhiteSpace(OriginChannel);

    /// <summary>Gets whether a payment platform (Nequi, Bancolombia, Zelle, etc.) was recorded.</summary>
    public bool HasPaymentPlatform => !string.IsNullOrWhiteSpace(PaymentPlatform);

    /// <summary>Gets whether a transfer reference code was recorded.</summary>
    public bool HasReferenceCode => !string.IsNullOrWhiteSpace(ReferenceCode);

    /// <summary>Gets whether a payment proof screenshot/document is attached.</summary>
    public bool HasProofFile => !string.IsNullOrWhiteSpace(ProofFilePath);

    /// <summary>Gets the file name of the attached payment proof.</summary>
    public string ProofFileName => string.IsNullOrWhiteSpace(ProofFilePath)
        ? string.Empty
        : Path.GetFileName(ProofFilePath);

    /// <summary>Gets whether a courier or carrier name was recorded for COD.</summary>
    public bool HasCourierName => !string.IsNullOrWhiteSpace(CourierName);

    /// <summary>Gets the shipping collection explanation for COD dispatches.</summary>
    public string ShippingCollectionLabel => ShippingPaidByCustomerOnDelivery
        ? "Lo paga el cliente al recibir"
        : "Incluido en el total";

    /// <summary>Gets the amount to settle for products/total depending on COD shipping payment mode.</summary>
    public decimal StoreCollectableAmount => IsCashOnDelivery && ShippingPaidByCustomerOnDelivery
        ? SubtotalAmount
        : TotalAmount;

    /// <summary>Gets a compact summary of distance and estimated delivery time.</summary>
    public string RouteSummary => $"{DistanceKm:0.##} km · {EstimatedMinutes} min";

    /// <summary>Gets whether the 80 mm shipping ticket can be printed for this order.</summary>
    public bool CanPrintTicket => Status is DispatchStatus.Approved or DispatchStatus.Dispatched;

    /// <summary>Gets whether this order is still waiting for owner approval.</summary>
    public bool IsPending => Status == DispatchStatus.PendingReview;

    /// <summary>Gets whether this order is approved and ready to dispatch.</summary>
    public bool IsApproved => Status == DispatchStatus.Approved;

    /// <summary>Gets whether this order has already been dispatched out for delivery.</summary>
    public bool IsDispatched => Status == DispatchStatus.Dispatched;

    /// <summary>Gets whether this order is closed (stopped or returned).</summary>
    public bool IsClosed => Status is DispatchStatus.Stopped or DispatchStatus.Returned;

    /// <summary>Gets whether this order can be stopped before delivery.</summary>
    public bool CanStop => Status is DispatchStatus.PendingReview or DispatchStatus.Approved;

    /// <summary>Gets whether a customer return can be registered for this order.</summary>
    public bool CanReturn => Status is DispatchStatus.Approved or DispatchStatus.Dispatched;

    /// <summary>Gets whether this dispatch is financed via internal store credit (collected through Cartera).</summary>
    public bool IsStoreCreditSale => SalePaymentMethod == PaymentMethodType.StoreCredit;

    /// <summary>Gets whether monetary collection has been explicitly confirmed for this dispatch.</summary>
    public bool IsCollected => CollectedAt.HasValue;

    /// <summary>Gets whether a previously collected dispatch had an effective monetary refund recorded.</summary>
    public bool IsRefunded => RefundedAt.HasValue;

    /// <summary>Gets whether an employee can currently confirm monetary collection for this dispatch.</summary>
    public bool CanRegisterCollection => !IsLegacyPreV29
        && !IsClosed
        && !IsCollected
        && !IsStoreCreditSale
        && (IsPrepaid || Status is DispatchStatus.Approved or DispatchStatus.Dispatched);

    /// <summary>Gets whether this closed, previously collected dispatch still has a pending monetary refund.</summary>
    public bool IsRefundPending => IsClosed
        && IsCollected
        && !IsRefunded
        && !IsStoreCreditSale
        && CollectedAmount.HasValue
        && CollectedAmount.Value > 0m;

    /// <summary>Gets whether an authorized administrator can register an effective refund for this dispatch.</summary>
    public bool CanRegisterRefund => IsRefundPending;

    /// <summary>Gets the compact 8-character GUID code of the employee who confirmed collection.</summary>
    public string CollectedByShortGuid => CollectedByGuid.HasValue && CollectedByGuid.Value != Guid.Empty
        ? CollectedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets the collector display name paired with their compact GUID code when available.</summary>
    public string CollectedByDisplay => string.IsNullOrEmpty(CollectedByShortGuid)
        ? CollectedByName
        : $"{CollectedByName} ({CollectedByShortGuid})";

    /// <summary>Gets the formatted effective collection timestamp.</summary>
    public string CollectedAtShort => CollectedAt.HasValue
        ? CollectedAt.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>Gets the effective payment method label for collection.</summary>
    public string EffectiveCollectedPaymentMethodLabel =>
        PaymentMethodCatalog.GetLabel(CollectedPaymentMethod ?? SalePaymentMethod);

    /// <summary>Gets the compact 8-character GUID code of the authorized user who confirmed the refund.</summary>
    public string RefundedByShortGuid => RefundedByGuid.HasValue && RefundedByGuid.Value != Guid.Empty
        ? RefundedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets the refunder display name paired with their compact GUID code when available.</summary>
    public string RefundedByDisplay => string.IsNullOrEmpty(RefundedByShortGuid)
        ? RefundedByName
        : $"{RefundedByName} ({RefundedByShortGuid})";

    /// <summary>Gets the formatted effective refund timestamp.</summary>
    public string RefundedAtShort => RefundedAt.HasValue
        ? RefundedAt.Value.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
        : string.Empty;

    /// <summary>Gets the effective payment method label used to refund the customer.</summary>
    public string RefundedPaymentMethodLabel => RefundedPaymentMethod.HasValue
        ? PaymentMethodCatalog.GetLabel(RefundedPaymentMethod.Value)
        : string.Empty;

    /// <summary>Gets the semantic tone for the financial status indicator.</summary>
    public string CollectionStatusTone => IsStoreCreditSale
        ? "Neutral"
        : (IsLegacyPreV29
            ? "Legacy"
            : (IsRefunded
                ? "Refunded"
                : (IsRefundPending
                    ? "RefundPending"
                    : (IsCollected
                        ? "Collected"
                        : (IsClosed ? "Neutral" : "Pending")))));

    /// <summary>Gets the Spanish financial collection/refund status label, separated from logistic status.</summary>
    public string CollectionStatusLabel => IsStoreCreditSale
        ? "Crédito propio (cobro en Cartera)"
        : (IsLegacyPreV29
            ? "Histórico: cobro sin verificar"
            : (IsRefunded
                ? "Reembolso confirmado"
                : (IsRefundPending
                    ? "Reembolso pendiente"
                    : (IsCollected
                        ? "Cobro confirmado"
                        : (IsClosed ? "Sin cobro registrado" : "Cobro pendiente")))));

    /// <summary>Gets a concise detail line describing who confirmed collection and when.</summary>
    public string CollectionDetailLabel => IsCollected
        ? $"Cobro: {EffectiveCollectedPaymentMethodLabel} · {CollectedByDisplay} · {CollectedAtShort}"
        : string.Empty;

    /// <summary>Gets a concise detail line describing who confirmed the refund, how, and when.</summary>
    public string RefundDetailLabel => IsRefunded
        ? $"Reembolso: {RefundedPaymentMethodLabel} · {RefundedByDisplay} · {RefundedAtShort}"
        : string.Empty;
}
