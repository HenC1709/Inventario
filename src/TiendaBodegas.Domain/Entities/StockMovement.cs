using System.Text.Json.Serialization;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents a single-warehouse stock entry or exit movement for a product.
/// </summary>
public class StockMovement
{
    [JsonInclude]
    public int Id { get; private set; }

    [JsonInclude]
    [JsonPropertyName("Fecha")]
    public DateTime Date { get; private set; }

    [JsonInclude]
    [JsonPropertyName("ProductoId")]
    public int ProductId { get; private set; }

    [JsonInclude]
    [JsonPropertyName("Cantidad")]
    public int Quantity { get; private set; }

    [JsonInclude]
    [JsonPropertyName("Tipo")]
    public MovementType MovementType { get; private set; }

    [JsonInclude]
    [JsonPropertyName("Observaciones")]
    public string Notes { get; private set; } = string.Empty;

    [JsonInclude]
    public Guid? PerformedByGuid { get; private set; }

    [JsonInclude]
    public string PerformedByName { get; private set; } = "Sistema";

    [JsonInclude]
    public PaymentMethodType PaymentMethod { get; private set; } = PaymentMethodType.Cash;

    [JsonInclude]
    public string PaymentReference { get; private set; } = string.Empty;

    [JsonInclude]
    public string CustomerName { get; private set; } = string.Empty;

    [JsonInclude]
    public decimal CommissionPercent { get; private set; }

    [JsonInclude]
    public decimal CommissionAmount { get; private set; }

    [JsonInclude]
    public decimal NetAmount { get; private set; }

    [JsonInclude]
    public bool FeeAddedToCustomer { get; private set; }

    /// <summary>
    /// Parameterless constructor required for JSON deserialization.
    /// </summary>
    public StockMovement() { }

    /// <summary>
    /// Initializes a new stock movement (entry or exit) with the current timestamp.
    /// </summary>
    public StockMovement(int productId, int quantity, MovementType movementType, string notes = "")
        : this(productId, quantity, movementType, notes, DateTime.Now, null, "Sistema")
    {
    }

    /// <summary>
    /// Initializes a stock movement (entry or exit) with explicit timestamp, optional actor GUID attribution,
    /// and POS payment/credit metadata.
    /// </summary>
    public StockMovement(
        int productId,
        int quantity,
        MovementType movementType,
        string notes,
        DateTime date,
        Guid? performedByGuid = null,
        string performedByName = "Sistema",
        PaymentMethodType paymentMethod = PaymentMethodType.Cash,
        string paymentReference = "",
        string customerName = "",
        decimal commissionPercent = 0m,
        decimal commissionAmount = 0m,
        decimal netAmount = 0m,
        bool feeAddedToCustomer = false)
    {
        Date = date;
        ProductId = productId;
        Quantity = quantity;
        MovementType = movementType;
        Notes = notes ?? string.Empty;
        PerformedByGuid = performedByGuid.HasValue && performedByGuid.Value != Guid.Empty ? performedByGuid : null;
        PerformedByName = string.IsNullOrWhiteSpace(performedByName) ? "Sistema" : performedByName.Trim();
        PaymentMethod = paymentMethod;
        PaymentReference = (paymentReference ?? string.Empty).Trim();
        CustomerName = (customerName ?? string.Empty).Trim();
        CommissionPercent = Math.Clamp(commissionPercent, 0m, 100m);
        CommissionAmount = Math.Max(0m, commissionAmount);
        NetAmount = Math.Max(0m, netAmount);
        FeeAddedToCustomer = feeAddedToCustomer && CommissionAmount > 0m;
    }

    /// <summary>
    /// Assigns a unique identifier to the stock movement if it has not been assigned yet.
    /// </summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
