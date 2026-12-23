using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service computing and persisting daily/shift cash closures per employee GUID.
/// </summary>
public interface ICashClosureService
{
    /// <summary>
    /// Suggests the non-overlapping shift start timestamp for <paramref name="employeeGuid"/>
    /// (immediately after the employee's last closure today, or start of day when none exist today).
    /// </summary>
    DateTime GetSuggestedPeriodStart(Guid? employeeGuid = null, DateTime? referenceDate = null);

    /// <summary>
    /// Calculates a live cash reconciliation preview without persisting any records.
    /// </summary>
    CashClosureSummaryDto PreviewClosure(CashClosurePreviewRequest request);

    /// <summary>
    /// Validates, reconciles, and atomically persists a shift cash closure snapshot.
    /// </summary>
    CashClosureSummaryDto RegisterClosure(RegisterCashClosureRequest request);

    /// <summary>
    /// Retrieves persisted cash closures ordered newest first, enforcing RBAC scoping for sellers.
    /// </summary>
    IReadOnlyList<CashClosureSummaryDto> GetClosures(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null);

    /// <summary>
    /// Retrieves a single persisted cash closure by identifier if authorized for the current user.
    /// </summary>
    CashClosureSummaryDto? GetClosureById(int id);
}
