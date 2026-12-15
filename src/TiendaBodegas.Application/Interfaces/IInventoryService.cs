using TiendaBodegas.Application.DTOs;
using TiendaBodegas.Domain.Entities;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service contract for recording single-warehouse inventory movements, stock queries, and audit reports.
/// </summary>
public interface IInventoryService
{
    /// <summary>
    /// Registers an entry or exit movement from a unified request object.
    /// </summary>
    void RegisterMovement(StockMovementRequest request);

    /// <summary>
    /// Registers a stock entry (replenishment/purchase) for a valid product.
    /// </summary>
    void RegisterEntry(int productId, int quantity, string notes);

    /// <summary>
    /// Registers the initial stock entry for a newly created product that has no prior movements.
    /// </summary>
    void RegisterInitialStock(int productId, int quantity, string notes = "Stock inicial") =>
        RegisterEntry(productId, quantity, notes);

    /// <summary>
    /// Registers a stock exit (sale/adjustment) after verifying available stock.
    /// </summary>
    void RegisterExit(int productId, int quantity, string notes);

    /// <summary>
    /// Retrieves stock movements matching optional filter criteria, ordered from newest to oldest.
    /// </summary>
    IEnumerable<StockMovement> GetMovements(StockMovementFilter? filter = null);

    /// <summary>
    /// Retrieves enriched stock movements with product labels and valuation matching optional filters.
    /// </summary>
    IEnumerable<StockMovementDisplayDto> GetMovementDetails(StockMovementFilter? filter = null);

    /// <summary>
    /// Calculates the net global stock of a product (entries minus exits).
    /// </summary>
    int GetTotalStockByProduct(int productId);

    /// <summary>
    /// Builds a global stock summary per product including supplier info, pricing, and stock status labels.
    /// </summary>
    IEnumerable<ProductStockSummaryDto> GetProductStockSummary();

    /// <summary>
    /// Builds an inventory valuation summary grouped by category (purchase cost vs. sale value).
    /// </summary>
    IEnumerable<CategoryValuationDto> GetCategoryValuationReport();

    /// <summary>
    /// Finds products that have had no inventory movements within the specified trailing <paramref name="days"/> window.
    /// </summary>
    IEnumerable<LowRotationProductDto> GetLowRotationProducts(int days = 30, DateTime? referenceDate = null);

    /// <summary>
    /// Aggregates net sales trend, payment method mix, and top-selling products for the trailing <paramref name="days"/> window.
    /// Excludes quick adjustments, restorations, stopped or returned dispatches, and cancelled store credits.
    /// </summary>
    DashboardAnalyticsDto GetDashboardAnalytics(int days = 30, DateTime? referenceDate = null);

    /// <summary>
    /// Applies a quick signed stock adjustment (+N to add, -N to subtract) directly from inventory without editing product metadata,
    /// recording both the underlying stock movement and an auditable modification entry.
    /// </summary>
    ProductModificationDto AdjustStockQuick(int productId, int quantityDelta, string notes = "");

    /// <summary>
    /// Retrieves audited product modifications matching optional filter criteria, ordered from newest to oldest.
    /// </summary>
    IEnumerable<ProductModificationDto> GetProductModifications(ProductModificationFilter? filter = null);

    /// <summary>
    /// Atomically creates an independent market combo product in inventory with <see cref="AssembleMarketComboRequest.ComboQuantity"/>
    /// units and deducts the corresponding component product quantities from stock, failing if any component lacks stock.
    /// </summary>
    AssembleMarketComboResultDto AssembleMarketCombo(AssembleMarketComboRequest request) =>
        throw new NotSupportedException("El armado de combos de mercado no está disponible en esta implementación.");

    /// <summary>
    /// Returns whether the specified product identifier has a persisted market combo recipe.
    /// </summary>
    bool IsMarketCombo(int productId) => false;

    /// <summary>
    /// Retrieves persisted metadata, component recipe, live component stocks, and additional assembly capacity for a combo.
    /// </summary>
    MarketComboDetailDto? GetMarketComboDetails(int comboProductId) => null;

    /// <summary>
    /// Atomically updates an existing market combo's metadata, component recipe, and assembled quantity,
    /// validating net additional component requirements and restoring removed or reduced component units.
    /// </summary>
    UpdateMarketComboResultDto UpdateMarketCombo(UpdateMarketComboRequest request) =>
        throw new NotSupportedException("La edición de combos de mercado no está disponible en esta implementación.");
}
