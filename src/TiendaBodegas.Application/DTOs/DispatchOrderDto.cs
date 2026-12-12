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
    bool FeeAddedToCustomer = false)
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
}
