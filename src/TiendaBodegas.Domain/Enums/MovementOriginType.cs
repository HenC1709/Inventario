namespace TiendaBodegas.Domain.Enums;

/// <summary>
/// Categorizes the business origin of a <see cref="Entities.StockMovement"/> so reports and payment filters
/// distinguish standard sales/entries from dispatches, quick adjustments, dispatch stock restorations, and initial stock.
/// </summary>
public enum MovementOriginType
{
    Standard = 0,
    Dispatch = 1,
    QuickAdjustment = 2,
    DispatchRestore = 3,
    InitialStock = 4
}
