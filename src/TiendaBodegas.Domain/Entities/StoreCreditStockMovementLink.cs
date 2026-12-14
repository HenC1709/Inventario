namespace TiendaBodegas.Domain.Entities;

/// <summary>
/// Persisted link between a manual store credit account, its deducted exit movement,
/// and the compensating restore movement recorded if the credit is cancelled.
/// </summary>
public sealed record StoreCreditStockMovementLink(
    int Id,
    int StoreCreditAccountId,
    int ExitMovementId,
    int ProductId,
    int Quantity,
    int? RestoredMovementId = null,
    DateTime? RestoredAt = null);
