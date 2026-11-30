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
    string PerformedByName = "Sistema")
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
}
