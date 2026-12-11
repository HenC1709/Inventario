namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Projection representing a recorded stock dispatch ready for 80 mm shipping ticket printing.
/// </summary>
public sealed record DispatchTicketDto(
    int DispatchId,
    int MovementId,
    DateTime Date,
    int ProductId,
    string ProductSku,
    string ProductName,
    int Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    string RecipientName,
    string DestinationAddress,
    string ReferenceCode,
    string Notes,
    string DispatchedBy,
    decimal ShippingFee = 0m,
    decimal DistanceKm = 0m,
    int EstimatedMinutes = 0,
    string PaymentMethodLabel = "Contra entrega",
    decimal? SubtotalAmount = null,
    string OriginChannel = "",
    string PaymentPlatform = "",
    string CourierName = "",
    bool ShippingPaidByCustomerOnDelivery = false,
    string SalePaymentMethodLabel = "",
    decimal CommissionAmount = 0m,
    decimal CommissionPercent = 0m,
    bool FeeAddedToCustomer = false)
{
    /// <summary>Gets the product subtotal prior to shipping fee.</summary>
    public decimal ResolvedSubtotal => SubtotalAmount ?? (UnitPrice * Quantity);

    /// <summary>Gets the amount collected by the store (excludes shipping paid directly to the courier on delivery).</summary>
    public decimal StoreCollectableAmount => ShippingPaidByCustomerOnDelivery
        ? ResolvedSubtotal
        : TotalAmount;
}
