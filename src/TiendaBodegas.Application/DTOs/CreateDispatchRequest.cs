using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Request payload for creating a pending dispatch order with distance/time shipping criteria.
/// </summary>
public sealed record CreateDispatchRequest(
    int ProductId,
    int Quantity,
    string RecipientName,
    string DestinationAddress,
    DispatchPaymentMethod PaymentMethod,
    decimal DistanceKm = 0m,
    int EstimatedMinutes = 0,
    decimal? CustomShippingFee = null,
    string ReferenceCode = "",
    string Notes = "",
    string OriginChannel = "",
    string PaymentPlatform = "",
    string ProofFilePath = "",
    string CourierName = "",
    bool ShippingPaidByCustomerOnDelivery = false,
    PaymentMethodType? SalePaymentMethod = null,
    string CustomerDocument = "",
    string CustomerPhone = "",
    DateTime? CreditDueDate = null,
    int CreditInstallmentCount = 1,
    InstallmentFrequency CreditInstallmentFrequency = InstallmentFrequency.Monthly);
