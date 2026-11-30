namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Represents an auditable modification applied to a product, including quick stock adjustments,
/// dispatch exits, and catalog metadata changes.
/// </summary>
public class ProductModification
{
    public int Id { get; private set; }
    public DateTime Date { get; private set; }
    public int ProductId { get; private set; }
    public string ProductSku { get; private set; } = string.Empty;
    public string ProductName { get; private set; } = string.Empty;
    public string ActionType { get; private set; } = string.Empty;
    public int QuantityDelta { get; private set; }
    public int PreviousStock { get; private set; }
    public int NewStock { get; private set; }
    public string PerformedBy { get; private set; } = "Sistema";
    public Guid? PerformedByGuid { get; private set; }
    public string Notes { get; private set; } = string.Empty;

    /// <summary>
    /// Parameterless constructor for serialization and ORM/data hydration.
    /// </summary>
    public ProductModification() { }

    /// <summary>
    /// Initializes a new product modification record with optional timestamp and actor GUID.
    /// </summary>
    public ProductModification(
        int productId,
        string productSku,
        string productName,
        string actionType,
        int quantityDelta,
        int previousStock,
        int newStock,
        string performedBy = "Sistema",
        string notes = "",
        DateTime? date = null,
        Guid? performedByGuid = null)
    {
        Date = date ?? DateTime.Now;
        ProductId = productId;
        ProductSku = (productSku ?? string.Empty).Trim();
        ProductName = (productName ?? string.Empty).Trim();
        ActionType = (actionType ?? string.Empty).Trim();
        QuantityDelta = quantityDelta;
        PreviousStock = previousStock;
        NewStock = newStock;
        PerformedBy = string.IsNullOrWhiteSpace(performedBy) ? "Sistema" : performedBy.Trim();
        PerformedByGuid = performedByGuid.HasValue && performedByGuid.Value != Guid.Empty ? performedByGuid : null;
        Notes = (notes ?? string.Empty).Trim();
    }

    /// <summary>
    /// Assigns the persisted identifier once after insertion.
    /// </summary>
    public void AssignId(int id)
    {
        if (id <= 0)
            throw new ArgumentOutOfRangeException(nameof(id), "Id must be greater than zero.");

        if (Id == 0)
            Id = id;
    }
}
