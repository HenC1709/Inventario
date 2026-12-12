namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Read projection representing an audited product modification for reports and exports.
/// </summary>
public sealed record ProductModificationDto(
    int Id,
    DateTime Date,
    int ProductId,
    string ProductSku,
    string ProductName,
    string ActionType,
    int QuantityDelta,
    int PreviousStock,
    int NewStock,
    string PerformedBy,
    string Notes,
    Guid? PerformedByGuid = null)
{
    /// <summary>
    /// Gets the signed stock variation string (for example, <c>+5</c>, <c>-2</c>, or <c>0</c>).
    /// </summary>
    public string SignedDeltaText => QuantityDelta > 0
        ? $"+{QuantityDelta}"
        : QuantityDelta.ToString();

    /// <summary>
    /// Gets the stock transition summary in <c>previous -> new</c> format.
    /// </summary>
    public string StockTransitionText => $"{PreviousStock} -> {NewStock}";

    /// <summary>
    /// Gets whether this modification increased stock.
    /// </summary>
    public bool IsPositiveDelta => QuantityDelta > 0;

    /// <summary>
    /// Gets whether this modification reduced stock.
    /// </summary>
    public bool IsNegativeDelta => QuantityDelta < 0;

    /// <summary>
    /// Gets the 8-character uppercase code derived from <see cref="PerformedByGuid"/>, or <c>-</c> for system records.
    /// </summary>
    public string ShortActorGuid => PerformedByGuid.HasValue && PerformedByGuid.Value != Guid.Empty
        ? PerformedByGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : "-";

    /// <summary>
    /// Gets the full canonical GUID text for exports and external audit sync.
    /// </summary>
    public string FullActorGuid => PerformedByGuid.HasValue && PerformedByGuid.Value != Guid.Empty
        ? PerformedByGuid.Value.ToString("D")
        : string.Empty;
}
