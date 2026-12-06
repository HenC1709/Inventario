using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Data transfer object carrying the parameters required to register a single-warehouse entry or exit movement,
/// including POS payment method, approval reference, and optional store credit customer details.
/// </summary>
public sealed record StockMovementRequest(
    int ProductId,
    MovementType MovementType,
    int Quantity,
    string Notes = "",
    PaymentMethodType PaymentMethod = PaymentMethodType.Cash,
    string PaymentReference = "",
    string CustomerName = "",
    string CustomerDocument = "",
    string CustomerPhone = "",
    DateTime? CreditDueDate = null,
    int CreditInstallmentCount = 1,
    InstallmentFrequency CreditInstallmentFrequency = InstallmentFrequency.Monthly);
