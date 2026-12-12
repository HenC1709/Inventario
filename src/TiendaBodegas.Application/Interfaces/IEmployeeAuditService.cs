using TiendaBodegas.Application.DTOs;

namespace TiendaBodegas.Application.Interfaces;

/// <summary>
/// Application service producing separate per-employee audits keyed by immutable user GUID
/// while all employees operate over the same shared inventory.
/// </summary>
public interface IEmployeeAuditService
{
    /// <summary>
    /// Computes per-employee activity summaries across sales, entries, inventory adjustments, and dispatches.
    /// </summary>
    IReadOnlyList<EmployeeAuditSummaryDto> GetEmployeeAuditSummaries(
        DateTime? fromDate = null,
        DateTime? toDate = null);

    /// <summary>
    /// Returns the detailed chronological audit timeline, optionally scoped to one employee GUID and category.
    /// </summary>
    IReadOnlyList<EmployeeAuditEventDto> GetEmployeeAuditEvents(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? category = null);

    /// <summary>
    /// Serializes a portable UTF-8 JSON audit package suitable for transferring to a dedicated audit PC or future server.
    /// </summary>
    string ExportAuditPackageJson(
        Guid? employeeGuid = null,
        DateTime? fromDate = null,
        DateTime? toDate = null);
}
