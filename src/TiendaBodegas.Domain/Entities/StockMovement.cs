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

    /// <summary>Gets the immutable unit price snapshot captured when this movement was recorded (SalePrice for exits, PurchasePrice for entries).</summary>
    [JsonInclude]
    public decimal? UnitPrice { get; private set; }

    /// <summary>Gets the ISO currency code in which this movement's monetary amounts are denominated.</summary>
    [JsonInclude]
    public string CurrencyCode { get; private set; } = string.Empty;

    /// <summary>Gets the immutable product SKU snapshot captured when this movement was recorded.</summary>
    [JsonInclude]
    public string ProductSku { get; private set; } = string.Empty;

    /// <summary>Gets the structured origin of this movement (standard, dispatch, quick adjustment, or dispatch restore).</summary>
    [JsonInclude]
    public MovementOriginType OriginType { get; private set; } = MovementOriginType.Standard;

    /// <summary>Gets the store-billed shipping fee included in this movement when it originates from a dispatch.</summary>
    [JsonInclude]
    public decimal ShippingFee { get; private set; }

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
        bool feeAddedToCustomer = false,
        decimal? unitPrice = null,
        string currencyCode = "",
        string productSku = "",
        MovementOriginType originType = MovementOriginType.Standard,
        decimal shippingFee = 0m)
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
        UnitPrice = unitPrice.HasValue ? Math.Max(0m, unitPrice.Value) : null;
        CurrencyCode = string.IsNullOrWhiteSpace(currencyCode) ? string.Empty : currencyCode.Trim().ToUpperInvariant();
        ProductSku = (productSku ?? string.Empty).Trim();
        OriginType = Enum.IsDefined(originType) ? originType : MovementOriginType.Standard;
        ShippingFee = Math.Max(0m, shippingFee);
    }

    /// <summary>
    /// Re-denominates this movement's monetary fields when the store changes its operating currency.
    /// </summary>
    public void ConvertCurrency(decimal exchangeRate, string targetCurrencyCode, int decimalPlaces = 2, decimal? fallbackUnitPrice = null)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);
        var sourceUnitPrice = UnitPrice ?? fallbackUnitPrice;
        if (sourceUnitPrice.HasValue)
        {
            var convertedUnit = Math.Round(sourceUnitPrice.Value * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            UnitPrice = sourceUnitPrice.Value > 0m && convertedUnit == 0m ? minPositive : convertedUnit;
        }

        if (CommissionAmount > 0m)
        {
            var convertedCommission = Math.Round(CommissionAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            CommissionAmount = convertedCommission == 0m ? minPositive : convertedCommission;
        }

        if (NetAmount > 0m)
        {
            var convertedNet = Math.Round(NetAmount * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            NetAmount = convertedNet == 0m ? minPositive : convertedNet;
        }

        if (ShippingFee > 0m)
        {
            var convertedShipping = Math.Round(ShippingFee * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
            ShippingFee = convertedShipping == 0m ? minPositive : convertedShipping;
        }

        if (!string.IsNullOrWhiteSpace(targetCurrencyCode))
            CurrencyCode = targetCurrencyCode.Trim().ToUpperInvariant();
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
