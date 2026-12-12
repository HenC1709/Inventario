using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Enriched projection of a stock movement including product details and calculated monetary valuation.
/// </summary>
public sealed record StockMovementDisplayDto(
    int Id,
    DateTime Date,
    MovementType MovementType,
    string MovementTypeLabel,
    int ProductId,
    string ProductSku,
    string ProductName,
    string ProductDisplay,
    int Quantity,
    decimal UnitPrice,
    decimal TotalAmount,
    string Notes,
    Guid? PerformedByGuid = null,
    string PerformedByName = "Sistema",
    PaymentMethodType PaymentMethod = PaymentMethodType.Cash,
    string PaymentReference = "",
    string CustomerName = "",
    decimal CommissionPercent = 0m,
    decimal CommissionAmount = 0m,
    decimal NetAmount = 0m,
    bool FeeAddedToCustomer = false,
    MovementOriginType OriginType = MovementOriginType.Standard,
    decimal ShippingFee = 0m)
{
    /// <summary>Gets the compact 8-character uppercase employee GUID code when attributed to a user.</summary>
    public string ShortActorGuid => PerformedByGuid.HasValue && PerformedByGuid.Value != Guid.Empty
        ? PerformedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : string.Empty;

    /// <summary>Gets whether this movement is attributed to a specific user GUID.</summary>
    public bool HasActorGuid => !string.IsNullOrEmpty(ShortActorGuid);

    /// <summary>Gets the actor display name paired with its compact GUID tag when available.</summary>
    public string ActorDisplayLabel => HasActorGuid
        ? $"{PerformedByName} ({ShortActorGuid})"
        : PerformedByName;

    /// <summary>Gets whether this movement is a sale/exit.</summary>
    public bool IsExit => MovementType == MovementType.Exit;

    /// <summary>Gets the compact visual folio code for the movement row (#V-XXXX, #C-XXXX, or #CR-XXXX).</summary>
    public string FolioCode
    {
        get
        {
            if (PaymentMethod == PaymentMethodType.StoreCredit)
            {
                return !string.IsNullOrWhiteSpace(PaymentReference) && PaymentReference.StartsWith("#CR-", StringComparison.OrdinalIgnoreCase)
                    ? PaymentReference.Trim()
                    : $"#CR-{Id:0000}";
            }

            return MovementType == MovementType.Entry ? $"#C-{Id:0000}" : $"#V-{Id:0000}";
        }
    }

    /// <summary>Gets the concise Spanish operation label shown in the movement table Type column.</summary>
    public string OperationKindLabel => MovementType == MovementType.Entry
        ? OriginType switch
        {
            MovementOriginType.DispatchRestore => "Reintegro",
            MovementOriginType.InitialStock => "Stock inicial",
            _ => "Entrada"
        }
        : OriginType switch
        {
            MovementOriginType.QuickAdjustment => "Ajuste",
            MovementOriginType.Dispatch => "Envío",
            _ => PaymentMethod == PaymentMethodType.StoreCredit ? "Crédito" : "Venta"
        };

    /// <summary>Gets the compact product and quantity subtitle line for the movement row.</summary>
    public string ProductQuantityLine => $"{ProductName} · ×{Quantity}";

    /// <summary>Gets a single-line tooltip summary with date, payment method, reference, and notes.</summary>
    public string RowDetailTooltip
    {
        get
        {
            var parts = new List<string>
            {
                $"{Date:dd/MM/yyyy HH:mm}",
                PaymentMethodLabel
            };
            if (HasPaymentReference)
                parts.Add($"Ref: {PaymentReference}");
            if (HasCustomerName)
                parts.Add($"Cliente: {CustomerName}");
            if (!string.IsNullOrWhiteSpace(Notes))
                parts.Add(Notes.Trim());
            return string.Join(" · ", parts);
        }
    }

    /// <summary>Gets the localized Spanish label of the payment method or non-sale movement origin.</summary>
    public string PaymentMethodLabel => OriginType switch
    {
        MovementOriginType.QuickAdjustment => "Ajuste rápido",
        MovementOriginType.DispatchRestore => "Reintegro",
        MovementOriginType.InitialStock => "Stock inicial",
        _ => PaymentMethodCatalog.GetLabel(PaymentMethod)
    };

    /// <summary>Gets whether a payment approval or transfer reference was recorded.</summary>
    public bool HasPaymentReference => !string.IsNullOrWhiteSpace(PaymentReference);

    /// <summary>Gets whether a customer name was recorded (for example, store credit).</summary>
    public bool HasCustomerName => !string.IsNullOrWhiteSpace(CustomerName);

    /// <summary>Gets whether a provider commission or surcharge (Addi or Sistecrédito) applies to this sale.</summary>
    public bool HasCommission => CommissionAmount > 0m;

    /// <summary>Gets the base product subtotal (plus store-billed shipping when applicable) prior to any customer-facing credit surcharge.</summary>
    public decimal BaseSubtotalAmount => (UnitPrice * Quantity) + ShippingFee;

    /// <summary>Gets the resolved net store payout after any provider commission.</summary>
    public decimal ResolvedNetAmount => NetAmount > 0m
        ? NetAmount
        : (FeeAddedToCustomer ? BaseSubtotalAmount : Math.Max(0m, TotalAmount - CommissionAmount));
}
