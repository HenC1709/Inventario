using TiendaBodegas.Domain.Entities;
using TiendaBodegas.Domain.Enums;

namespace TiendaBodegas.Domain.Interfaces;

/// <summary>
/// Repository contract for managing <see cref="StockMovement"/> persistence and queries.
/// </summary>
public interface IStockMovementRepository : IRepository<StockMovement>
{
    /// <summary>
    /// Retrieves all stock movements associated with the specified product identifier.
    /// </summary>
    IEnumerable<StockMovement> GetByProductId(int productId);

    /// <summary>
    /// Retrieves all stock movements matching the specified movement type.
    /// </summary>
    IEnumerable<StockMovement> GetByMovementType(MovementType movementType);

    /// <summary>
    /// Batch-updates movement unit prices, commissions, net amounts, and currency codes during currency re-denomination.
    /// </summary>
    void UpdateCurrencyAmountsRange(IEnumerable<StockMovement> movements) { }

    /// <summary>
    /// Computes the net stock balance (entries minus exits) for a single product without loading all movement rows.
    /// </summary>
    int GetStockSumByProductId(int productId) =>
        GetByProductId(productId).Sum(m => m.MovementType switch
        {
            MovementType.Entry => m.Quantity,
            MovementType.Exit => -m.Quantity,
            _ => 0
        });

    /// <summary>
    /// Computes net stock balances grouped by product identifier without hydrating full movement entities.
    /// </summary>
    IReadOnlyDictionary<int, int> GetStockSumsByProduct() =>
        GetAll()
            .Where(m => m.MovementType is MovementType.Entry or MovementType.Exit)
            .GroupBy(m => m.ProductId)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(m => m.MovementType == MovementType.Entry ? m.Quantity : -m.Quantity));

    /// <summary>
    /// Computes the latest entry/exit movement date grouped by product identifier without hydrating full movement entities.
    /// </summary>
    IReadOnlyDictionary<int, DateTime> GetLastMovementDateByProduct() =>
        GetAll()
            .Where(m => m.MovementType is MovementType.Entry or MovementType.Exit)
            .GroupBy(m => m.ProductId)
            .ToDictionary(g => g.Key, g => g.Max(m => m.Date));

    /// <summary>
    /// Deletes a single stock movement by identifier. Restricted to safe cleanup of initial stock during product deletion.
    /// </summary>
    void Delete(int id) => throw new NotSupportedException("La eliminación individual de movimientos no está habilitada en este repositorio.");
}
