namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Unified audit timeline event attributed to an employee GUID across sales, inventory adjustments, and dispatches.
/// </summary>
public sealed record EmployeeAuditEventDto(
    DateTime Date,
    Guid? ActorGuid,
    string ActorName,
    string Category,
    string ActionLabel,
    string ProductSku,
    string ProductName,
    int QuantityDelta,
    decimal? MonetaryAmount,
    string Reference,
    string Notes)
{
    /// <summary>Gets the 8-character uppercase actor GUID code, or <c>-</c> for system actions.</summary>
    public string ShortActorGuid => ActorGuid.HasValue && ActorGuid.Value != Guid.Empty
        ? ActorGuid.Value.ToString("N")[..8].ToUpperInvariant()
        : "-";

    /// <summary>Gets the full canonical GUID string for external audit exports.</summary>
    public string FullActorGuid => ActorGuid.HasValue && ActorGuid.Value != Guid.Empty
        ? ActorGuid.Value.ToString("D")
        : string.Empty;

    /// <summary>Gets the signed quantity delta label (<c>+N</c>, <c>-N</c>, or <c>0</c>).</summary>
    public string SignedDeltaText => QuantityDelta > 0
        ? $"+{QuantityDelta}"
        : QuantityDelta.ToString();

    /// <summary>Gets whether the stock variation is positive.</summary>
    public bool IsPositiveDelta => QuantityDelta > 0;

    /// <summary>Gets whether the stock variation is negative.</summary>
    public bool IsNegativeDelta => QuantityDelta < 0;
}
