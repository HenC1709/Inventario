namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Optional query filter for narrowing audited product modification reports.
/// </summary>
public sealed record ProductModificationFilter(
    DateTime? FromDate = null,
    DateTime? ToDate = null,
    string? ActionType = null,
    string? SearchTerm = null,
    Guid? PerformedByGuid = null);
