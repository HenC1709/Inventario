namespace TiendaBodegas.Application.DTOs;

/// <summary>
/// Aggregated per-employee audit metrics keyed by immutable <see cref="UserGuid"/> over the shared inventory.
/// </summary>
public sealed record EmployeeAuditSummaryDto(
    Guid UserGuid,
    string ShortGuid,
    string Username,
    string DisplayName,
    string RoleLabel,
    bool IsActive,
    int SalesCount,
    int SalesUnits,
    decimal SalesTotalAmount,
    int EntriesCount,
    int EntriesUnits,
    int AdjustmentsCount,
    int DispatchesCount,
    DateTime? LastActivityAt,
    int CreditPaymentsCount = 0,
    decimal CreditCollectedAmount = 0m)
{
    /// <summary>Gets the canonical lowercase GUID string for display and export.</summary>
    public string FullGuidText => UserGuid.ToString("D");

    /// <summary>Gets the Spanish status label for the employee account.</summary>
    public string StatusLabel => IsActive ? "Activo" : "Desactivado";

    /// <summary>Gets the total number of audited actions performed by this user.</summary>
    public int TotalActionsCount => SalesCount + EntriesCount + AdjustmentsCount + DispatchesCount + CreditPaymentsCount;
}
