namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Immutable line item captured from the real product/combo catalog at the moment a credit sale is confirmed.
/// </summary>
public class StoreCreditSaleItem
{
    public int Id { get; private set; }
    public int StoreCreditAccountId { get; private set; }
    public int ProductId { get; private set; }
    public string ProductSku { get; private set; } = string.Empty;
    public string ProductName { get; private set; } = string.Empty;
    public bool IsCombo { get; private set; }
    public int Quantity { get; private set; }
    public decimal UnitSalePrice { get; private set; }
    public decimal LineSubtotal { get; private set; }
    public int ExitMovementId { get; private set; }

    public StoreCreditSaleItem() { }

    public StoreCreditSaleItem(
        int storeCreditAccountId,
        int productId,
        string productSku,
        string productName,
        bool isCombo,
        int quantity,
        decimal unitSalePrice,
        decimal lineSubtotal,
        int exitMovementId)
    {
        if (storeCreditAccountId <= 0)
            throw new ArgumentOutOfRangeException(nameof(storeCreditAccountId));
        if (productId <= 0)
            throw new ArgumentOutOfRangeException(nameof(productId));
        if (quantity <= 0)
            throw new ArgumentOutOfRangeException(nameof(quantity));
        if (unitSalePrice < 0m || lineSubtotal < 0m)
            throw new ArgumentOutOfRangeException(nameof(unitSalePrice));

        StoreCreditAccountId = storeCreditAccountId;
        ProductId = productId;
        ProductSku = (productSku ?? string.Empty).Trim();
        ProductName = (productName ?? string.Empty).Trim();
        IsCombo = isCombo;
        Quantity = quantity;
        UnitSalePrice = unitSalePrice;
        LineSubtotal = lineSubtotal;
        ExitMovementId = exitMovementId;
    }

    public static StoreCreditSaleItem Hydrate(
        int id,
        int storeCreditAccountId,
        int productId,
        string productSku,
        string productName,
        bool isCombo,
        int quantity,
        decimal unitSalePrice,
        decimal lineSubtotal,
        int exitMovementId) => new()
    {
        Id = id,
        StoreCreditAccountId = storeCreditAccountId,
        ProductId = productId,
        ProductSku = productSku ?? string.Empty,
        ProductName = productName ?? string.Empty,
        IsCombo = isCombo,
        Quantity = quantity,
        UnitSalePrice = unitSalePrice,
        LineSubtotal = lineSubtotal,
        ExitMovementId = exitMovementId
    };

    public void AssignId(int id)
    {
        if (id > 0 && Id == 0)
            Id = id;
    }

    /// <summary>Re-denominates unit price and line subtotal while preserving quantity invariants.</summary>
    public void ConvertCurrency(decimal exchangeRate, int decimalPlaces = 2)
    {
        if (exchangeRate <= 0m)
            throw new ArgumentOutOfRangeException(nameof(exchangeRate), "La tasa de cambio debe ser mayor a cero.");

        if (decimalPlaces is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(decimalPlaces), "Los decimales deben estar entre 0 y 4.");

        var minPositive = decimalPlaces == 0 ? 1m : (decimal)Math.Pow(10, -decimalPlaces);
        var convertedUnit = Math.Round(UnitSalePrice * exchangeRate, decimalPlaces, MidpointRounding.AwayFromZero);
        UnitSalePrice = UnitSalePrice > 0m && convertedUnit == 0m ? minPositive : convertedUnit;
        LineSubtotal = UnitSalePrice * Quantity;
    }
}
